namespace Api.Backup;

/// <summary>Webホストを起動せずにバックアップを実行するコマンド。</summary>
public static class BackupCommand
{
    /// <summary>引数を検証してバックアップを作成し、終了コードを返す。</summary>
    /// <param name="args">コマンド名、部品DB、在庫DB、出力先ZIPの順の引数。</param>
    /// <returns>成功時は0、実行失敗時は1、引数不正時は2。</returns>
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 4)
        {
            Console.Error.WriteLine("Usage: Api --backup <parts.db> <inventory.db> <new-archive.zip>");
            return 2;
        }

        try
        {
            await DatabaseBackup.CreateAsync(args[1], args[2], args[3]);
            Console.WriteLine("Backup created. Keep the archive in an operator-controlled location.");
            Console.WriteLine("Restore to a new directory with --restore.");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or NotSupportedException or Microsoft.Data.Sqlite.SqliteException)
        {
            Console.Error.WriteLine($"Backup failed: {ex.Message}");
            return 1;
        }
    }
}
