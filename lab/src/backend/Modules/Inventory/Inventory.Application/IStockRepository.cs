namespace Inventory.Application;

using Inventory.Domain;

/// <summary>在庫記録の保存先。実装はInfrastructureにある。</summary>
public interface IStockRepository
{
    /// <summary>すべての在庫記録の数量を、部品コード（大文字と小文字を区別）をキーにして返す。</summary>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<IReadOnlyDictionary<string, int>> GetQuantitiesByPartCodeAsync(CancellationToken cancellationToken);

    /// <summary>現在庫と取引履歴を不可分に保存する。在庫範囲外ならfalse。</summary>
    /// <param name="transaction">保存する取引。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<bool> TryAddTransactionAsync(StockTransaction transaction, CancellationToken cancellationToken);

    /// <summary>指定した部品の取引を新しい順に返す。</summary>
    /// <param name="partCode">部品コード。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<IReadOnlyList<StockTransaction>> ListTransactionsByPartCodeAsync(
        string partCode, CancellationToken cancellationToken);

    /// <summary>棚が存在するかを返す。</summary>
    /// <param name="shelfId">棚ID。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<bool> ShelfExistsAsync(int shelfId, CancellationToken cancellationToken);
    /// <summary>部品の場所別在庫を返す。</summary>
    /// <param name="partCode">部品コード。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<IReadOnlyList<StockLocation>> ListLocationsAsync(string partCode, CancellationToken cancellationToken);
    /// <summary>場所間の在庫と履歴を不可分に更新する。数量を移動できない場合はnull。</summary>
    /// <param name="partCode">部品コード。</param>
    /// <param name="sourceShelfId">移動元の棚ID。nullは未割当。</param>
    /// <param name="destinationShelfId">移動先の棚ID。nullは未割当。</param>
    /// <param name="quantity">移動する正の数量。</param>
    /// <param name="reason">移動理由。省略可能。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<StockTransaction?> TryTransferAsync(string partCode, int? sourceShelfId, int? destinationShelfId,
        int quantity, string? reason, CancellationToken cancellationToken);
}

/// <summary>棚または未割当の場所にある在庫。</summary>
/// <param name="ShelfId">棚ID。未割当ならnull。</param>
/// <param name="WarehouseId">所属倉庫ID。未割当ならnull。</param>
/// <param name="WarehouseName">倉庫名。未割当ならnull。</param>
/// <param name="ShelfName">棚名。未割当ならnull。</param>
/// <param name="Quantity">場所別の在庫数。</param>
public sealed record StockLocation(int? ShelfId, int? WarehouseId, string? WarehouseName, string? ShelfName, int Quantity);