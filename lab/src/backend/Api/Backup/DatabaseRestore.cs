using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Security.AccessControl;
using System.Security.Principal;
using Inventory.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Parts.Infrastructure;

namespace Api.Backup;

/// <summary>Restores a backup to a new directory without modifying existing databases.</summary>
/// <remarks>既存DBを変更せず、新しいディレクトリに検証済みのDBを復元する。</remarks>
public static class DatabaseRestore
{
    internal const long MaxDatabaseBytes = 128L * 1024 * 1024;
    internal const long MaxArchiveBytes = 256L * 1024 * 1024;
    private static readonly string[] Names = ["parts.db", "inventory.db"];

    /// <summary>WindowsのローカルNTFSまたはReFS上にバックアップを検証して復元する。</summary>
    /// <param name="archivePath">部品DBと在庫DBを含むZIPのパス。</param>
    /// <param name="destinationPath">まだ存在しない復元先ディレクトリのパス。</param>
    /// <returns>復元先の絶対パス。</returns>
    public static async Task<string> RestoreAsync(string archivePath, string destinationPath)
    {
        if (!OperatingSystem.IsWindows())
            throw new NotSupportedException("Restore currently requires Windows and a local NTFS or ReFS volume.");

        archivePath = Path.GetFullPath(archivePath);
        destinationPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destinationPath));
        var parent = Path.GetDirectoryName(destinationPath)
            ?? throw new ArgumentException("The destination must be a new directory.");
        if (!Directory.Exists(parent))
            throw new DirectoryNotFoundException("The destination parent must exist.");
        if (Directory.Exists(destinationPath) || File.Exists(destinationPath))
            throw new IOException("Destination already exists.");
        var drive = new DriveInfo(Path.GetPathRoot(parent)!);
        if (drive.DriveType != DriveType.Fixed || (drive.DriveFormat != "NTFS" && drive.DriveFormat != "ReFS"))
            throw new NotSupportedException("Restore requires a local fixed NTFS or ReFS volume.");

        // The parent must itself be controlled by the operator; ACLs cannot prevent
        // another principal with delete-child rights on the parent from moving entries.
        var work = Path.Combine(parent, $".parts-restore-{Guid.NewGuid():N}");
        CreatePrivateDirectory(work);
        try
        {
            using (var input = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (input.Length > MaxArchiveBytes)
                    throw new InvalidDataException("Archive exceeds the size limit.");
                using var zip = new ZipArchive(input, ZipArchiveMode.Read);
                if (zip.Entries.Count != 2 || Names.Any(name => zip.Entries.Count(e => e.FullName == name) != 1))
                    throw new InvalidDataException("Archive must contain exactly parts.db and inventory.db.");

                foreach (var name in Names)
                {
                    var entry = zip.Entries.Single(e => e.FullName == name);
                    await ExtractAsync(entry, Path.Combine(work, name));
                }
            }

            // 展開内容とDB間の整合性を検証してから、ディレクトリをまとめて公開する。
            await ValidatePairAsync(Path.Combine(work, Names[0]), Path.Combine(work, Names[1]));
            if (Directory.EnumerateFileSystemEntries(work).Count() != 2)
                throw new InvalidDataException("Unexpected files remain in the staging directory.");

            // Windows directory rename on the same local volume fails if the destination exists.
            Directory.Move(work, destinationPath);
            return destinationPath;
        }
        finally
        {
            if (Directory.Exists(work))
            {
                try { Directory.Delete(work, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine($"Warning: private staging directory remains at {work}: {ex.Message}");
                }
            }
        }
    }

    internal static void CreatePrivateDirectory(string path)
    {
        if (!OperatingSystem.IsWindows())
            throw new NotSupportedException();
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User
            ?? throw new InvalidOperationException("Cannot determine the current Windows user.");
        var security = new DirectorySecurity();
        security.SetOwner(sid);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        var descriptor = security.GetSecurityDescriptorBinaryForm();
        var pinned = GCHandle.Alloc(descriptor, GCHandleType.Pinned);
        try
        {
            var attributes = new SecurityAttributes
            {
                Length = Marshal.SizeOf<SecurityAttributes>(),
                SecurityDescriptor = pinned.AddrOfPinnedObject()
            };
            if (!CreateDirectory(path, ref attributes))
                throw new IOException("Cannot exclusively create the private staging directory.",
                    new Win32Exception(Marshal.GetLastWin32Error()));
        }
        finally { pinned.Free(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)]
        public bool InheritHandle;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectory(string path, ref SecurityAttributes attributes);

    private static async Task ExtractAsync(ZipArchiveEntry entry, string path)
    {
        if (entry.Length < 512 || entry.Length > MaxDatabaseBytes || entry.CompressedLength > MaxArchiveBytes)
            throw new InvalidDataException("Database entry exceeds size limits or is too small.");
        await using var source = entry.Open();
        await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[64 * 1024];
        long length = 0;
        uint crc = uint.MaxValue;
        int read;
        while ((read = await source.ReadAsync(buffer)) != 0)
        {
            length += read;
            if (length > entry.Length || length > MaxDatabaseBytes)
                throw new InvalidDataException("Database entry exceeds its declared size.");
            for (var i = 0; i < read; i++)
            {
                crc ^= buffer[i];
                for (var bit = 0; bit < 8; bit++)
                    crc = (crc >> 1) ^ (0xedb88320u & (uint)-(int)(crc & 1));
            }
            await target.WriteAsync(buffer.AsMemory(0, read));
        }
        if (length != entry.Length || ~crc != entry.Crc32)
            throw new InvalidDataException("Database entry is truncated or has an invalid CRC.");
        target.Flush(flushToDisk: true);
    }

    private static async Task ValidateAsync(string path, bool parts)
    {
        var memoryName = $"restore-reference-{Guid.NewGuid():N}";
        var memoryString = new SqliteConnectionStringBuilder
        {
            DataSource = memoryName, Mode = SqliteOpenMode.Memory, Cache = SqliteCacheMode.Shared, Pooling = false
        }.ToString();
        using var reference = new SqliteConnection(memoryString);
        reference.Open();
        var services = new ServiceCollection();
        if (parts) services.AddPartsInfrastructure(memoryString);
        else services.AddInventoryInfrastructure(memoryString);
        using var provider = services.BuildServiceProvider();
        if (parts) await provider.InitializePartsDatabaseAsync();
        else await provider.InitializeInventoryDatabaseAsync();

        using var candidate = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        candidate.Open();
        Execute(candidate, "PRAGMA trusted_schema=OFF; PRAGMA query_only=ON;");
        var candidateSchema = Schema(candidate);
        var referenceSchema = Schema(reference);
        var legacyInventorySchema = referenceSchema.Where(row => !new[]
        {
            "Warehouses", "Shelves", "LocationStocks", "TransactionLocations", "StockTransfers"
        }.Contains(row.Split('\0')[2], StringComparer.Ordinal)).ToList();
        var legacyInventory = !parts && candidateSchema.SequenceEqual(legacyInventorySchema);
        if (!candidateSchema.SequenceEqual(referenceSchema) && !legacyInventory)
            throw new InvalidDataException("Database schema is incompatible with this application version.");

        using (var integrity = candidate.CreateCommand())
        {
            integrity.CommandText = "PRAGMA integrity_check";
            using var reader = integrity.ExecuteReader();
            if (!reader.Read() || reader.GetString(0) != "ok" || reader.Read())
                throw new InvalidDataException("SQLite integrity check failed.");
        }
        using (var versions = candidate.CreateCommand())
        {
            versions.CommandText = parts
                ? "SELECT COUNT(*) FROM PartsSchemaMigrations WHERE Version = 1"
                : "SELECT COUNT(*) FROM InventorySchemaMigrations WHERE Version = 1";
            if ((long)versions.ExecuteScalar()! != 1)
                throw new InvalidDataException("Database migration version is incompatible.");
            versions.CommandText = parts
                ? "SELECT COUNT(*) FROM PartsSchemaMigrations"
                : "SELECT COUNT(*) FROM InventorySchemaMigrations";
            if ((long)versions.ExecuteScalar()! != (parts || legacyInventory ? 1 : 2))
                throw new InvalidDataException("Database migration version is incompatible.");
            if (!parts && !legacyInventory)
            {
                versions.CommandText = "SELECT COUNT(*) FROM InventorySchemaMigrations WHERE Version = 2";
                if ((long)versions.ExecuteScalar()! != 1)
                    throw new InvalidDataException("Database migration version is incompatible.");
            }
        }

        using (var data = candidate.CreateCommand())
        {
            data.CommandText = parts
                ? """
                  SELECT COUNT(*) FROM Parts WHERE
                    typeof(Code) <> 'text' OR typeof(Name) <> 'text' OR typeof(Category) <> 'text'
                    OR (MinimumStock IS NOT NULL AND
                        (typeof(MinimumStock) <> 'integer' OR MinimumStock < 0 OR MinimumStock > 2147483647))
                  """
                : """
                  SELECT
                    (SELECT COUNT(*) FROM StockItems WHERE typeof(PartCode) <> 'text'
                     OR typeof(Quantity) <> 'integer' OR Quantity < 0 OR Quantity > 2147483647)
                    + (SELECT COUNT(*) FROM StockTransactions WHERE typeof(PartCode) <> 'text'
                       OR typeof(TransactionType) <> 'text' OR typeof(QuantityDelta) <> 'integer'
                       OR QuantityDelta < -2147483648 OR QuantityDelta > 2147483647
                       OR (Reason IS NOT NULL AND typeof(Reason) <> 'text')
                       OR typeof(CreatedAtUtc) <> 'text')
                  """;
            if ((long)data.ExecuteScalar()! != 0)
                throw new InvalidDataException("Database contains invalid data types or values.");
        }

        using (var text = candidate.CreateCommand())
        {
            text.CommandText = parts
                ? "SELECT Code, Name FROM Parts"
                : "SELECT PartCode, TransactionType, Reason FROM StockTransactions";
            using var reader = text.ExecuteReader();
            while (reader.Read())
                if (string.IsNullOrWhiteSpace(reader.GetString(0))
                    || (parts && string.IsNullOrWhiteSpace(reader.GetString(1)))
                    || (!parts && reader.GetString(1) == "Adjustment"
                        && (reader.IsDBNull(2) || string.IsNullOrWhiteSpace(reader.GetString(2)))))
                    throw new InvalidDataException("Database contains invalid text values.");
        }

        if (!parts)
        {
            if (!legacyInventory)
            {
                using var locationValidation = candidate.CreateCommand();
                locationValidation.CommandText = """
                    SELECT
                      (SELECT COUNT(*) FROM Warehouses WHERE typeof(Id) <> 'integer' OR Id <= 0
                        OR Id > 2147483647 OR typeof(Name) <> 'text' OR length(trim(Name)) = 0)
                    + (SELECT COUNT(*) FROM Shelves h WHERE typeof(h.Id) <> 'integer' OR h.Id <= 0
                        OR h.Id > 2147483647 OR typeof(h.WarehouseId) <> 'integer'
                        OR typeof(h.Name) <> 'text' OR length(trim(h.Name)) = 0
                        OR NOT EXISTS (SELECT 1 FROM Warehouses w WHERE w.Id = h.WarehouseId))
                    + (SELECT COUNT(*) FROM LocationStocks l WHERE typeof(l.PartCode) <> 'text'
                        OR typeof(l.LocationKey) <> 'integer' OR l.LocationKey < 0 OR l.LocationKey > 2147483647
                        OR typeof(l.Quantity) <> 'integer' OR l.Quantity < 0 OR l.Quantity > 2147483647
                        OR NOT EXISTS (SELECT 1 FROM StockItems s WHERE s.PartCode = l.PartCode)
                        OR (l.LocationKey <> 0 AND NOT EXISTS (SELECT 1 FROM Shelves h WHERE h.Id = l.LocationKey)))
                    + (SELECT COUNT(*) FROM TransactionLocations l
                        WHERE typeof(l.LocationKey) <> 'integer' OR l.LocationKey < 0 OR l.LocationKey > 2147483647
                        OR typeof(l.IsTransfer) <> 'integer' OR l.IsTransfer NOT IN (0, 1)
                        OR NOT EXISTS (SELECT 1 FROM StockTransactions t WHERE t.Id = l.TransactionId)
                        OR (l.LocationKey <> 0 AND NOT EXISTS (SELECT 1 FROM Shelves h WHERE h.Id = l.LocationKey))
                        OR NOT EXISTS (SELECT 1 FROM StockTransactions t JOIN LocationStocks s
                          ON s.PartCode = t.PartCode AND s.LocationKey = l.LocationKey WHERE t.Id = l.TransactionId)
                        OR (l.IsTransfer = 1 AND NOT EXISTS
                          (SELECT 1 FROM StockTransfers x WHERE x.OutboundId = l.TransactionId OR x.InboundId = l.TransactionId))
                        OR (l.IsTransfer = 0 AND EXISTS
                          (SELECT 1 FROM StockTransfers x WHERE x.OutboundId = l.TransactionId OR x.InboundId = l.TransactionId)))
                    + (SELECT COUNT(*) FROM StockItems s WHERE s.Quantity <>
                        COALESCE((SELECT SUM(l.Quantity) FROM LocationStocks l WHERE l.PartCode = s.PartCode), 0)
                        OR NOT EXISTS (SELECT 1 FROM LocationStocks l WHERE l.PartCode = s.PartCode))
                    + (SELECT COUNT(*) FROM LocationStocks l WHERE l.Quantity <>
                        COALESCE((SELECT SUM(t.QuantityDelta) FROM StockTransactions t
                          LEFT JOIN TransactionLocations x ON x.TransactionId = t.Id
                          WHERE t.PartCode = l.PartCode AND COALESCE(x.LocationKey, 0) = l.LocationKey), 0))
                    + (SELECT COUNT(*) FROM StockTransfers x
                        LEFT JOIN StockTransactions o ON o.Id = x.OutboundId
                        LEFT JOIN StockTransactions i ON i.Id = x.InboundId
                        LEFT JOIN TransactionLocations a ON a.TransactionId = o.Id
                        LEFT JOIN TransactionLocations b ON b.TransactionId = i.Id
                        WHERE o.Id IS NULL OR i.Id IS NULL OR a.TransactionId IS NULL OR b.TransactionId IS NULL
                          OR o.TransactionType <> 'Outbound' OR i.TransactionType <> 'Inbound'
                          OR a.IsTransfer <> 1 OR b.IsTransfer <> 1
                          OR o.PartCode <> i.PartCode OR o.QuantityDelta <> -i.QuantityDelta
                          OR a.LocationKey = b.LocationKey OR o.CreatedAtUtc <> i.CreatedAtUtc
                          OR o.Reason IS NOT i.Reason OR x.InboundId <> x.OutboundId + 1)
                    """;
                if ((long)locationValidation.ExecuteScalar()! != 0)
                    throw new InvalidDataException("Location stock, history, or references are invalid.");
            }
            using (var balances = candidate.CreateCommand())
            {
                balances.CommandText = """
                    SELECT
                      (SELECT COUNT(*) FROM StockItems s WHERE s.Quantity <>
                       COALESCE((SELECT SUM(t.QuantityDelta) FROM StockTransactions t
                                 WHERE t.PartCode = s.PartCode), 0))
                      + (SELECT COUNT(*) FROM StockTransactions t WHERE NOT EXISTS
                         (SELECT 1 FROM StockItems s WHERE s.PartCode = t.PartCode))
                    """;
                if ((long)balances.ExecuteScalar()! != 0)
                    throw new InvalidDataException("Stock balances and transaction history do not agree.");
            }
            using (var items = candidate.CreateCommand())
            {
                items.CommandText = "SELECT PartCode FROM StockItems";
                using var itemReader = items.ExecuteReader();
                while (itemReader.Read())
                    if (string.IsNullOrWhiteSpace(itemReader.GetString(0)))
                        throw new InvalidDataException("Database contains an invalid stock part code.");
            }
            using var dates = candidate.CreateCommand();
            dates.CommandText = "SELECT CreatedAtUtc FROM StockTransactions";
            using var reader = dates.ExecuteReader();
            while (reader.Read())
                if (!DateTimeOffset.TryParse(reader.GetString(0), CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out _))
                    throw new InvalidDataException("Invalid transaction timestamp.");
        }
    }

    internal static async Task ValidatePairAsync(string partsPath, string inventoryPath)
    {
        await ValidateAsync(partsPath, parts: true);
        await ValidateAsync(inventoryPath, parts: false);
        using (var parts = OpenReadOnly(partsPath))
        using (var inventory = OpenReadOnly(inventoryPath))
        using (var codes = inventory.CreateCommand())
        using (var lookup = parts.CreateCommand())
        {
            codes.CommandText = "SELECT PartCode FROM StockItems UNION SELECT PartCode FROM StockTransactions";
            lookup.CommandText = "SELECT EXISTS(SELECT 1 FROM Parts WHERE Code = $code COLLATE BINARY)";
            var parameter = lookup.Parameters.Add("$code", SqliteType.Text);
            using var reader = codes.ExecuteReader();
            while (reader.Read())
            {
                parameter.Value = reader.GetString(0);
                if ((long)lookup.ExecuteScalar()! == 0)
                    throw new InvalidDataException("Inventory refers to a part absent from the parts database.");
            }
        }

        foreach (var path in new[] { partsPath, inventoryPath })
        {
            var wal = path + "-wal";
            if (File.Exists(wal))
            {
                if (new FileInfo(wal).Length != 0)
                    throw new InvalidDataException("A staged database has an unexpected WAL.");
                File.Delete(wal);
            }
            var shm = path + "-shm";
            if (File.Exists(shm)) File.Delete(shm);
        }
    }

    private static SqliteConnection OpenReadOnly(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        try
        {
            connection.Open();
            Execute(connection, "PRAGMA trusted_schema=OFF; PRAGMA query_only=ON;");
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static List<string> Schema(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT type, name, tbl_name, sql FROM sqlite_schema ORDER BY type, name";
        using var reader = command.ExecuteReader();
        var result = new List<string>();
        while (reader.Read())
            result.Add(string.Join("\0", reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? "" : reader.GetString(3)));
        return result;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
