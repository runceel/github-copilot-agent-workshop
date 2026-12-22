using Inventory.Application;
using Inventory.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Inventory.Infrastructure;

/// <summary>在庫の永続化サービスとデータベースの初期化。</summary>
public static class InventoryInfrastructureExtensions
{
    /// <summary>SQLiteの在庫データベースとリポジトリを登録する。</summary>
    /// <param name="services">登録先のサービスコレクション。</param>
    /// <param name="connectionString">在庫データベースの接続文字列。</param>
    public static IServiceCollection AddInventoryInfrastructure(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<InventoryDbContext>(options => options.UseSqlite(connectionString));
        services.AddScoped<IStockRepository, StockRepository>();
        services.AddScoped<ILocationRepository, LocationRepository>();
        return services;
    }

    /// <summary>DBを作成し、旧在庫記録を一度だけ開始残高として取引履歴へ移す。</summary>
    /// <param name="services">登録済みサービスのプロバイダー。</param>
    public static async Task InitializeInventoryDatabaseAsync(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await db.Database.EnsureCreatedAsync();

        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "StockTransactions" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_StockTransactions" PRIMARY KEY AUTOINCREMENT,
                "PartCode" TEXT NOT NULL,
                "TransactionType" TEXT NOT NULL,
                "QuantityDelta" INTEGER NOT NULL,
                "Reason" TEXT NULL,
                "CreatedAtUtc" TEXT NOT NULL,
                CONSTRAINT "CK_StockTransactions_ValidQuantity" CHECK (
                    ("TransactionType" = 'OpeningBalance' AND "QuantityDelta" >= 0) OR
                    ("TransactionType" = 'Inbound' AND "QuantityDelta" > 0) OR
                    ("TransactionType" = 'Outbound' AND "QuantityDelta" < 0) OR
                    ("TransactionType" = 'Adjustment' AND "QuantityDelta" <> 0 AND
                     "Reason" IS NOT NULL AND length(trim("Reason")) > 0)
                )
            );
            CREATE INDEX IF NOT EXISTS "IX_StockTransactions_PartCode_Id"
                ON "StockTransactions" ("PartCode", "Id");
            CREATE TABLE IF NOT EXISTS "InventorySchemaMigrations" (
                "Version" INTEGER NOT NULL CONSTRAINT "PK_InventorySchemaMigrations" PRIMARY KEY
            );
            """);

        if (!await db.SchemaMigrations.AnyAsync(migration => migration.Version == 1))
        {
            var openingBalances = await db.StockItems.AsNoTracking().ToArrayAsync();
            db.StockTransactions.AddRange(openingBalances.Select(item => new StockTransaction(
                item.PartCode,
                StockTransactionType.OpeningBalance,
                item.Quantity,
                null,
                DateTimeOffset.UtcNow)));
            db.SchemaMigrations.Add(new InventorySchemaMigration(1));
            await db.SaveChangesAsync();
        }

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "Warehouses" (
                "Id" INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                "Name" TEXT NOT NULL CHECK (length(trim("Name")) > 0)
            );
            CREATE TABLE IF NOT EXISTS "Shelves" (
                "Id" INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                "WarehouseId" INTEGER NOT NULL REFERENCES "Warehouses" ("Id"),
                "Name" TEXT NOT NULL CHECK (length(trim("Name")) > 0)
            );
            CREATE TABLE IF NOT EXISTS "LocationStocks" (
                "PartCode" TEXT NOT NULL REFERENCES "StockItems" ("PartCode"),
                "LocationKey" INTEGER NOT NULL CHECK ("LocationKey" >= 0),
                "Quantity" INTEGER NOT NULL CHECK ("Quantity" BETWEEN 0 AND 2147483647),
                PRIMARY KEY ("PartCode", "LocationKey")
            );
            CREATE TABLE IF NOT EXISTS "TransactionLocations" (
                "TransactionId" INTEGER NOT NULL PRIMARY KEY REFERENCES "StockTransactions" ("Id"),
                "LocationKey" INTEGER NOT NULL CHECK ("LocationKey" >= 0),
                "IsTransfer" INTEGER NOT NULL CHECK ("IsTransfer" IN (0, 1))
            );
            CREATE TABLE IF NOT EXISTS "StockTransfers" (
                "OutboundId" INTEGER NOT NULL PRIMARY KEY REFERENCES "StockTransactions" ("Id"),
                "InboundId" INTEGER NOT NULL UNIQUE REFERENCES "StockTransactions" ("Id")
            );
            """);

        // 従来の総在庫は初回だけ未割当の場所（キー0）に移し、再起動時の二重計上を防ぐ。
        if (!await db.SchemaMigrations.AnyAsync(migration => migration.Version == 2))
        {
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO "LocationStocks" ("PartCode", "LocationKey", "Quantity")
                SELECT "PartCode", 0, "Quantity" FROM "StockItems";
                """);
            db.SchemaMigrations.Add(new InventorySchemaMigration(2));
            await db.SaveChangesAsync();
        }

        await transaction.CommitAsync();
    }
}