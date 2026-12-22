using System.ComponentModel.DataAnnotations;

namespace Api.Parts;

/// <summary>新しい部品の登録内容。</summary>
public sealed record CreatePartRequest
{
    [Required(ErrorMessage = "部品コードを入力してください。")]
    public required string Code { get; init; }

    [Required(ErrorMessage = "部品名を入力してください。")]
    public required string Name { get; init; }

    public string? Category { get; init; }

    [Range(0, int.MaxValue, ErrorMessage = "最低在庫数は0以上の整数で入力してください。")]
    public int? MinimumStock { get; init; }
}

/// <summary>登録済み部品の変更内容。部品コードは変更できません。</summary>
public sealed record UpdatePartRequest
{
    [Required(ErrorMessage = "部品名を入力してください。")]
    public required string Name { get; init; }

    public string? Category { get; init; }

    [Range(0, int.MaxValue, ErrorMessage = "最低在庫数は0以上の整数で入力してください。")]
    public int? MinimumStock { get; init; }
}

/// <summary>一覧と保存結果に表示する部品情報。</summary>
/// <param name="Code">部品コード。</param>
/// <param name="Name">部品名。</param>
/// <param name="Category">分類。</param>
/// <param name="MinimumStock">最低在庫数。未設定ならnull。</param>
public sealed record PartResponse(string Code, string Name, string Category, int? MinimumStock = null);