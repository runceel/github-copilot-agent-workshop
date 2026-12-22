using Microsoft.EntityFrameworkCore;
using Parts.Domain;

namespace Parts.Infrastructure;

internal sealed class PartsDbContext(DbContextOptions<PartsDbContext> options) : DbContext(options)
{
    public DbSet<Part> Parts => Set<Part>();

    public DbSet<PartsSchemaMigration> SchemaMigrations => Set<PartsSchemaMigration>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var part = modelBuilder.Entity<Part>();
        part.HasKey(item => item.Code);
        // 初期データはDBを新規作成したときだけ登録される。
        part.HasData(
            new Part("P-001", "固定ブラケット", "機構部品"),
            new Part("P-002", "六角ボルト", "締結部品"),
            new Part("P-003", "接続ケーブル", "電気部品"));

        modelBuilder.Entity<PartsSchemaMigration>()
            .ToTable("PartsSchemaMigrations")
            .HasKey(migration => migration.Version);
    }
}

internal sealed class PartsSchemaMigration
{
    private PartsSchemaMigration() { }

    public PartsSchemaMigration(int version) => Version = version;

    public int Version { get; private set; }
}