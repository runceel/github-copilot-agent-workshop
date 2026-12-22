using Microsoft.Data.Sqlite;

namespace Api.Backup;

/// <summary>Webホストを起動せずに復元を実行するコマンド。</summary>
public static class RestoreCommand
{
    /// <summary>新しいディレクトリへ復元し、接続設定と終了コードを出力する。</summary>
    /// <param name="args">コマンド名、入力ZIP、復元先ディレクトリの順の引数。</param>
    /// <returns>成功時は0、実行失敗時は1、引数不正時は2。</returns>
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 3)
        {
            Console.Error.WriteLine("Usage: Api --restore <backup.zip> <new-directory>");
            return 2;
        }

        try
        {
            var destination = await DatabaseRestore.RestoreAsync(args[1], args[2]);
            var parts = ConnectionString(Path.Combine(destination, "parts.db"));
            var inventory = ConnectionString(Path.Combine(destination, "inventory.db"));
            Console.WriteLine("Restore complete. Stop the application and all writers before switching.");
            Console.WriteLine("The destination parent must be controlled by the operator.");
            Console.WriteLine("The restored directory is private to the current Windows user; run the app as that user.");
            Console.WriteLine("In PowerShell, set the following only for the new app process:");
            Console.WriteLine($"$env:ConnectionStrings__Parts = '{parts.Replace("'", "''")}'");
            Console.WriteLine($"$env:ConnectionStrings__Inventory = '{inventory.Replace("'", "''")}'");
            Console.WriteLine("Then start the application normally. Existing databases have not been changed.");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or InvalidOperationException or SqliteException or NotSupportedException)
        {
            Console.Error.WriteLine($"Restore failed: {ex.Message}");
            return 1;
        }
    }

    private static string ConnectionString(string path) =>
        new SqliteConnectionStringBuilder { DataSource = path }.ToString();
}
