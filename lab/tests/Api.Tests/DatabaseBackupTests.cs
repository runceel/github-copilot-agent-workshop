using System.IO.Compression;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Api.Backup;
using Microsoft.Data.Sqlite;

namespace Api.Tests;

/// <summary>稼働中DBのバックアップと不正な入力の拒否を検証する。</summary>
public sealed class DatabaseBackupTests : IDisposable
{
    private readonly string directory = Path.Combine(AppContext.BaseDirectory, $"backup-test-{Guid.NewGuid():N}");

    /// <summary>WALに残る直近の書き込みも両DBのバックアップに含まれる。</summary>
    [Fact]
    public async Task Backup_CapturesBothLiveWalDatabasesIncludingRecentWrites()
    {
        Directory.CreateDirectory(directory);
        var parts = Path.Combine(directory, "parts.db");
        var inventory = Path.Combine(directory, "inventory.db");
        var result = Path.Combine(directory, "backup.zip");
        using var factory = new ApiFactory(parts, inventory);
        using var client = factory.CreateClient();
        using var changed = await client.PutAsJsonAsync("/api/parts/by-code?code=P-001",
            new { name = "保存対象", category = "検査" });
        using var inbound = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
            new { type = "Inbound", quantity = 7 });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(HttpStatusCode.Created, inbound.StatusCode);

        using var partsKeepAlive = Open(parts);
        using var inventoryKeepAlive = Open(inventory);
        Assert.Equal("wal", Scalar(partsKeepAlive, "PRAGMA journal_mode"));
        Assert.Equal("wal", Scalar(inventoryKeepAlive, "PRAGMA journal_mode"));
        await DatabaseBackup.CreateAsync(parts, inventory, result);

        var extracted = Directory.CreateDirectory(Path.Combine(directory, "extracted")).FullName;
        ZipFile.ExtractToDirectory(result, extracted);
        using var snapshotParts = Open(Path.Combine(extracted, "parts.db"));
        using var snapshotInventory = Open(Path.Combine(extracted, "inventory.db"));
        Assert.Equal("保存対象", Scalar(snapshotParts, "SELECT Name FROM Parts WHERE Code='P-001'"));
        Assert.Equal(31L, Scalar(snapshotInventory, "SELECT Quantity FROM StockItems WHERE PartCode='P-001'"));
        Assert.Equal(1L, Scalar(snapshotInventory, "SELECT COUNT(*) FROM StockTransactions WHERE PartCode='P-001' AND TransactionType='Inbound'"));
        Assert.Equal("ok", Scalar(snapshotParts, "PRAGMA integrity_check"));
        Assert.Equal("ok", Scalar(snapshotInventory, "PRAGMA integrity_check"));

