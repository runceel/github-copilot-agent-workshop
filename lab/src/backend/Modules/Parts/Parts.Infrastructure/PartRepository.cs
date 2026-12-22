using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Parts.Application;
using Parts.Domain;

namespace Parts.Infrastructure;

internal sealed class PartRepository(PartsDbContext db, ILogger<PartRepository> logger) : IPartRepository
{
    // SQLITE_CONSTRAINT_PRIMARYKEY と SQLITE_CONSTRAINT_UNIQUE
    private const int PrimaryKeyViolation = 1555;
    private const int UniqueViolation = 2067;

    public async Task<IReadOnlyList<Part>> ListAsync(CancellationToken cancellationToken) =>
        await db.Parts.AsNoTracking().OrderBy(part => part.Code).ToArrayAsync(cancellationToken);

    public Task<Part?> FindAsync(string code, CancellationToken cancellationToken) =>
        db.Parts.SingleOrDefaultAsync(part => part.Code == code, cancellationToken);

    public async Task<bool> TryAddAsync(Part part, CancellationToken cancellationToken)
    {
        var entry = db.Parts.Add(part);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqliteException
            { SqliteExtendedErrorCode: PrimaryKeyViolation or UniqueViolation })
        {
            // 同時登録でも主キー制約で重複を検出する。保存できなかった部品は追跡から外す。
            entry.State = EntityState.Detached;
            logger.LogWarning("Duplicate part code was rejected.");
            return false;
        }
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}