using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using Api.Backup;
using Api.Inventory;
using Inventory.Application;
using Microsoft.Data.Sqlite;

namespace Api.Tests;

/// <summary>倉庫・棚と場所別在庫の操作、移行、復元を検証する。</summary>
public sealed class WarehouseInventoryTests
{
    /// <summary>場所別取引と移動で総在庫と履歴が保たれる。</summary>
    [Fact]
    public async Task Locations_TransactionsAndTransfersPreserveTotalAndHistory()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var warehouse = await CreateWarehouse(client);
        var shelf = await CreateShelf(client, warehouse.Id);
        using var rename = await client.PutAsJsonAsync($"/api/warehouses/{warehouse.Id}", new { name = "東倉庫" });
        using var renameShelf = await client.PutAsJsonAsync($"/api/warehouses/{warehouse.Id}/shelves/{shelf.Id}", new { name = "A-2" });
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
        Assert.Equal(HttpStatusCode.OK, renameShelf.StatusCode);
        Assert.Equal("東倉庫", (await client.GetFromJsonAsync<Warehouse>($"/api/warehouses/{warehouse.Id}"))!.Name);
        Assert.Equal("A-2", (await client.GetFromJsonAsync<Shelf>($"/api/warehouses/{warehouse.Id}/shelves/{shelf.Id}"))!.Name);
        using var missing = await client.GetAsync($"/api/warehouses/{warehouse.Id + 1}/shelves/{shelf.Id}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var moved = await client.PostAsJsonAsync("/api/inventory/P-001/transfers",
            new { sourceShelfId = (int?)null, destinationShelfId = shelf.Id, quantity = 10, reason = "移動" });
        Assert.Equal(HttpStatusCode.Created, moved.StatusCode);
        var transfer = await moved.Content.ReadFromJsonAsync<StockTransactionResponse>();
        Assert.Equal(("Transfer", 0, true, (int?)null, (int?)shelf.Id, (int?)10),
            (transfer!.Type, transfer.QuantityDelta, transfer.LocationKnown, transfer.ShelfId, transfer.DestinationShelfId, transfer.TransferQuantity));
        using var outbound = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
            new { type = "Outbound", quantity = 3, shelfId = shelf.Id });
        using var oldClient = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
            new { type = "Inbound", quantity = 2 });
        Assert.Equal(HttpStatusCode.Created, outbound.StatusCode);
        Assert.Equal(HttpStatusCode.Created, oldClient.StatusCode);
        var locations = Assert.IsType<StockLocation[]>(await client.GetFromJsonAsync<StockLocation[]>("/api/inventory/P-001/locations"));
        Assert.Equal(new[] { 16, 7 }, locations.Select(x => x.Quantity));
        Assert.Equal(("東倉庫", "A-2"), (locations[1].WarehouseName, locations[1].ShelfName));
        var inventory = await client.GetFromJsonAsync<InventoryItemResponse[]>("/api/inventory");
        Assert.Equal(23, inventory!.Single(x => x.PartCode == "P-001").Quantity);
        var history = Assert.IsType<StockTransactionResponse[]>(await client.GetFromJsonAsync<StockTransactionResponse[]>("/api/inventory/P-001/transactions"));
        Assert.Equal(new[] { "Inbound", "Outbound", "Transfer", "OpeningBalance" }, history.Select(x => x.Type));
        Assert.False(history.Last().LocationKnown);
        Assert.Null(history[0].ShelfId);
        Assert.True(history[0].LocationKnown);
    }

    /// <summary>拒否された変更は場所別在庫と履歴を変えない。</summary>
    [Fact]
    public async Task RejectedChangesLeaveLocationsAndHistoryUntouched()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var warehouse = await CreateWarehouse(client);
        var shelf = await CreateShelf(client, warehouse.Id);
        var before = await client.GetStringAsync("/api/inventory/P-001/transactions");
        using var insufficient = await client.PostAsJsonAsync("/api/inventory/P-001/transfers",
            new { sourceShelfId = (int?)null, destinationShelfId = shelf.Id, quantity = 25 });
        using var same = await client.PostAsJsonAsync("/api/inventory/P-001/transfers",
            new { sourceShelfId = shelf.Id, destinationShelfId = shelf.Id, quantity = 1 });
        using var badShelf = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
            new { type = "Inbound", quantity = 1, shelfId = 9999 });
        using var outbound = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
            new { type = "Outbound", quantity = 1, shelfId = shelf.Id });
        Assert.Equal(HttpStatusCode.Conflict, insufficient.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, badShelf.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, outbound.StatusCode);
        Assert.Equal(before, await client.GetStringAsync("/api/inventory/P-001/transactions"));
        var locations = Assert.IsType<StockLocation[]>(await client.GetFromJsonAsync<StockLocation[]>("/api/inventory/P-001/locations"));
        Assert.Single(locations);
        Assert.Equal(24, locations[0].Quantity);
    }

    /// <summary>総在庫の上限と未記録在庫をそれぞれ扱う。</summary>
    [Fact]
    public async Task TotalLimitAndUnrecordedStockRemainDistinct()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var warehouse = await CreateWarehouse(client);
        var shelf = await CreateShelf(client, warehouse.Id);
        using var create = await client.PostAsJsonAsync("/api/parts", new { code = "MAX", name = "上限" });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<StockLocation[]>("/api/inventory/MAX/locations"))!);
        using var inbound = await client.PostAsJsonAsync("/api/inventory/MAX/transactions",
            new { type = "Inbound", quantity = int.MaxValue, shelfId = shelf.Id });
        using var overflow = await client.PostAsJsonAsync("/api/inventory/MAX/transactions",
            new { type = "Inbound", quantity = 1 });
        Assert.Equal(HttpStatusCode.Created, inbound.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, overflow.StatusCode);
        var locations = (await client.GetFromJsonAsync<StockLocation[]>("/api/inventory/MAX/locations"))!;
        Assert.Equal(int.MaxValue, Assert.Single(locations).Quantity);
        var history = (await client.GetFromJsonAsync<StockTransactionResponse[]>("/api/inventory/MAX/transactions"))!;
        Assert.Single(history);
    }

    /// <summary>並行する移動で移動元の在庫を超過して使わない。</summary>
    [Fact]
    public async Task ConcurrentMovesNeverOverspendTheSource()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, $"warehouse-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            using var factory = new ApiFactory(Path.Combine(directory, "parts.db"), Path.Combine(directory, "inventory.db"));
            using var client = factory.CreateClient();
            var warehouse = await CreateWarehouse(client);
            var shelf = await CreateShelf(client, warehouse.Id);
            var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
                client.PostAsJsonAsync("/api/inventory/P-001/transfers",
                    new { sourceShelfId = (int?)null, destinationShelfId = shelf.Id, quantity = 4 })));
            try
            {
                Assert.Equal(6, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
                Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
            }
            finally { foreach (var response in responses) response.Dispose(); }
            var locations = (await client.GetFromJsonAsync<StockLocation[]>("/api/inventory/P-001/locations"))!;
            Assert.Equal(new[] { 0, 24 }, locations.Select(x => x.Quantity));
            var history = (await client.GetFromJsonAsync<StockTransactionResponse[]>("/api/inventory/P-001/transactions"))!;
            Assert.Equal(6, history.Count(x => x.Type == "Transfer"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>旧バックアップを復元し、再起動を重ねても移行が重複しない。</summary>
    [Fact]
    public async Task LegacyBackupRestoresAndMigrationIsIdempotentAcrossRestarts()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, $"warehouse-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var parts = Path.Combine(directory, "parts.db");
            var inventory = Path.Combine(directory, "inventory.db");
            using (var factory = new ApiFactory(parts, inventory))
            using (var client = factory.CreateClient())
            {
                using var result = await client.PostAsJsonAsync("/api/inventory/P-001/transactions", new { type = "Inbound", quantity = 7 });
                Assert.Equal(HttpStatusCode.Created, result.StatusCode);
            }
            using (var connection = Open(inventory))
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = """
                    PRAGMA foreign_keys=OFF;
                    DROP TABLE StockTransfers; DROP TABLE TransactionLocations; DROP TABLE LocationStocks;
                    DROP TABLE Shelves; DROP TABLE Warehouses;
                    DELETE FROM InventorySchemaMigrations WHERE Version=2;
                    """;
                cmd.ExecuteNonQuery();
            }
            var archive = Path.Combine(directory, "legacy.zip");
            await DatabaseBackup.CreateAsync(parts, inventory, archive);
            var restored = await DatabaseRestore.RestoreAsync(archive, Path.Combine(directory, "restored"));
            for (var i = 0; i < 2; i++)
            {
                using var factory = new ApiFactory(Path.Combine(restored, "parts.db"), Path.Combine(restored, "inventory.db"));
                using var client = factory.CreateClient();
                var location = Assert.IsType<StockLocation[]>(await client.GetFromJsonAsync<StockLocation[]>("/api/inventory/P-001/locations"));
                Assert.Single(location);
                Assert.Null(location[0].ShelfId);
                Assert.Equal(31, location[0].Quantity);
                var history = await client.GetFromJsonAsync<StockTransactionResponse[]>("/api/inventory/P-001/transactions");
                Assert.Equal(2, history!.Length);
                Assert.All(history, x => Assert.False(x.LocationKnown));
                var zero = await client.GetFromJsonAsync<StockLocation[]>("/api/inventory/P-003/locations");
                Assert.Equal(0, Assert.Single(zero!).Quantity);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>場所情報をバックアップから復元し、改ざんされた場所データは拒否する。</summary>
    [Fact]
    public async Task NewBackupRoundTripsLocationsAndRejectsTamperedLocationData()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, $"warehouse-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var parts = Path.Combine(directory, "parts.db");
            var inventory = Path.Combine(directory, "inventory.db");
            using (var factory = new ApiFactory(parts, inventory))
            using (var client = factory.CreateClient())
            {
                var warehouse = await CreateWarehouse(client);
                var shelf = await CreateShelf(client, warehouse.Id);
                using var moved = await client.PostAsJsonAsync("/api/inventory/P-001/transfers",
                    new { sourceShelfId = (int?)null, destinationShelfId = shelf.Id, quantity = 8 });
                Assert.Equal(HttpStatusCode.Created, moved.StatusCode);
            }
            var archive = Path.Combine(directory, "backup.zip");
            await DatabaseBackup.CreateAsync(parts, inventory, archive);
            var restored = await DatabaseRestore.RestoreAsync(archive, Path.Combine(directory, "restored"));
            using (var factory = new ApiFactory(Path.Combine(restored, "parts.db"), Path.Combine(restored, "inventory.db")))
            using (var client = factory.CreateClient())
            {
                var locations = await client.GetFromJsonAsync<StockLocation[]>("/api/inventory/P-001/locations");
                Assert.Equal(new[] { 16, 8 }, locations!.Select(x => x.Quantity));
                var history = await client.GetFromJsonAsync<StockTransactionResponse[]>("/api/inventory/P-001/transactions");
                Assert.Equal("Transfer", history![0].Type);
            }
            var edited = Path.Combine(directory, "edited");
            ZipFile.ExtractToDirectory(archive, edited);
            using (var connection = Open(Path.Combine(edited, "inventory.db")))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "UPDATE LocationStocks SET Quantity = Quantity + 1 WHERE LocationKey <> 0";
                command.ExecuteNonQuery();
            }
            var bad = Path.Combine(directory, "bad.zip");
            ZipFile.CreateFromDirectory(edited, bad);
            await Assert.ThrowsAsync<InvalidDataException>(() => DatabaseRestore.RestoreAsync(bad, Path.Combine(directory, "bad-restore")));
            Assert.False(Directory.Exists(Path.Combine(directory, "bad-restore")));

            var editedTransfer = Path.Combine(directory, "edited-transfer");
            ZipFile.ExtractToDirectory(archive, editedTransfer);
            using (var connection = Open(Path.Combine(editedTransfer, "inventory.db")))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "DELETE FROM StockTransfers";
                command.ExecuteNonQuery();
            }
            var badTransfer = Path.Combine(directory, "bad-transfer.zip");
            ZipFile.CreateFromDirectory(editedTransfer, badTransfer);
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                DatabaseRestore.RestoreAsync(badTransfer, Path.Combine(directory, "bad-transfer-restore")));
            Assert.False(Directory.Exists(Path.Combine(directory, "bad-transfer-restore")));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task<Warehouse> CreateWarehouse(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync("/api/warehouses", new { name = "倉庫" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Warehouse>())!;
    }

    private static async Task<Shelf> CreateShelf(HttpClient client, int warehouseId)
    {
        using var response = await client.PostAsJsonAsync($"/api/warehouses/{warehouseId}/shelves", new { name = "A-1" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Shelf>())!;
    }

    private static SqliteConnection Open(string path)
    {
        var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        return connection;
    }
}
