using System.IO.Compression;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Api.Backup;
using Microsoft.Data.Sqlite;

namespace Api.Tests;

/// <summary>バックアップ復元の公開条件と検証をテストする。</summary>
public sealed class DatabaseRestoreTests : IDisposable
{
    private readonly string directory = Path.Combine(AppContext.BaseDirectory, $"restore-test-{Guid.NewGuid():N}");

    /// <summary>新規ディレクトリに両DBを復元し、アプリを起動できる。</summary>
    [Fact]
    public async Task Restore_NewDirectoryContainsBothDatabasesAndStartsApplication()
    {
        var (parts, inventory, archive) = await CreateBackup();
        var result = Path.Combine(directory, "restored");
        var partsBefore = await File.ReadAllBytesAsync(parts);
        var inventoryBefore = await File.ReadAllBytesAsync(inventory);

        Assert.Equal(result, await DatabaseRestore.RestoreAsync(archive, result));
        Assert.Equal(partsBefore, await File.ReadAllBytesAsync(parts));
        Assert.Equal(inventoryBefore, await File.ReadAllBytesAsync(inventory));
        Assert.Equal(new[] { "inventory.db", "parts.db" }, Directory.GetFiles(result).Select(Path.GetFileName).Order().ToArray());
        using var factory = new ApiFactory(Path.Combine(result, "parts.db"), Path.Combine(result, "inventory.db"));
        using var client = factory.CreateClient();
        Assert.Contains("復元対象", await client.GetStringAsync("/api/parts"));
        Assert.Contains("\"quantity\":31", await client.GetStringAsync("/api/inventory"));
        Assert.Contains("Inbound", await client.GetStringAsync("/api/inventory/P-001/transactions"));
    }

    /// <summary>既存の復元先を上書きしない。</summary>
    [Fact]
    public async Task Restore_ExistingDestinationIsNeverOverwritten()
    {
        var (_, _, archive) = await CreateBackup();
        var result = Path.Combine(directory, "existing");
        Directory.CreateDirectory(result);
        await File.WriteAllTextAsync(Path.Combine(result, "parts.db"), "keep");
        await Assert.ThrowsAsync<IOException>(() => DatabaseRestore.RestoreAsync(archive, result));
        Assert.Equal("keep", await File.ReadAllTextAsync(Path.Combine(result, "parts.db")));
        Assert.False(File.Exists(Path.Combine(result, "inventory.db")));
        AssertNoStaging();
    }

    /// <summary>復元コマンドは両DBを公開し、既存の復元先を拒否する。</summary>
    [Fact]
    public async Task RestoreCommand_PublishesBothDatabasesAndRejectsExistingDestination()
    {
        var (_, _, archive) = await CreateBackup();
        var destination = Path.Combine(directory, "command-result");
        var first = await RunCommand(archive, destination);
        Assert.Equal(0, first.exitCode);
        Assert.Contains("ConnectionStrings__Parts", first.output);
        Assert.Contains("ConnectionStrings__Inventory", first.output);
        Assert.True(File.Exists(Path.Combine(destination, "parts.db")));
        Assert.True(File.Exists(Path.Combine(destination, "inventory.db")));
        var second = await RunCommand(archive, destination);
        Assert.NotEqual(0, second.exitCode);
        Assert.Contains("already exists", second.error);
        AssertNoStaging();
    }

