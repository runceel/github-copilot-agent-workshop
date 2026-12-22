using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Parts.Application;

namespace Parts.Infrastructure;

/// <summary>部品の永続化サービスとデータベースの初期化。</summary>
public static class PartsInfrastructureExtensions
{
    /// <summary>SQLiteの部品データベースとリポジトリを登録する。</summary>
    /// <param name="services">登録先のサービスコレクション。</param>
    /// <param name="connectionString">部品データベースの接続文字列。</param>
    public static IServiceCollection AddPartsInfrastructure(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<PartsDbContext>(options => options.UseSqlite(connectionString));
        services.AddScoped<IPartRepository, PartRepository>();
        return services;
    }

    /// <summary>DBを作成し、既存DBにも最低在庫数列をデータ保持で追加する。</summary>
    /// <param name="services">登録済みサービスのプロバイダー。</param>
    public static async Task InitializePartsDatabaseAsync(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PartsDbContext>();
        await db.Database.EnsureCreatedAsync();

        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "PartsSchemaMigrations" (
                "Version" INTEGER NOT NULL CONSTRAINT "PK_PartsSchemaMigrations" PRIMARY KEY
            );
            """);

        if (!await db.SchemaMigrations.AnyAsync(migration => migration.Version == 1))
        {
            var minimumStockColumnExists = await db.Database.SqlQueryRaw<long>("""
                SELECT COUNT(*) AS "Value"
                FROM pragma_table_info('Parts')
                WHERE "name" = 'MinimumStock'
                """).SingleAsync() > 0;

            if (!minimumStockColumnExists)
            {
                await db.Database.ExecuteSqlRawAsync("""
                    ALTER TABLE "Parts" ADD COLUMN "MinimumStock" INTEGER NULL;
                    """);
            }

            db.SchemaMigrations.Add(new PartsSchemaMigration(1));
            await db.SaveChangesAsync();
        }

        await transaction.CommitAsync();
    }
}