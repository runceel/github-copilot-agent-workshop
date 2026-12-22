namespace Inventory.Domain;

/// <summary>在庫履歴に記録される取引種別。</summary>
public enum StockTransactionType
{
    OpeningBalance,
    Inbound,
    Outbound,
    Adjustment,
    Transfer
}

/// <summary>登録済みの在庫増減。訂正も理由付きの在庫調整として追記する。</summary>
public sealed class StockTransaction
{
    private StockTransaction() { }

    /// <summary>種別と数量、理由を検証し、取引時刻をUTCに正規化する。</summary>
    /// <param name="partCode">部品コード。</param>
    /// <param name="transactionType">開始残高、入出庫または調整。移動は別途設定する。</param>
    /// <param name="quantityDelta">符号付き増減数。開始残高は0以上、入庫は正、出庫は負、調整は0以外。</param>
    /// <param name="reason">理由。調整では空白以外の値が必須。</param>
    /// <param name="createdAtUtc">取引時刻。</param>
    public StockTransaction(
        string partCode,
        StockTransactionType transactionType,
        int quantityDelta,
        string? reason,
        DateTimeOffset createdAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partCode);
        if (!Enum.IsDefined(transactionType))
        {
            throw new ArgumentOutOfRangeException(nameof(transactionType));
        }

        var normalizedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        var validQuantity = transactionType switch
        {
            StockTransactionType.OpeningBalance => quantityDelta >= 0,
            StockTransactionType.Inbound => quantityDelta > 0,
            StockTransactionType.Outbound => quantityDelta < 0,
            StockTransactionType.Adjustment => quantityDelta != 0 && normalizedReason is not null,
            _ => false
        };
        if (!validQuantity)
        {
            throw new ArgumentException("取引種別、数量、理由の組み合わせが正しくありません。");
        }

        PartCode = partCode;
        TransactionType = transactionType;
        QuantityDelta = quantityDelta;
        Reason = normalizedReason;
        CreatedAtUtc = createdAtUtc.ToUniversalTime();
    }

    public int Id { get; private set; }

    public string PartCode { get; private set; } = "";

    public StockTransactionType TransactionType { get; private set; }

    /// <summary>在庫に対する符号付き増減数。出庫は負数。</summary>
    public int QuantityDelta { get; private set; }

    public string? Reason { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public int? ShelfId { get; private set; }
    public int? DestinationShelfId { get; private set; }
    public int? TransferQuantity { get; private set; }
    public bool LocationKnown { get; private set; }

    /// <summary>取引場所が判明していることを記録する。</summary>
    /// <param name="shelfId">棚ID。nullは未割当の場所。</param>
    public void SetLocation(int? shelfId)
    {
        ShelfId = shelfId;
        LocationKnown = true;
    }

    /// <summary>取引を場所間の移動として表示するための情報を設定する。</summary>
    /// <param name="destinationShelfId">移動先棚ID。nullは未割当。</param>
    /// <param name="quantity">移動数量。</param>
    public void SetTransfer(int? destinationShelfId, int quantity)
    {
        TransactionType = StockTransactionType.Transfer;
        QuantityDelta = 0;
        DestinationShelfId = destinationShelfId;
        TransferQuantity = quantity;
    }
}
