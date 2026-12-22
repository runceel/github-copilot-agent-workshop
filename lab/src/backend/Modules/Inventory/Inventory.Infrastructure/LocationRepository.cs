using Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

internal sealed class LocationRepository(InventoryDbContext db) : ILocationRepository
{
    public async Task<IReadOnlyList<Warehouse>> ListWarehousesAsync(CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<Warehouse>($"""SELECT "Id", "Name" FROM "Warehouses" ORDER BY "Id" """)
            .ToArrayAsync(cancellationToken);

    public async Task<Warehouse?> GetWarehouseAsync(int id, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<Warehouse>($"""SELECT "Id", "Name" FROM "Warehouses" WHERE "Id" = {id}""")
            .ToArrayAsync(cancellationToken)).SingleOrDefault();

    public async Task<Warehouse> CreateWarehouseAsync(string name, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<Warehouse>($"""INSERT INTO "Warehouses" ("Name") VALUES ({name}) RETURNING "Id", "Name" """)
            .ToArrayAsync(cancellationToken)).Single();

    public async Task<Warehouse?> RenameWarehouseAsync(int id, string name, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<Warehouse>($"""UPDATE "Warehouses" SET "Name" = {name} WHERE "Id" = {id} RETURNING "Id", "Name" """)
            .ToArrayAsync(cancellationToken)).SingleOrDefault();

    public async Task<IReadOnlyList<Shelf>?> ListShelvesAsync(int warehouseId, CancellationToken cancellationToken)
    {
        if (!await ExistsAsync(warehouseId, cancellationToken)) return null;
        return await db.Database.SqlQuery<Shelf>($"""SELECT "Id", "WarehouseId", "Name" FROM "Shelves" WHERE "WarehouseId" = {warehouseId} ORDER BY "Id" """)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<Shelf?> GetShelfAsync(int warehouseId, int shelfId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<Shelf>($"""
            SELECT "Id", "WarehouseId", "Name" FROM "Shelves"
            WHERE "WarehouseId" = {warehouseId} AND "Id" = {shelfId}
            """).ToArrayAsync(cancellationToken)).SingleOrDefault();

    public async Task<Shelf?> CreateShelfAsync(int warehouseId, string name, CancellationToken cancellationToken)
    {
        if (!await ExistsAsync(warehouseId, cancellationToken)) return null;
        return (await db.Database.SqlQuery<Shelf>($"""
            INSERT INTO "Shelves" ("WarehouseId", "Name") VALUES ({warehouseId}, {name})
            RETURNING "Id", "WarehouseId", "Name"
            """).ToArrayAsync(cancellationToken)).Single();
    }

    public async Task<Shelf?> RenameShelfAsync(int warehouseId, int shelfId, string name, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<Shelf>($"""
            UPDATE "Shelves" SET "Name" = {name} WHERE "Id" = {shelfId} AND "WarehouseId" = {warehouseId}
            RETURNING "Id", "WarehouseId", "Name"
            """).ToArrayAsync(cancellationToken)).SingleOrDefault();

    private async Task<bool> ExistsAsync(int id, CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<int>($"""SELECT COUNT(*) AS "Value" FROM "Warehouses" WHERE "Id" = {id}""")
            .SingleAsync(cancellationToken) > 0;
}
