using Parts.Domain;

namespace Parts.Application;

/// <summary>部品の保存先。実装はInfrastructureにある。</summary>
public interface IPartRepository
{
    /// <summary>すべての部品を部品コードの昇順で返す。</summary>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<IReadOnlyList<Part>> ListAsync(CancellationToken cancellationToken);

    /// <summary>変更して保存するために部品を取得する。見つからなければnull。</summary>
    /// <param name="code">取得する部品のコード。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<Part?> FindAsync(string code, CancellationToken cancellationToken);

    /// <summary>部品を追加して保存する。同じ部品コードが登録済みならfalseを返し、何も保存しない。</summary>
    /// <param name="part">追加する部品。</param>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task<bool> TryAddAsync(Part part, CancellationToken cancellationToken);

    /// <summary><see cref="FindAsync"/>で取得した部品の変更を保存する。</summary>
    /// <param name="cancellationToken">操作のキャンセル通知。</param>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}