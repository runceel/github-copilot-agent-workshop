using Inventory.Application;
using Inventory.Domain;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

internal sealed class StockRepository(InventoryDbContext db) : IStockRepository
{
    public async Task<IReadOnlyDictionary<string, int>> GetQuantitiesByPartCodeAsync(
        CancellationToken cancellationToken) =>
        await db.StockItems.AsNoTracking()
            .ToDictionaryAsync(item => item.PartCode, item => item.Quantity, StringComparer.Ordinal, cancellationToken);

    public async Task<bool> TryAddTransactionAsync(
        StockTransaction transaction, CancellationToken cancellationToken)
    {
        await using var databaseTransaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // 条件付き更新で並行取引による負数や上限超過を防ぎ、場所別在庫と同じトランザクションで確定する。
        var changedRows = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "StockItems" ("PartCode", "Quantity")
            SELECT {transaction.PartCode}, CASE WHEN {transaction.QuantityDelta} > 0
                THEN {transaction.QuantityDelta} ELSE 0 END
            WHERE {transaction.QuantityDelta} >= 0
                OR EXISTS (SELECT 1 FROM "StockItems" WHERE "PartCode" = {transaction.PartCode})
            ON CONFLICT ("PartCode") DO UPDATE
                SET "Quantity" = "StockItems"."Quantity" + {transaction.QuantityDelta}
                WHERE "StockItems"."Quantity" + {transaction.QuantityDelta} BETWEEN 0 AND 2147483647;
            """, cancellationToken);

        if (changedRows == 0)
        {
            await databaseTransaction.RollbackAsync(cancellationToken);
            return false;
        }

        if (!await ChangeLocationAsync(transaction.PartCode, transaction.ShelfId, transaction.QuantityDelta, cancellationToken))
        {
            await databaseTransaction.RollbackAsync(cancellationToken);
            return false;
        }

        db.StockTransactions.Add(transaction);
        await db.SaveChangesAsync(cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "TransactionLocations" ("TransactionId", "LocationKey", "IsTransfer")
            VALUES ({transaction.Id}, {transaction.ShelfId ?? 0}, 0);
            """, cancellationToken);
        await databaseTransaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<StockTransaction>> ListTransactionsByPartCodeAsync(
        string partCode, CancellationToken cancellationToken) =>
        await ListHistoryAsync(partCode, cancellationToken);

    private async Task<IReadOnlyList<StockTransaction>> ListHistoryAsync(string partCode, CancellationToken cancellationToken)
    {
        var items = await db.StockTransactions.AsNoTracking()
            .Where(item => item.PartCode == partCode)
            .OrderByDescending(item => item.Id)
            .ToArrayAsync(cancellationToken);
        var locations = await db.Database.SqlQuery<LocationMetadata>($"""
            SELECT l."TransactionId", l."LocationKey", x."InboundId",
                   dest."LocationKey" AS "DestinationKey"
            FROM "TransactionLocations" l
            JOIN "StockTransactions" t ON t."Id" = l."TransactionId"
            LEFT JOIN "StockTransfers" x ON x."OutboundId" = t."Id"
            LEFT JOIN "TransactionLocations" dest ON dest."TransactionId" = x."InboundId"
            WHERE t."PartCode" = {partCode}
            """).ToArrayAsync(cancellationToken);
        var metadata = locations.ToDictionary(item => item.TransactionId);
        // 移動はDB上の出庫・入庫の組を、履歴上では1件の移動にまとめる。
        var hidden = locations.Where(item => item.InboundId.HasValue).Select(item => item.InboundId!.Value).ToHashSet();
        foreach (var item in items)
        {
            if (!metadata.TryGetValue(item.Id, out var location)) continue;
            item.SetLocation(location.LocationKey == 0 ? null : location.LocationKey);
            if (location.InboundId.HasValue)
                item.SetTransfer(location.DestinationKey == 0 ? null : location.DestinationKey, -item.QuantityDelta);
        }
        return items.Where(item => !hidden.Contains(item.Id)).ToArray();
    }

    public async Task<bool> ShelfExistsAsync(int shelfId, CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<int>($"""SELECT COUNT(*) AS "Value" FROM "Shelves" WHERE "Id" = {shelfId}""")
            .SingleAsync(cancellationToken) != 0;

    public async Task<IReadOnlyList<StockLocation>> ListLocationsAsync(string partCode, CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<StockLocation>($"""
            SELECT CASE WHEN s."LocationKey" = 0 THEN NULL ELSE s."LocationKey" END AS "ShelfId",
                   w."Id" AS "WarehouseId", w."Name" AS "WarehouseName", h."Name" AS "ShelfName", s."Quantity"
            FROM "LocationStocks" s
            LEFT JOIN "Shelves" h ON h."Id" = s."LocationKey"
            LEFT JOIN "Warehouses" w ON w."Id" = h."WarehouseId"
            WHERE s."PartCode" = {partCode}
            ORDER BY s."LocationKey"
            """).ToArrayAsync(cancellationToken);

    public async Task<StockTransaction?> TryTransferAsync(string partCode, int? sourceShelfId, int? destinationShelfId,
        int quantity, string? reason, CancellationToken cancellationToken)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await ChangeLocationAsync(partCode, sourceShelfId, -quantity, cancellationToken) ||
            !await ChangeLocationAsync(partCode, destinationShelfId, quantity, cancellationToken))
        {
            await tx.RollbackAsync(cancellationToken);
            return null;
        }
        var at = DateTimeOffset.UtcNow;
        var outgoing = new StockTransaction(partCode, StockTransactionType.Outbound, -quantity, reason, at);
        var incoming = new StockTransaction(partCode, StockTransactionType.Inbound, quantity, reason, at);
        db.StockTransactions.AddRange(outgoing, incoming);
        await db.SaveChangesAsync(cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "TransactionLocations" ("TransactionId", "LocationKey", "IsTransfer")
            VALUES ({outgoing.Id}, {sourceShelfId ?? 0}, 1), ({incoming.Id}, {destinationShelfId ?? 0}, 1);
            INSERT INTO "StockTransfers" ("OutboundId", "InboundId") VALUES ({outgoing.Id}, {incoming.Id});
            """, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        outgoing.SetLocation(sourceShelfId);
        outgoing.SetTransfer(destinationShelfId, quantity);
        return outgoing;
    }

    private async Task<bool> ChangeLocationAsync(string partCode, int? shelfId, int delta, CancellationToken cancellationToken)
    {
        var key = shelfId ?? 0;
        return await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "LocationStocks" ("PartCode", "LocationKey", "Quantity")
            SELECT {partCode}, {key}, CASE WHEN {delta} > 0 THEN {delta} ELSE 0 END
            WHERE {delta} >= 0 OR EXISTS (
                SELECT 1 FROM "LocationStocks" WHERE "PartCode" = {partCode} AND "LocationKey" = {key})
            ON CONFLICT ("PartCode", "LocationKey") DO UPDATE
                SET "Quantity" = "LocationStocks"."Quantity" + {delta}
                WHERE "LocationStocks"."Quantity" + {delta} BETWEEN 0 AND 2147483647;
            """, cancellationToken) != 0;
    }

    private sealed class LocationMetadata
    {
        public int TransactionId { get; set; }
        public int LocationKey { get; set; }
        public int? InboundId { get; set; }
        public int? DestinationKey { get; set; }
    }
}