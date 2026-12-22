using Inventory.Application;

namespace Api.Inventory;

/// <summary>倉庫または棚の名称。</summary>
/// <param name="Name">登録または変更する名称。</param>
public sealed record LocationNameRequest(string? Name);

/// <summary>倉庫と棚を管理するAPIエンドポイントを定義します。</summary>
public static class LocationEndpoints
{
    /// <summary>倉庫と棚の照会、登録、名称変更のルートを登録します。</summary>
    /// <param name="app">ルートを登録するアプリケーション。</param>
    public static void MapLocations(this WebApplication app)
    {
        var warehouses = app.MapGroup("/api/warehouses");
        warehouses.MapGet("/", async (ILocationRepository repository, CancellationToken ct) =>
            TypedResults.Ok(await repository.ListWarehousesAsync(ct)));
        warehouses.MapGet("/{warehouseId:int}", async Task<IResult> (int warehouseId, ILocationRepository repository, CancellationToken ct) =>
        {
            var item = await repository.GetWarehouseAsync(warehouseId, ct);
            return item is null ? TypedResults.Problem(statusCode: 404, title: "倉庫が見つかりません。") : TypedResults.Ok(item);
        });
        warehouses.MapPost("/", async Task<IResult> (LocationNameRequest request, ILocationRepository repository, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name)) return TypedResults.Problem(statusCode: 400, title: "名称を入力してください。");
            var item = await repository.CreateWarehouseAsync(request.Name.Trim(), ct);
            return TypedResults.Created($"/api/warehouses/{item.Id}", item);
        });
        warehouses.MapPut("/{warehouseId:int}", async Task<IResult> (int warehouseId, LocationNameRequest request, ILocationRepository repository, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name)) return TypedResults.Problem(statusCode: 400, title: "名称を入力してください。");
            var item = await repository.RenameWarehouseAsync(warehouseId, request.Name.Trim(), ct);
            return item is null ? TypedResults.Problem(statusCode: 404, title: "倉庫が見つかりません。") : TypedResults.Ok(item);
        });
        // 棚の操作は倉庫IDを含むルートに限定し、別の倉庫に属する棚は見つからないものとして扱う。
        warehouses.MapGet("/{warehouseId:int}/shelves", async Task<IResult> (int warehouseId, ILocationRepository repository, CancellationToken ct) =>
        {
            var items = await repository.ListShelvesAsync(warehouseId, ct);
            return items is null ? TypedResults.Problem(statusCode: 404, title: "倉庫が見つかりません。") : TypedResults.Ok(items);
        });
        warehouses.MapGet("/{warehouseId:int}/shelves/{shelfId:int}", async Task<IResult> (int warehouseId, int shelfId, ILocationRepository repository, CancellationToken ct) =>
        {
            var item = await repository.GetShelfAsync(warehouseId, shelfId, ct);
            return item is null ? TypedResults.Problem(statusCode: 404, title: "棚が見つかりません。") : TypedResults.Ok(item);
        });
        warehouses.MapPost("/{warehouseId:int}/shelves", async Task<IResult> (int warehouseId, LocationNameRequest request, ILocationRepository repository, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name)) return TypedResults.Problem(statusCode: 400, title: "名称を入力してください。");
            var item = await repository.CreateShelfAsync(warehouseId, request.Name.Trim(), ct);
            return item is null ? TypedResults.Problem(statusCode: 404, title: "倉庫が見つかりません。")
                : TypedResults.Created($"/api/warehouses/{warehouseId}/shelves/{item.Id}", item);
        });
        warehouses.MapPut("/{warehouseId:int}/shelves/{shelfId:int}", async Task<IResult> (int warehouseId, int shelfId, LocationNameRequest request, ILocationRepository repository, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name)) return TypedResults.Problem(statusCode: 400, title: "名称を入力してください。");
            var item = await repository.RenameShelfAsync(warehouseId, shelfId, request.Name.Trim(), ct);
            return item is null ? TypedResults.Problem(statusCode: 404, title: "棚が見つかりません。") : TypedResults.Ok(item);
        });
    }
}
