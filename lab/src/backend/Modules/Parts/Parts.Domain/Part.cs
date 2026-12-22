namespace Parts.Domain;

/// <summary>部品マスターに登録する部品。部品コードは登録後に変更しない。</summary>
public sealed class Part
{
    /// <summary>部品コードと詳細を検証して部品を作成する。</summary>
    /// <param name="code">空白でない部品コード。</param>
    /// <param name="name">空白でない部品名。</param>
    /// <param name="category">分類。nullは空文字として扱う。</param>
    /// <param name="minimumStock">0以上の最低在庫数。未設定ならnull。</param>
    public Part(string code, string name, string? category, int? minimumStock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        Code = code;
        ChangeDetails(name, category, minimumStock);
    }

    public string Code { get; private set; } = "";

    public string Name { get; private set; } = "";

    /// <summary>未入力の場合は空文字。</summary>
    public string Category { get; private set; } = "";

    /// <summary>未設定の場合はnull。</summary>
    public int? MinimumStock { get; private set; }

    /// <summary>部品コードを変えずに名称、分類、最低在庫数を更新する。</summary>
    /// <param name="name">空白でない部品名。</param>
    /// <param name="category">分類。nullは空文字として扱う。</param>
    /// <param name="minimumStock">0以上の最低在庫数。未設定ならnull。</param>
    public void ChangeDetails(string name, string? category, int? minimumStock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (minimumStock is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumStock), "最低在庫数は0以上である必要があります。");
        }

        Name = name;
        Category = category ?? "";
        MinimumStock = minimumStock;
    }
}