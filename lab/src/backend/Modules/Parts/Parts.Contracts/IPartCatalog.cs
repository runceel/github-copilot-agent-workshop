namespace Parts.Contracts;

/// <summary>ほかのモジュールに公開する部品情報。</summary>
/// <param name="Code">部品コード。</param>
/// <param name="Name">部品名。</param>
/// <param name="Category">分類。</param>
/// <param name="MinimumStock">最低在庫数。未設定ならnull。</param>
public sealed record PartSummary(string Code, string Name, string Category, int? MinimumStock = null);

/// <summary>ほかのモジュールが部品情報を読み取るための公開契約。</summary>
public interface IPartCatalog
{
    /// <summary>登録済みの部品をすべて、部品コードの昇順で返す。</summary>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<IReadOnlyList<PartSummary>> ListAsync(CancellationToken cancellationToken);
}