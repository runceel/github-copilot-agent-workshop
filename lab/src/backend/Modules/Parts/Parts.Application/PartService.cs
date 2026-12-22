using Parts.Domain;

namespace Parts.Application;

/// <summary>部品の詳細と任意の最低在庫数。</summary>
/// <param name="Code">部品コード。</param>
/// <param name="Name">部品名。</param>
/// <param name="Category">分類。</param>
/// <param name="MinimumStock">最低在庫数。未設定ならnull。</param>
public sealed record PartDetails(string Code, string Name, string Category, int? MinimumStock = null);

/// <summary>部品マスターの一覧・登録・変更。</summary>
/// <param name="repository">部品の保存先。</param>
public sealed class PartService(IPartRepository repository)
{
    /// <summary>部品をコードの昇順で返す。</summary>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    public async Task<IReadOnlyList<PartDetails>> ListAsync(CancellationToken cancellationToken) =>
        (await repository.ListAsync(cancellationToken)).Select(ToDetails).ToArray();

    /// <summary>見つからなければnull。</summary>
    /// <param name="code">取得する部品のコード。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    public async Task<PartDetails?> GetAsync(string code, CancellationToken cancellationToken)
    {
        var part = await repository.FindAsync(code, cancellationToken);
        return part is null ? null : ToDetails(part);
    }

    /// <summary>同じ部品コードが登録済みならnull。</summary>
    /// <param name="code">登録する部品コード。</param>
    /// <param name="name">部品名。</param>
    /// <param name="category">分類。nullは空文字として扱う。</param>
    /// <param name="minimumStock">最低在庫数。未設定ならnull。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    public async Task<PartDetails?> TryCreateAsync(
        string code, string name, string? category, int? minimumStock, CancellationToken cancellationToken)
    {
        var part = new Part(code, name, category, minimumStock);
        return await repository.TryAddAsync(part, cancellationToken) ? ToDetails(part) : null;
    }

    /// <summary>部品名・分類・最低在庫数を変更する。部品が見つからなければnull。</summary>
    /// <param name="code">変更する部品のコード。</param>
    /// <param name="name">変更後の部品名。</param>
    /// <param name="category">変更後の分類。nullは空文字として扱う。</param>
    /// <param name="minimumStock">変更後の最低在庫数。未設定ならnull。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    public async Task<PartDetails?> UpdateAsync(
        string code, string name, string? category, int? minimumStock, CancellationToken cancellationToken)
    {
        var part = await repository.FindAsync(code, cancellationToken);
        if (part is null)
        {
            return null;
        }

        part.ChangeDetails(name, category, minimumStock);
        await repository.SaveChangesAsync(cancellationToken);
        return ToDetails(part);
    }

    private static PartDetails ToDetails(Part part) =>
        new(part.Code, part.Name, part.Category, part.MinimumStock);
}