        var restored = await DatabaseRestore.RestoreAsync(result, Path.Combine(directory, "restored"));
        using var restoredParts = Open(Path.Combine(restored, "parts.db"));
        using var restoredInventory = Open(Path.Combine(restored, "inventory.db"));
        Assert.Equal("保存対象", Scalar(restoredParts, "SELECT Name FROM Parts WHERE Code='P-001'"));
        Assert.Equal(31L, Scalar(restoredInventory, "SELECT Quantity FROM StockItems WHERE PartCode='P-001'"));
    }

    /// <summary>不正な入力を拒否し、既存ファイルを上書きしない。</summary>
    [Fact]
    public async Task Backup_RejectsInvalidInputsWithoutOverwriting()
    {
        Directory.CreateDirectory(directory);
        var parts = Path.Combine(directory, "parts.db");
        var inventory = Path.Combine(directory, "inventory.db");
        var result = Path.Combine(directory, "backup.zip");
        using var factory = new ApiFactory(parts, inventory);
        using var client = factory.CreateClient();

        await File.WriteAllTextAsync(result, "keep");
        await Assert.ThrowsAsync<IOException>(() => DatabaseBackup.CreateAsync(parts, inventory, result));
        Assert.Equal("keep", await File.ReadAllTextAsync(result));
        await Assert.ThrowsAsync<ArgumentException>(() => DatabaseBackup.CreateAsync(parts, parts, Path.Combine(directory, "x.zip")));
        await Assert.ThrowsAsync<FileNotFoundException>(() => DatabaseBackup.CreateAsync(parts, Path.Combine(directory, "missing.db"), Path.Combine(directory, "x.zip")));
        await Assert.ThrowsAsync<InvalidDataException>(() => DatabaseBackup.CreateAsync(inventory, parts, Path.Combine(directory, "x.zip")));
        Assert.False(File.Exists(Path.Combine(directory, "x.zip")));
        Assert.Empty(Directory.GetDirectories(directory, ".parts-backup-*"));
    }

    /// <summary>不正なスキーマやDB間の不整合を持つスナップショットを拒否する。</summary>
    /// <param name="database">変更するDB。</param>
    /// <param name="sql">不整合を作るSQL。</param>
    [Theory]
    [InlineData("parts", "CREATE TRIGGER unexpected AFTER INSERT ON Parts BEGIN SELECT 1; END")]
    [InlineData("parts", "DELETE FROM PartsSchemaMigrations")]
    [InlineData("parts", "UPDATE Parts SET MinimumStock = 2147483648")]
    [InlineData("inventory", "DELETE FROM InventorySchemaMigrations")]
    [InlineData("inventory", "UPDATE StockItems SET Quantity = Quantity + 1")]
    [InlineData("parts", "UPDATE Parts SET Code = 'p-001' WHERE Code = 'P-001'")]
    [InlineData("inventory", "INSERT INTO StockItems (PartCode, Quantity) VALUES ('unknown', 0)")]
    public async Task Backup_RejectsIncompatibleOrInconsistentSnapshots(string database, string sql)
    {
        Directory.CreateDirectory(directory);
        var parts = Path.Combine(directory, "parts.db");
        var inventory = Path.Combine(directory, "inventory.db");
        using (var factory = new ApiFactory(parts, inventory))
        using (var client = factory.CreateClient())
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/parts")).StatusCode);

        using (var connection = Open(database == "parts" ? parts : inventory))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        var originalParts = await File.ReadAllBytesAsync(parts);
        var originalInventory = await File.ReadAllBytesAsync(inventory);
        var archive = Path.Combine(directory, "rejected.zip");
        await Assert.ThrowsAsync<InvalidDataException>(() => DatabaseBackup.CreateAsync(parts, inventory, archive));
        Assert.False(File.Exists(archive));
        Assert.Equal(originalParts, await File.ReadAllBytesAsync(parts));
        Assert.Equal(originalInventory, await File.ReadAllBytesAsync(inventory));
        Assert.Empty(Directory.GetDirectories(directory, ".parts-backup-*"));
    }

    /// <summary>別の書き込みがロックを保持している間はアーカイブを作らず失敗する。</summary>
    [Fact]
    public async Task Backup_FailsWithoutArchiveWhenAnotherWriterHoldsLock()
    {
        Directory.CreateDirectory(directory);
        var parts = Path.Combine(directory, "parts.db");
        var inventory = Path.Combine(directory, "inventory.db");
        var result = Path.Combine(directory, "backup.zip");
        using var factory = new ApiFactory(parts, inventory);
        using var client = factory.CreateClient();
        using var writer = Open(inventory);
        using var command = writer.CreateCommand();
        command.CommandText = "BEGIN IMMEDIATE";
        command.ExecuteNonQuery();

        await Assert.ThrowsAsync<SqliteException>(() => DatabaseBackup.CreateAsync(parts, inventory, result));
        Assert.False(File.Exists(result));
        Assert.Empty(Directory.GetDirectories(directory, ".parts-backup-*"));
    }

    /// <summary>破損DBを拒否し、HTTP経由で復元を公開しない。</summary>
    [Fact]
    public async Task Backup_RejectsCorruptDatabaseAndDoesNotExposeRestoreOverHttp()
    {
        Directory.CreateDirectory(directory);
        var parts = Path.Combine(directory, "parts.db");
        var inventory = Path.Combine(directory, "inventory.db");
        var result = Path.Combine(directory, "backup.zip");
        var corrupt = Path.Combine(directory, "corrupt.db");
        using var factory = new ApiFactory(parts, inventory);
        using var client = factory.CreateClient();
        await File.WriteAllTextAsync(corrupt, "not a database");

        await Assert.ThrowsAsync<SqliteException>(() => DatabaseBackup.CreateAsync(parts, corrupt, result));
        Assert.False(File.Exists(result));
        Assert.Empty(Directory.GetDirectories(directory, ".parts-backup-*"));
        using var response = await client.PostAsync("/api/backup/restore", new ByteArrayContent([]));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>バックアップコマンドがWebホストなしで実行される。</summary>
    [Fact]
    public async Task BackupCommand_RunsWithoutStartingWebHost()
    {
        Directory.CreateDirectory(directory);
        var parts = Path.Combine(directory, "parts.db");
        var inventory = Path.Combine(directory, "inventory.db");
        var result = Path.Combine(directory, "backup.zip");
        using (var factory = new ApiFactory(parts, inventory))
        using (var client = factory.CreateClient())
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/parts")).StatusCode);
        }

        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add("--backup");
        start.ArgumentList.Add(parts);
        start.ArgumentList.Add(inventory);
        start.ArgumentList.Add(result);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(process.ExitCode == 0, await stderr);
        Assert.Contains("Backup created", await stdout);
        Assert.True(File.Exists(result));
    }

    /// <summary>テストで作成したファイルを削除する。</summary>
    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    private static SqliteConnection Open(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false
        }.ToString());
        connection.Open();
        return connection;
    }

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }
}
