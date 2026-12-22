using Parts.Contracts;

namespace Inventory.Application;

/// <summary>在庫照会の1行。<paramref name="Quantity"/>がnullの場合は在庫記録がない。</summary>
/// <param name="PartCode">部品コード。</param>
/// <param name="PartName">部品名。</param>
/// <param name="PartCategory">部品の分類。</param>
/// <param name="Quantity">現在庫数。記録がなければnull。</param>
/// <param name="MinimumStock">最低在庫数。未設定ならnull。</param>
/// <param name="IsBelowMinimum">最低在庫数以下か。比較できない場合はnull。</param>
public sealed record InventoryItem(
    string PartCode, string PartName, string PartCategory, int? Quantity,
    int? MinimumStock = null, bool? IsBelowMinimum = null);

/// <summary>部品モジュールの部品情報と、在庫モジュールの在庫数を組み合わせて一覧にする。</summary>
/// <param name="partCatalog">部品情報の取得先。</param>
/// <param name="stockRepository">在庫情報の取得先。</param>
public sealed class InventoryInquiryService(IPartCatalog partCatalog, IStockRepository stockRepository)
{
    /// <summary>登録済みのすべての部品を部品コードの昇順で返す。部品ごとの問い合わせはしない。</summary>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    public async Task<IReadOnlyList<InventoryItem>> ListAsync(CancellationToken cancellationToken)
    {
        var parts = await partCatalog.ListAsync(cancellationToken);
        var quantities = await stockRepository.GetQuantitiesByPartCodeAsync(cancellationToken);

        return parts
            .Select(part =>
            {
                int? quantity = quantities.TryGetValue(part.Code, out var recordedQuantity)
                    ? recordedQuantity
                    : null;
                // 最低在庫数か在庫記録が未設定なら、比較不能としてnullを返す。
                bool? isBelowMinimum = part.MinimumStock is null || quantity is null
                    ? null
                    : quantity <= part.MinimumStock;

                return new InventoryItem(
                    part.Code, part.Name, part.Category, quantity, part.MinimumStock, isBelowMinimum);
            })
            .ToArray();
    }
}