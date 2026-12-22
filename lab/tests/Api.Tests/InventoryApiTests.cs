using System.Net;
using System.Net.Http.Json;
using Api.Inventory;
using Api.Parts;
using Microsoft.Data.Sqlite;

namespace Api.Tests;

/// <summary>在庫照会、取引、初期化のAPI動作を検証する。</summary>
public sealed class InventoryApiTests
{
    /// <summary>初期在庫を部品詳細とともにコード順で返す。</summary>
    [Fact]
    public async Task List_ReturnsSeedStockWithPartDetailsInCodeOrder()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var items = await client.GetFromJsonAsync<InventoryItemResponse[]>("/api/inventory");

        Assert.Equal(
            new[] {
                new InventoryItemResponse("P-001", "固定ブラケット", "機構部品", 24),
                new InventoryItemResponse("P-002", "六角ボルト", "締結部品", 500),
                new InventoryItemResponse("P-003", "接続ケーブル", "電気部品", 0)
            }, items);
    }

    /// <summary>初期在庫を開始残高として履歴に記録する。</summary>
    [Fact]
    public async Task Initialize_RecordsSeedStockAsOpeningBalances()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        foreach (var (partCode, expectedQuantity) in new[]
        {
            ("P-001", 24),
            ("P-002", 500),
            ("P-003", 0)
        })
        {
            var history = Assert.IsType<StockTransactionResponse[]>(
                await client.GetFromJsonAsync<StockTransactionResponse[]>(
                    $"/api/inventory/{partCode}/transactions"));

            Assert.Single(history);
            Assert.Equal("OpeningBalance", history[0].Type);
            Assert.Equal(expectedQuantity, history[0].QuantityDelta);
            Assert.Null(history[0].Reason);
        }
    }

    /// <summary>部品の変更を照会に反映し、在庫未記録はnullとする。</summary>
    [Fact]
    public async Task List_ReflectsEditedPartAndShowsNewPartWithoutStockRecordAsNull()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var edited = await client.PutAsJsonAsync("/api/parts/by-code?code=P-001",
            new { name = "固定ブラケット（大）", category = "" });
        using var created = await client.PostAsJsonAsync("/api/parts",
            new { code = "P-004", name = "保護カバー", category = "機構部品" });
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        using var response = await client.GetAsync("/api/inventory");
        var items = await response.Content.ReadFromJsonAsync<InventoryItemResponse[]>();

        Assert.Equal(new InventoryItemResponse("P-001", "固定ブラケット（大）", "", 24), items![0]);
        Assert.Equal(new InventoryItemResponse("P-004", "保護カバー", "機構部品", null), items[3]);
        Assert.Contains("\"quantity\":null", await response.Content.ReadAsStringAsync());
    }

    /// <summary>最低在庫数との比較結果と判定不能なケースを返す。</summary>
    [Fact]
    public async Task List_ReportsMinimumStockComparisonAndUnclassifiedCases()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var setEqualThreshold = await client.PutAsJsonAsync("/api/parts/by-code?code=P-001",
            new { name = "固定ブラケット", category = "機構部品", minimumStock = 24 });
        using var setHigherThreshold = await client.PutAsJsonAsync("/api/parts/by-code?code=P-002",
            new { name = "六角ボルト", category = "締結部品", minimumStock = 501 });
        using var setZeroThreshold = await client.PutAsJsonAsync("/api/parts/by-code?code=P-003",
            new { name = "接続ケーブル", category = "電気部品", minimumStock = 1 });
        using var createUnrecorded = await client.PostAsJsonAsync("/api/parts",
            new { code = "P-004", name = "保護カバー", minimumStock = 3 });
        using var createUnconfigured = await client.PostAsJsonAsync("/api/parts",
            new { code = "P-005", name = "予備部品" });

        Assert.Equal(HttpStatusCode.OK, setEqualThreshold.StatusCode);
        Assert.Equal(HttpStatusCode.OK, setHigherThreshold.StatusCode);
        Assert.Equal(HttpStatusCode.OK, setZeroThreshold.StatusCode);
        Assert.Equal(HttpStatusCode.Created, createUnrecorded.StatusCode);
        Assert.Equal(HttpStatusCode.Created, createUnconfigured.StatusCode);

        var items = await client.GetFromJsonAsync<InventoryItemResponse[]>("/api/inventory");
        Assert.Equal((24, 24, true), (items![0].Quantity, items[0].MinimumStock, items[0].IsBelowMinimum));
        Assert.Equal((500, 501, true), (items[1].Quantity, items[1].MinimumStock, items[1].IsBelowMinimum));
        Assert.Equal((0, 1, true), (items[2].Quantity, items[2].MinimumStock, items[2].IsBelowMinimum));
        Assert.Equal((null, 3, null), (items[3].Quantity, items[3].MinimumStock, items[3].IsBelowMinimum));
        Assert.Equal((null, null, null), (items[4].Quantity, items[4].MinimumStock, items[4].IsBelowMinimum));
    }

    /// <summary>再起動後も保存済みデータを保持し、初期データを再追加しない。</summary>
    [Fact]
    public async Task Restart_KeepsSavedDataWithoutAddingSeedDataAgain()
    {
        var directory = Directory.CreateTempSubdirectory("parts-api-tests-");
        var partsPath = Path.Combine(directory.FullName, "parts.db");
        var inventoryPath = Path.Combine(directory.FullName, "inventory.db");
        try
        {
            using (var first = new ApiFactory(partsPath, inventoryPath))
            using (var client = first.CreateClient())
            {
                using var edited = await client.PutAsJsonAsync("/api/parts/by-code?code=P-002",
                    new { name = "六角ボルト（M6）", category = "締結部品" });
                Assert.Equal(HttpStatusCode.OK, edited.StatusCode);

                using var created = await client.PostAsJsonAsync("/api/parts",
                    new { code = "P-004", name = "保護カバー", category = "機構部品" });
                Assert.Equal(HttpStatusCode.Created, created.StatusCode);
                using var transaction = await client.PostAsJsonAsync("/api/inventory/P-004/transactions",
                    new { type = "Inbound", quantity = 7, reason = "初回入庫" });
                Assert.Equal(HttpStatusCode.Created, transaction.StatusCode);
            }

            using (var second = new ApiFactory(partsPath, inventoryPath))
            using (var client = second.CreateClient())
            {
                var parts = await client.GetFromJsonAsync<PartResponse[]>("/api/parts");
                var items = await client.GetFromJsonAsync<InventoryItemResponse[]>("/api/inventory");
                var transactions = await client.GetFromJsonAsync<StockTransactionResponse[]>(
                    "/api/inventory/P-004/transactions");

                Assert.Equal(4, parts!.Length);
                Assert.Equal(new PartResponse("P-002", "六角ボルト（M6）", "締結部品"), parts[1]);
                Assert.Equal(new int?[] { 24, 500, 0, 7 }, items!.Select(item => item.Quantity));
                var history = transactions!;
                Assert.Single(history);
                Assert.Equal("Inbound", history[0].Type);
            }
        }
        finally
        {
            // 接続プールがファイルを開いたままにするため、削除前に解放する。
            SqliteConnection.ClearAllPools();
            directory.Delete(recursive: true);
        }
    }

    /// <summary>取引が在庫に反映され、履歴が新しい順に返る。</summary>
    [Fact]
    public async Task CreateTransaction_UpdatesStockAndReturnsNewestFirstHistory()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        using var inbound = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
            new { type = "Inbound", quantity = 5, reason = "補充" });
        Assert.Equal(HttpStatusCode.Created, inbound.StatusCode);

        using var outbound = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
            new { type = "Outbound", quantity = 3, reason = (string?)null });
        Assert.Equal(HttpStatusCode.Created, outbound.StatusCode);

        using var adjustment = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
            new { type = "Adjustment", quantity = -2, reason = "破損分を訂正" });
        Assert.Equal(HttpStatusCode.Created, adjustment.StatusCode);

        var items = await client.GetFromJsonAsync<InventoryItemResponse[]>("/api/inventory");
        var transactions = await client.GetFromJsonAsync<StockTransactionResponse[]>(
            "/api/inventory/P-001/transactions");

        Assert.Equal(24, items![0].Quantity);
        var history = transactions!;
        Assert.Equal(new[] { "Adjustment", "Outbound", "Inbound", "OpeningBalance" },
            history.Select(transaction => transaction.Type));
        Assert.Equal(new[] { -2, -3, 5, 24 },
            history.Select(transaction => transaction.QuantityDelta));
        Assert.Equal(new string?[] { "破損分を訂正", null, "補充", null },
            history.Select(transaction => transaction.Reason));
        Assert.All(history, transaction => Assert.NotEqual(default, transaction.CreatedAtUtc));
    }

    /// <summary>理由不正や在庫不足の取引を履歴を変えずに拒否する。</summary>
    [Fact]
    public async Task CreateTransaction_RejectsInvalidReasonAndNegativeBalanceWithoutChangingHistory()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        using var missingReason = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
            new { type = "Adjustment", quantity = 2, reason = " " });
        using var overdraw = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
            new { type = "Outbound", quantity = 25, reason = (string?)null });

        Assert.Equal(HttpStatusCode.BadRequest, missingReason.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, overdraw.StatusCode);
        var items = await client.GetFromJsonAsync<InventoryItemResponse[]>("/api/inventory");
        var transactions = await client.GetFromJsonAsync<StockTransactionResponse[]>(
            "/api/inventory/P-001/transactions");
        Assert.Equal(24, items![0].Quantity);
        var history = transactions!;
        Assert.Single(history);
        Assert.Equal("OpeningBalance", history[0].Type);
    }

    /// <summary>並行する出庫で在庫数が負にならない。</summary>
    [Fact]
    public async Task ConcurrentOutbounds_DoNotReduceStockBelowZero()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var responses = await Task.WhenAll(
            client.PostAsJsonAsync("/api/inventory/P-001/transactions",
                new { type = "Outbound", quantity = 20, reason = (string?)null }),
            client.PostAsJsonAsync("/api/inventory/P-001/transactions",
                new { type = "Outbound", quantity = 20, reason = (string?)null }));

        Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
        foreach (var response in responses) response.Dispose();

        var items = await client.GetFromJsonAsync<InventoryItemResponse[]>("/api/inventory");
        Assert.Equal(4, items![0].Quantity);
    }

    /// <summary>旧在庫を数量を変えずに開始残高へ移行する。</summary>
    [Fact]
    public async Task Initialize_MigratesLegacyStockToOpeningBalancesWithoutChangingQuantities()
    {
        var directory = Directory.CreateTempSubdirectory("parts-api-tests-");
        var partsPath = Path.Combine(directory.FullName, "parts.db");
        var inventoryPath = Path.Combine(directory.FullName, "inventory.db");
        try
        {
            await using (var connection = new SqliteConnection($"Data Source={inventoryPath}"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE "StockItems" (
                        "PartCode" TEXT NOT NULL PRIMARY KEY,
                        "Quantity" INTEGER NOT NULL CHECK ("Quantity" >= 0)
                    );
                    INSERT INTO "StockItems" ("PartCode", "Quantity") VALUES ('P-001', 73), ('P-003', 0);
                    """;
                await command.ExecuteNonQueryAsync();
            }

            using var factory = new ApiFactory(partsPath, inventoryPath);
            using var client = factory.CreateClient();
            var items = await client.GetFromJsonAsync<InventoryItemResponse[]>("/api/inventory");
            var p001Transactions = await client.GetFromJsonAsync<StockTransactionResponse[]>(
                "/api/inventory/P-001/transactions");
            var p003Transactions = await client.GetFromJsonAsync<StockTransactionResponse[]>(
                "/api/inventory/P-003/transactions");
            var p002Transactions = await client.GetFromJsonAsync<StockTransactionResponse[]>(
                "/api/inventory/P-002/transactions");

            Assert.Equal(new int?[] { 73, null, 0 }, items!.Take(3).Select(item => item.Quantity));
            var p001History = p001Transactions!;
            var p003History = p003Transactions!;
            Assert.Single(p001History);
            Assert.Equal(73, p001History[0].QuantityDelta);
            Assert.Single(p003History);
            Assert.Equal(0, p003History[0].QuantityDelta);
            Assert.Empty(p002Transactions!);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(recursive: true);
        }
    }

    /// <summary>正の在庫調整が現在庫と取引履歴に反映される。</summary>
    [Fact]
    public async Task CreateTransaction_PositiveAdjustment_UpdatesStockAndRecordsAdjustment()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
            new { type = "Adjustment", quantity = 4, reason = "棚卸差異" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var created = await response.Content.ReadFromJsonAsync<StockTransactionResponse>();
        Assert.NotNull(created);
        Assert.Equal("P-001", created.PartCode);
        Assert.Equal("Adjustment", created.Type);
        Assert.Equal(4, created.QuantityDelta);
        Assert.Equal("棚卸差異", created.Reason);
        Assert.NotEqual(default, created.CreatedAtUtc);
        Assert.Equal(TimeSpan.Zero, created.CreatedAtUtc.Offset);

        var items = await client.GetFromJsonAsync<InventoryItemResponse[]>("/api/inventory");
        var history = Assert.IsType<StockTransactionResponse[]>(
            await client.GetFromJsonAsync<StockTransactionResponse[]>("/api/inventory/P-001/transactions"));
        Assert.Equal(28, items![0].Quantity);
        Assert.Equal(new[] { "Adjustment", "OpeningBalance" }, history.Select(item => item.Type));
        Assert.Equal(new[] { 4, 24 }, history.Select(item => item.QuantityDelta));
        Assert.Equal("棚卸差異", history[0].Reason);
    }

    /// <summary>理由なしの入庫を受け付け、理由はnullのまま記録する。</summary>
    [Fact]
    public async Task CreateTransaction_InboundWithoutReason_IsAcceptedAndReasonRemainsNull()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
            new { type = "Inbound", quantity = 2, reason = (string?)null });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var items = await client.GetFromJsonAsync<InventoryItemResponse[]>("/api/inventory");
        var history = Assert.IsType<StockTransactionResponse[]>(
            await client.GetFromJsonAsync<StockTransactionResponse[]>("/api/inventory/P-001/transactions"));
        Assert.Equal(26, items![0].Quantity);
        Assert.Equal("Inbound", history[0].Type);
        Assert.Equal(2, history[0].QuantityDelta);
        Assert.Null(history[0].Reason);
        Assert.Equal("OpeningBalance", history[1].Type);
    }

    /// <summary>取引種別と数量の不正な組み合わせ。</summary>
    public static TheoryData<string, string?, int> InvalidTransactions =>
        new()
        {
            { "Missing type", null, 1 },
            { "Unknown type", "Bogus", 1 },
            { "Opening balance is system-only", "OpeningBalance", 1 },
            { "Inbound zero", "Inbound", 0 },
            { "Inbound negative", "Inbound", -1 },
            { "Outbound zero", "Outbound", 0 },
            { "Outbound negative", "Outbound", -1 },
            { "Adjustment zero", "Adjustment", 0 }
        };

    /// <summary>不正な取引を在庫を変更せずに拒否する。</summary>
    /// <param name="caseName">検証するケース名。</param>
    /// <param name="type">入力する取引種別。</param>
    /// <param name="quantity">入力する数量。</param>
    [Theory]
    [MemberData(nameof(InvalidTransactions))]
    public async Task CreateTransaction_InvalidRequest_IsRejectedWithoutMutatingInventory(
        string caseName, string? type, int quantity)
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
            new { type, quantity, reason = "検証用" });

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest,
            $"{caseName}: expected BadRequest, got {(int)response.StatusCode}.");
        var items = await client.GetFromJsonAsync<InventoryItemResponse[]>("/api/inventory");
        var history = Assert.IsType<StockTransactionResponse[]>(
            await client.GetFromJsonAsync<StockTransactionResponse[]>("/api/inventory/P-001/transactions"));
        Assert.Equal(24, items![0].Quantity);
        Assert.Single(history);
        Assert.Equal("OpeningBalance", history[0].Type);
        Assert.Equal(24, history[0].QuantityDelta);
    }

    /// <summary>在庫の整数上限を超える入庫を変更なしで拒否する。</summary>
    [Fact]
    public async Task CreateTransaction_InboundExceedingStockIntegerLimit_IsRejectedWithoutMutation()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
            new { type = "Inbound", quantity = int.MaxValue, reason = (string?)null });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var items = await client.GetFromJsonAsync<InventoryItemResponse[]>("/api/inventory");
        var history = Assert.IsType<StockTransactionResponse[]>(
            await client.GetFromJsonAsync<StockTransactionResponse[]>("/api/inventory/P-001/transactions"));
        Assert.Equal(24, items![0].Quantity);
        Assert.Single(history);
        Assert.Equal("OpeningBalance", history[0].Type);
    }

    /// <summary>存在しない部品の取引操作は見つからない結果を返す。</summary>
    [Fact]
    public async Task TransactionEndpoints_UnknownPart_ReturnNotFound()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        using var history = await client.GetAsync("/api/inventory/NOT-FOUND/transactions");
        using var transaction = await client.PostAsJsonAsync("/api/inventory/NOT-FOUND/transactions",
            new { type = "Inbound", quantity = 1, reason = (string?)null });

        Assert.Equal(HttpStatusCode.NotFound, history.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, transaction.StatusCode);
        Assert.Equal(24, (await client.GetFromJsonAsync<InventoryItemResponse[]>("/api/inventory"))![0].Quantity);
    }

    /// <summary>記録済み取引の変更と削除を許可しない。</summary>
    [Fact]
    public async Task TransactionEndpoint_DoesNotAllowEditingOrDeletingRecordedTransactions()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var inbound = await client.PostAsJsonAsync("/api/inventory/P-001/transactions",
            new { type = "Inbound", quantity = 2, reason = "補充" });
        Assert.Equal(HttpStatusCode.Created, inbound.StatusCode);

        using var edit = await client.PutAsJsonAsync("/api/inventory/P-001/transactions",
            new { type = "Adjustment", quantity = -2, reason = "直接編集を試行" });
        using var delete = await client.DeleteAsync("/api/inventory/P-001/transactions");

        Assert.Equal(HttpStatusCode.MethodNotAllowed, edit.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, delete.StatusCode);
        using var stockOverwrite = await client.PutAsJsonAsync("/api/inventory",
            new { partCode = "P-001", quantity = 0 });
        Assert.Equal(HttpStatusCode.MethodNotAllowed, stockOverwrite.StatusCode);
        var items = await client.GetFromJsonAsync<InventoryItemResponse[]>("/api/inventory");
        var history = Assert.IsType<StockTransactionResponse[]>(
            await client.GetFromJsonAsync<StockTransactionResponse[]>("/api/inventory/P-001/transactions"));
        Assert.Equal(26, items![0].Quantity);
        Assert.Equal(new[] { "Inbound", "OpeningBalance" }, history.Select(item => item.Type));
        Assert.Equal(new[] { 2, 24 }, history.Select(item => item.QuantityDelta));
        Assert.Equal("補充", history[0].Reason);
    }
}