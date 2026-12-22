namespace Inventory.Application;

/// <summary>倉庫の識別子と名称。</summary>
/// <param name="Id">倉庫ID。</param>
/// <param name="Name">倉庫名。</param>
public sealed record Warehouse(int Id, string Name);
/// <summary>倉庫に属する棚。</summary>
/// <param name="Id">棚ID。</param>
/// <param name="WarehouseId">所属する倉庫のID。</param>
/// <param name="Name">棚名。</param>
public sealed record Shelf(int Id, int WarehouseId, string Name);

/// <summary>倉庫と棚の照会・登録・名称変更を行う保存先。</summary>
public interface ILocationRepository
{
    /// <summary>倉庫をIDの昇順で返す。</summary>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<IReadOnlyList<Warehouse>> ListWarehousesAsync(CancellationToken cancellationToken);
    /// <summary>指定した倉庫を返す。存在しない場合はnull。</summary>
    /// <param name="id">倉庫ID。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<Warehouse?> GetWarehouseAsync(int id, CancellationToken cancellationToken);
    /// <summary>倉庫を登録する。</summary>
    /// <param name="name">倉庫名。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<Warehouse> CreateWarehouseAsync(string name, CancellationToken cancellationToken);
    /// <summary>倉庫名を変更する。存在しない場合はnull。</summary>
    /// <param name="id">倉庫ID。</param>
    /// <param name="name">変更後の名称。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<Warehouse?> RenameWarehouseAsync(int id, string name, CancellationToken cancellationToken);
    /// <summary>倉庫の棚をIDの昇順で返す。倉庫が存在しない場合はnull。</summary>
    /// <param name="warehouseId">倉庫ID。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<IReadOnlyList<Shelf>?> ListShelvesAsync(int warehouseId, CancellationToken cancellationToken);
    /// <summary>指定した倉庫の棚を返す。該当しない場合はnull。</summary>
    /// <param name="warehouseId">倉庫ID。</param>
    /// <param name="shelfId">棚ID。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<Shelf?> GetShelfAsync(int warehouseId, int shelfId, CancellationToken cancellationToken);
    /// <summary>倉庫に棚を登録する。倉庫が存在しない場合はnull。</summary>
    /// <param name="warehouseId">倉庫ID。</param>
    /// <param name="name">棚名。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<Shelf?> CreateShelfAsync(int warehouseId, string name, CancellationToken cancellationToken);
    /// <summary>指定した倉庫の棚名を変更する。棚が該当しない場合はnull。</summary>
    /// <param name="warehouseId">倉庫ID。</param>
    /// <param name="shelfId">棚ID。</param>
    /// <param name="name">変更後の名称。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<Shelf?> RenameShelfAsync(int warehouseId, int shelfId, string name, CancellationToken cancellationToken);
}
