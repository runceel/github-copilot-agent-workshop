using System.IO.Compression;
using Microsoft.Data.Sqlite;

namespace Api.Backup;

/// <summary>Creates a paired SQLite snapshot without replacing either source database.</summary>
/// <remarks>部品DBと在庫DBを対にして検証し、新しいZIPとして保存する。</remarks>
public static class DatabaseBackup
{
    /// <summary>両DBのスナップショットを検証し、既存ファイルを上書きせずに保存する。</summary>
    /// <param name="partsPath">既存の部品DBのパス。</param>
    /// <param name="inventoryPath">既存の在庫DBのパス。</param>
    /// <param name="archivePath">新規作成するZIPのパス。親ディレクトリは作成済みであること。</param>
    public static async Task CreateAsync(string partsPath, string inventoryPath, string archivePath)
    {
        partsPath = Path.GetFullPath(partsPath);
        inventoryPath = Path.GetFullPath(inventoryPath);
        archivePath = Path.GetFullPath(archivePath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(partsPath, inventoryPath, comparison)
            || string.Equals(partsPath, archivePath, comparison)
            || string.Equals(inventoryPath, archivePath, comparison))
            throw new ArgumentException("Source databases and archive must be distinct.");
        if (!File.Exists(partsPath) || !File.Exists(inventoryPath))
            throw new FileNotFoundException("Both source databases must already exist.");
        if (File.Exists(archivePath) || Directory.Exists(archivePath))
            throw new IOException("Archive already exists; choose a new path.");

        var parent = Path.GetDirectoryName(archivePath)!;
        if (!Directory.Exists(parent))
            throw new DirectoryNotFoundException("The archive directory must already exist.");
        // The parent must be controlled by the operator to prevent directory replacement.
        var work = Path.Combine(parent, $".parts-backup-{Guid.NewGuid():N}");
        DatabaseRestore.CreatePrivateDirectory(work);
        try
        {
            var partsSnapshot = Path.Combine(work, "parts.db");
            var inventorySnapshot = Path.Combine(work, "inventory.db");
            var pendingArchive = Path.Combine(work, "backup.partial");

            // 両DBの書き込みを止めた状態でそれぞれをコピーし、整合する組を取得する。
            using (var partsLock = OpenSource(partsPath))
            using (var inventoryLock = OpenSource(inventoryPath))
            {
                Execute(partsLock, "BEGIN IMMEDIATE");
                Execute(inventoryLock, "BEGIN IMMEDIATE");
                Copy(partsPath, partsSnapshot);
                Copy(inventoryPath, inventorySnapshot);
            }

            if (new FileInfo(partsSnapshot).Length > DatabaseRestore.MaxDatabaseBytes ||
                new FileInfo(inventorySnapshot).Length > DatabaseRestore.MaxDatabaseBytes)
                throw new InvalidDataException("A database exceeds the restore size limit.");
            await DatabaseRestore.ValidatePairAsync(partsSnapshot, inventorySnapshot);

            await using (var output = new FileStream(pendingArchive, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: false))
            {
                archive.CreateEntryFromFile(partsSnapshot, "parts.db", CompressionLevel.Optimal);
                archive.CreateEntryFromFile(inventorySnapshot, "inventory.db", CompressionLevel.Optimal);
            }
            if (new FileInfo(pendingArchive).Length > DatabaseRestore.MaxArchiveBytes)
                throw new InvalidDataException("Archive exceeds the restore size limit.");
            File.Move(pendingArchive, archivePath, overwrite: false);
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Warning: backup working files remain at {work}: {ex.Message}");
            }
        }
    }

    private static SqliteConnection OpenSource(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
            DefaultTimeout = 2
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void Copy(string source, string destination)
    {
        using var sourceConnection = OpenSource(source);
        using var destinationConnection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = destination,
            Pooling = false
        }.ToString());
        destinationConnection.Open();
        sourceConnection.BackupDatabase(destinationConnection);
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
