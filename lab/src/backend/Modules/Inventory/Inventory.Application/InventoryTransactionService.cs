using Inventory.Domain;
using Parts.Contracts;

namespace Inventory.Application;

/// <summary>在庫取引または移動を記録できなかった理由。</summary>
public enum RecordTransactionFailure
{
    None,
    PartNotFound,
    InvalidTransaction,
    ReasonRequired,
    StockOutOfRange,
    ShelfNotFound
}

/// <summary>記録された取引、または失敗理由。</summary>
/// <param name="Transaction">記録された取引。失敗時はnull。</param>
/// <param name="Failure">失敗理由。成功時はNone。</param>
public sealed record RecordTransactionResult(
    StockTransaction? Transaction,
    RecordTransactionFailure Failure);

/// <summary>在庫取引を検証し、部品カタログと取引リポジトリに受け渡す。</summary>
/// <param name="partCatalog">部品情報の取得先。</param>
/// <param name="stockRepository">在庫と取引履歴の保存先。</param>
public sealed class InventoryTransactionService(IPartCatalog partCatalog, IStockRepository stockRepository)
{
    /// <summary>入出庫または理由付き調整を検証し、在庫に反映する。</summary>
    /// <param name="partCode">対象の部品コード。</param>
    /// <param name="transactionType">入庫、出庫または調整。</param>
    /// <param name="quantity">入出庫は正数、調整は0以外の符号付き数量。</param>
    /// <param name="reason">取引理由。調整では必須。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    /// <param name="shelfId">対象棚ID。nullは未割当。</param>
    public async Task<RecordTransactionResult> RecordAsync(
        string partCode,
        StockTransactionType transactionType,
        int quantity,
        string? reason,
        CancellationToken cancellationToken,
        int? shelfId = null)
    {
        var parts = await partCatalog.ListAsync(cancellationToken);
        if (!parts.Any(part => string.Equals(part.Code, partCode, StringComparison.Ordinal)))
        {
            return new(null, RecordTransactionFailure.PartNotFound);
        }

        var quantityDelta = transactionType switch
        {
            StockTransactionType.Inbound when quantity > 0 => quantity,
            StockTransactionType.Outbound when quantity > 0 => -quantity,
            StockTransactionType.Adjustment when quantity != 0 => quantity,
            _ => 0
        };

        if (quantityDelta == 0)
        {
            return new(null, RecordTransactionFailure.InvalidTransaction);
        }

        if (transactionType == StockTransactionType.Adjustment && string.IsNullOrWhiteSpace(reason))
        {
            return new(null, RecordTransactionFailure.ReasonRequired);
        }

        if (shelfId is <= 0 || (shelfId.HasValue && !await stockRepository.ShelfExistsAsync(shelfId.Value, cancellationToken)))
            return new(null, RecordTransactionFailure.ShelfNotFound);

        var transaction = new StockTransaction(
            partCode, transactionType, quantityDelta, reason, DateTimeOffset.UtcNow);
        transaction.SetLocation(shelfId);
        return await stockRepository.TryAddTransactionAsync(transaction, cancellationToken)
            ? new(transaction, RecordTransactionFailure.None)
            : new(null, RecordTransactionFailure.StockOutOfRange);
    }

    /// <summary>場所別在庫を返す。部品が存在しなければnull。</summary>
    /// <param name="partCode">部品コード。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    public async Task<IReadOnlyList<StockLocation>?> ListLocationsAsync(string partCode, CancellationToken cancellationToken)
    {
        if (!(await partCatalog.ListAsync(cancellationToken)).Any(part => string.Equals(part.Code, partCode, StringComparison.Ordinal)))
            return null;
        return await stockRepository.ListLocationsAsync(partCode, cancellationToken);
    }

    /// <summary>異なる場所の間で在庫を移動する。</summary>
    /// <param name="partCode">部品コード。</param>
    /// <param name="sourceShelfId">移動元の棚ID。nullは未割当。</param>
    /// <param name="destinationShelfId">移動先の棚ID。nullは未割当。</param>
    /// <param name="quantity">移動する正の数量。</param>
    /// <param name="reason">移動理由。省略可能。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    public async Task<RecordTransactionResult> TransferAsync(string partCode, int? sourceShelfId, int? destinationShelfId,
        int quantity, string? reason, CancellationToken cancellationToken)
    {
        if (!(await partCatalog.ListAsync(cancellationToken)).Any(part => string.Equals(part.Code, partCode, StringComparison.Ordinal)))
            return new(null, RecordTransactionFailure.PartNotFound);
        if (quantity <= 0 || sourceShelfId == destinationShelfId)
            return new(null, RecordTransactionFailure.InvalidTransaction);
        foreach (var shelfId in new[] { sourceShelfId, destinationShelfId })
            if (shelfId is <= 0 || (shelfId.HasValue && !await stockRepository.ShelfExistsAsync(shelfId.Value, cancellationToken)))
                return new(null, RecordTransactionFailure.ShelfNotFound);
        var transaction = await stockRepository.TryTransferAsync(partCode, sourceShelfId, destinationShelfId, quantity, reason, cancellationToken);
        return transaction is not null ? new(transaction, RecordTransactionFailure.None) : new(null, RecordTransactionFailure.StockOutOfRange);
    }

    /// <summary>取引履歴を新しい順に返す。部品が存在しなければnull。</summary>
    /// <param name="partCode">部品コード。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    public async Task<IReadOnlyList<StockTransaction>?> ListTransactionsAsync(
        string partCode, CancellationToken cancellationToken)
    {
        var parts = await partCatalog.ListAsync(cancellationToken);
        if (!parts.Any(part => string.Equals(part.Code, partCode, StringComparison.Ordinal)))
        {
            return null;
        }

        return await stockRepository.ListTransactionsByPartCodeAsync(partCode, cancellationToken);
    }
}