    private static async Task<(int exitCode, string output, string error)> RunCommand(string archive, string destination)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add("--restore");
        start.ArgumentList.Add(archive);
        start.ArgumentList.Add(destination);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        return (process.ExitCode, await output, await error);
    }

    /// <summary>不正なアーカイブは復元先を公開せずに拒否する。</summary>
    /// <param name="kind">検証する不正アーカイブの種類。</param>
    [Theory]
    [InlineData("extra")]
    [InlineData("duplicate")]
    [InlineData("traversal")]
    [InlineData("bad-database")]
    [InlineData("swapped")]
    [InlineData("truncated")]
    [InlineData("oversized")]
    [InlineData("crc")]
    public async Task Restore_RejectsInvalidArchivesWithoutPublishing(string kind)
    {
        var (_, _, archive) = await CreateBackup();
        var parts = ReadEntry(archive, "parts.db");
        var inventory = ReadEntry(archive, "inventory.db");
        var bad = Path.Combine(directory, "bad.zip");
        using (var stream = File.Create(bad))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            WriteEntry(zip, kind == "traversal" ? "../parts.db" : "parts.db",
                kind == "bad-database" ? new byte[1024] : kind == "swapped" ? inventory : parts);
            WriteEntry(zip, "inventory.db", kind == "swapped" ? parts : inventory);
            if (kind == "extra") WriteEntry(zip, "other.db", parts);
            if (kind == "duplicate") WriteEntry(zip, "parts.db", parts);
        }
        if (kind == "truncated")
        {
            var bytes = await File.ReadAllBytesAsync(bad);
            await File.WriteAllBytesAsync(bad, bytes[..^30]);
        }
        if (kind == "oversized" || kind == "crc")
        {
            var bytes = await File.ReadAllBytesAsync(bad);
            var central = Find(bytes, [0x50, 0x4b, 0x01, 0x02]);
            Assert.True(central >= 0);
            if (kind == "oversized")
                BitConverter.GetBytes(129 * 1024 * 1024).CopyTo(bytes, central + 24);
            else
                bytes[central + 16] ^= 0xff;
            await File.WriteAllBytesAsync(bad, bytes);
        }
        var result = Path.Combine(directory, "restored");
        await Assert.ThrowsAnyAsync<Exception>(() => DatabaseRestore.RestoreAsync(bad, result));
        Assert.False(Directory.Exists(result));
        AssertNoStaging();
    }

    /// <summary>変更されたスキーマを持つDBを拒否する。</summary>
    [Fact]
    public async Task Restore_RejectsAlteredSchema()
    {
        var (_, _, archive) = await CreateBackup();
        var scratch = Path.Combine(directory, "edit");
        ZipFile.ExtractToDirectory(archive, scratch);
        var parts = Path.Combine(scratch, "parts.db");
        using (var connection = new SqliteConnection($"Data Source={parts};Pooling=False"))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "CREATE TRIGGER malicious AFTER INSERT ON Parts BEGIN DELETE FROM Parts; END;";
            cmd.ExecuteNonQuery();
        }
        var bad = Path.Combine(directory, "schema.zip");
        ZipFile.CreateFromDirectory(scratch, bad);
        await Assert.ThrowsAsync<InvalidDataException>(() => DatabaseRestore.RestoreAsync(bad, Path.Combine(directory, "target")));
        Assert.False(Directory.Exists(Path.Combine(directory, "target")));
        AssertNoStaging();
    }

    /// <summary>DB内の不正値やDB間の不整合を拒否する。</summary>
    /// <param name="database">変更するDBのファイル名。</param>
    /// <param name="sql">不正値を作るSQL。</param>
    [Theory]
    [InlineData("parts.db", "DELETE FROM PartsSchemaMigrations")]
    [InlineData("parts.db", "UPDATE Parts SET MinimumStock = 2147483648")]
    [InlineData("parts.db", "UPDATE Parts SET Name = char(9)")]
    [InlineData("inventory.db", "UPDATE StockItems SET Quantity = 2147483648")]
    [InlineData("inventory.db", "UPDATE StockItems SET Quantity = Quantity + 1")]
    [InlineData("inventory.db", "UPDATE StockTransactions SET CreatedAtUtc = 'invalid'")]
    [InlineData("inventory.db", "DELETE FROM InventorySchemaMigrations")]
    [InlineData("parts.db", "UPDATE Parts SET Code = 'p-001' WHERE Code = 'P-001'")]
    [InlineData("inventory.db", "INSERT INTO StockItems (PartCode, Quantity) VALUES ('unknown', 0)")]
    [InlineData("inventory.db", "UPDATE StockTransactions SET PartCode = 'unknown' WHERE PartCode = 'P-001'")]
    public async Task Restore_RejectsInvalidDatabaseValues(string database, string sql)
    {
        var (_, _, archive) = await CreateBackup();
        var scratch = Path.Combine(directory, "edit");
        ZipFile.ExtractToDirectory(archive, scratch);
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(scratch, database)};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        var bad = Path.Combine(directory, "bad-values.zip");
        ZipFile.CreateFromDirectory(scratch, bad);
        var destination = Path.Combine(directory, "target");
        await Assert.ThrowsAsync<InvalidDataException>(() => DatabaseRestore.RestoreAsync(bad, destination));
        Assert.False(Directory.Exists(destination));
        AssertNoStaging();
    }

    /// <summary>テストで作成したファイルを削除する。</summary>
    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    private async Task<(string parts, string inventory, string archive)> CreateBackup()
    {
        Directory.CreateDirectory(directory);
        var parts = Path.Combine(directory, "parts.db");
        var inventory = Path.Combine(directory, "inventory.db");
        using (var factory = new ApiFactory(parts, inventory))
        using (var client = factory.CreateClient())
        {
            using var changed = await client.PutAsJsonAsync("/api/parts/by-code?code=P-001",
                new { name = "復元対象", category = "検査" });
            using var inbound = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
                new { type = "Inbound", quantity = 7 });
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
            Assert.Equal(HttpStatusCode.Created, inbound.StatusCode);
        }
        var archive = Path.Combine(directory, "backup.zip");
        await DatabaseBackup.CreateAsync(parts, inventory, archive);
        return (parts, inventory, archive);
    }

    private void AssertNoStaging() => Assert.Empty(Directory.GetDirectories(directory, ".parts-restore-*"));

    private static byte[] ReadEntry(string path, string name)
    {
        using var zip = ZipFile.OpenRead(path);
        using var stream = zip.GetEntry(name)!.Open();
        using var result = new MemoryStream();
        stream.CopyTo(result);
        return result.ToArray();
    }

    private static void WriteEntry(ZipArchive zip, string name, byte[] bytes)
    {
        using var stream = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
        stream.Write(bytes);
    }

    private static int Find(byte[] bytes, byte[] pattern)
    {
        for (var i = 0; i <= bytes.Length - pattern.Length; i++)
            if (bytes.AsSpan(i, pattern.Length).SequenceEqual(pattern)) return i;
        return -1;
    }
}
