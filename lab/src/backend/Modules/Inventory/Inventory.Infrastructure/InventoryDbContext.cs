using Inventory.Domain;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

internal sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    public DbSet<StockItem> StockItems => Set<StockItem>();

    public DbSet<StockTransaction> StockTransactions => Set<StockTransaction>();

    public DbSet<InventorySchemaMigration> SchemaMigrations => Set<InventorySchemaMigration>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var stockItem = modelBuilder.Entity<StockItem>();
        stockItem.HasKey(item => item.PartCode);
        stockItem.ToTable(table => table.HasCheckConstraint("CK_StockItems_Quantity", "\"Quantity\" >= 0"));
        // 初期データはDBを新規作成したときだけ登録される。P-003は在庫記録があり数量が0の例。
        stockItem.HasData(
            new StockItem("P-001", 24),
            new StockItem("P-002", 500),
            new StockItem("P-003", 0));

        var transaction = modelBuilder.Entity<StockTransaction>();
        transaction.Ignore(item => item.ShelfId);
        transaction.Ignore(item => item.DestinationShelfId);
        transaction.Ignore(item => item.TransferQuantity);
        transaction.Ignore(item => item.LocationKnown);
        transaction.HasKey(item => item.Id);
        transaction.Property(item => item.TransactionType).HasConversion<string>();
        transaction.HasIndex(item => new { item.PartCode, item.Id });
        transaction.ToTable(table => table.HasCheckConstraint(
            "CK_StockTransactions_ValidQuantity",
            "(\"TransactionType\" = 'OpeningBalance' AND \"QuantityDelta\" >= 0) OR " +
            "(\"TransactionType\" = 'Inbound' AND \"QuantityDelta\" > 0) OR " +
            "(\"TransactionType\" = 'Outbound' AND \"QuantityDelta\" < 0) OR " +
            "(\"TransactionType\" = 'Adjustment' AND \"QuantityDelta\" <> 0 AND " +
            "\"Reason\" IS NOT NULL AND length(trim(\"Reason\")) > 0)"));

        modelBuilder.Entity<InventorySchemaMigration>()
            .ToTable("InventorySchemaMigrations")
            .HasKey(migration => migration.Version);
    }
}

internal sealed class InventorySchemaMigration
{
    private InventorySchemaMigration() { }

    public InventorySchemaMigration(int version) => Version = version;

    public int Version { get; private set; }
}