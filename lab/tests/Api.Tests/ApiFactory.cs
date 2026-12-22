using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace Api.Tests;

/// <summary>
/// テスト専用のDBでAPIを起動する。既定ではテストごとのメモリ内SQLiteを使い、手元の data フォルダーのDBは使わない。
/// </summary>
internal sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string partsConnectionString;
    private readonly string inventoryConnectionString;
    // メモリ内DBは最後の接続が閉じると消えるため、テストの間は接続を開いたままにする。
    private readonly List<SqliteConnection> keepAliveConnections = [];

    /// <summary>テスト専用のメモリ内DBでAPIを構成する。</summary>
    public ApiFactory()
    {
        var id = Guid.NewGuid().ToString("N");
        partsConnectionString = OpenInMemory($"parts-{id}");
        inventoryConnectionString = OpenInMemory($"inventory-{id}");
    }

    /// <summary>指定したファイルのDBを使う。再起動後のデータを確認するテスト用。</summary>
    /// <param name="partsDatabasePath">部品DBのパス。</param>
    /// <param name="inventoryDatabasePath">在庫DBのパス。</param>
    public ApiFactory(string partsDatabasePath, string inventoryDatabasePath)
    {
        partsConnectionString = new SqliteConnectionStringBuilder { DataSource = partsDatabasePath, Pooling = false }.ToString();
        inventoryConnectionString = new SqliteConnectionStringBuilder { DataSource = inventoryDatabasePath, Pooling = false }.ToString();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Parts", partsConnectionString);
        builder.UseSetting("ConnectionStrings:Inventory", inventoryConnectionString);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            keepAliveConnections.ForEach(connection => connection.Dispose());
        }
    }

    private string OpenInMemory(string name)
    {
        var connectionString = $"Data Source={name};Mode=Memory;Cache=Shared";
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        keepAliveConnections.Add(connection);
        return connectionString;
    }
}