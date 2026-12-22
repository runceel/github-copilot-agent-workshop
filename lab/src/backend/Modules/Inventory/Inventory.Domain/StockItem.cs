namespace Inventory.Domain;

/// <summary>部品1件分の現在庫。部品コードは部品モジュールの部品を指す。</summary>
public sealed class StockItem
{
    private StockItem() { }

    /// <summary>部品コードと0以上の数量で現在庫を作成する。</summary>
    /// <param name="partCode">空白でない部品コード。</param>
    /// <param name="quantity">0以上の現在庫数。</param>
    public StockItem(string partCode, int quantity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partCode);
        ArgumentOutOfRangeException.ThrowIfNegative(quantity);
        PartCode = partCode;
        Quantity = quantity;
    }

    public string PartCode { get; private set; } = "";

    public int Quantity { get; private set; }
}