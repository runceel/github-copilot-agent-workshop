using System.Net;
using System.Net.Http.Json;
using Api.Parts;

namespace Api.Tests;

/// <summary>部品マスターAPIの登録、変更、入力検証をテストする。</summary>
public sealed class PartApiTests
{
    /// <summary>初期部品をコード順に取得する。</summary>
    [Fact]
    public async Task List_ReturnsAllSeedPartsInCodeOrder()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var parts = await client.GetFromJsonAsync<PartResponse[]>("/api/parts");

        Assert.Equal(
            new[] {
                new PartResponse("P-001", "固定ブラケット", "機構部品"),
                new PartResponse("P-002", "六角ボルト", "締結部品"),
                new PartResponse("P-003", "接続ケーブル", "電気部品")
            }, parts);
    }

    /// <summary>登録後の詳細変更がコードを変えずに保存される。</summary>
    [Fact]
    public async Task Create_ThenEdit_PersistsPartDetailsAndMinimumStockWithoutChangingCode()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var created = await client.PostAsJsonAsync("/api/parts",
            new { code = "P-004", name = "保護カバー", category = "機構部品", minimumStock = 5 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("/api/parts/by-code?code=P-004", created.Headers.Location?.OriginalString);

        using var updated = await client.PutAsJsonAsync("/api/parts/by-code?code=P-004",
            new { name = "保護カバー（大）", category = "", minimumStock = 0 });

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(new PartResponse("P-004", "保護カバー（大）", "", 0),
            await client.GetFromJsonAsync<PartResponse>("/api/parts/by-code?code=P-004"));
        Assert.Equal(4, (await client.GetFromJsonAsync<PartResponse[]>("/api/parts"))!.Length);

        using var cleared = await client.PutAsJsonAsync("/api/parts/by-code?code=P-004",
            new { name = "保護カバー（大）", category = "", minimumStock = (int?)null });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Equal(new PartResponse("P-004", "保護カバー（大）", ""),
            await client.GetFromJsonAsync<PartResponse>("/api/parts/by-code?code=P-004"));
    }

    /// <summary>登録時と更新時に負の最低在庫数を拒否する。</summary>
    [Fact]
    public async Task MinimumStock_NegativeValueIsRejectedOnCreateAndUpdate()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var rejectedCreate = await client.PostAsJsonAsync("/api/parts",
            new { code = "P-004", name = "保護カバー", minimumStock = -1 });
        using var setMinimum = await client.PutAsJsonAsync("/api/parts/by-code?code=P-001",
            new { name = "固定ブラケット", category = "機構部品", minimumStock = 8 });
        using var rejectedUpdate = await client.PutAsJsonAsync("/api/parts/by-code?code=P-001",
            new { name = "固定ブラケット", category = "機構部品", minimumStock = -1 });

        Assert.Equal(HttpStatusCode.BadRequest, rejectedCreate.StatusCode);
        Assert.Equal(HttpStatusCode.OK, setMinimum.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, rejectedUpdate.StatusCode);
        Assert.Equal(3, (await client.GetFromJsonAsync<PartResponse[]>("/api/parts"))!.Length);
        Assert.Equal(new PartResponse("P-001", "固定ブラケット", "機構部品", 8),
            await client.GetFromJsonAsync<PartResponse>("/api/parts/by-code?code=P-001"));
    }

    /// <summary>旧DBに最低在庫数列を追加し、再起動後もデータを保持する。</summary>
    [Fact]
    public async Task Initialize_AddsMinimumStockToLegacyPartsDatabaseAndPreservesDataAcrossRestart()
    {
        var directory = Directory.CreateTempSubdirectory("parts-api-tests-");
        var partsPath = Path.Combine(directory.FullName, "parts.db");
        var inventoryPath = Path.Combine(directory.FullName, "inventory.db");
        try
        {
            await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={partsPath}"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE "Parts" (
                        "Code" TEXT NOT NULL PRIMARY KEY,
                        "Name" TEXT NOT NULL,
                        "Category" TEXT NOT NULL
                    );
                    INSERT INTO "Parts" ("Code", "Name", "Category")
                    VALUES ('P-OLD', '旧DB部品', '旧分類');
                    """;
                await command.ExecuteNonQueryAsync();
            }

            using (var first = new ApiFactory(partsPath, inventoryPath))
            using (var client = first.CreateClient())
            {
                var parts = await client.GetFromJsonAsync<PartResponse[]>("/api/parts");
                Assert.Equal(new[] { new PartResponse("P-OLD", "旧DB部品", "旧分類") }, parts);

                using var updated = await client.PutAsJsonAsync("/api/parts/by-code?code=P-OLD",
                    new { name = "旧DB部品", category = "旧分類", minimumStock = 6 });
                Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
            }

            using (var second = new ApiFactory(partsPath, inventoryPath))
            using (var client = second.CreateClient())
            {
                Assert.Equal(new[] { new PartResponse("P-OLD", "旧DB部品", "旧分類", 6) },
                    await client.GetFromJsonAsync<PartResponse[]>("/api/parts"));
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            directory.Delete(recursive: true);
        }
    }

    /// <summary>重複コードを拒否し、元の部品を保持する。</summary>
    [Fact]
    public async Task Create_DuplicateCode_ReturnsConflictAndPreservesOriginal()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        using var result = await client.PostAsJsonAsync("/api/parts",
            new { code = "P-001", name = "別の部品", category = "" });

        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        Assert.Equal(new PartResponse("P-001", "固定ブラケット", "機構部品"),
            await client.GetFromJsonAsync<PartResponse>("/api/parts/by-code?code=P-001"));
    }

    /// <summary>必須項目の欠落や空白を保存せずに拒否する。</summary>
    [Fact]
    public async Task RequiredInputs_RejectMissingOrWhitespaceWithoutSaving()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var blankCode = await client.PostAsJsonAsync("/api/parts",
            new { code = " ", name = "保護カバー" });
        using var missingName = await client.PostAsJsonAsync("/api/parts",
            new { code = "P-004" });
        using var blankName = await client.PutAsJsonAsync("/api/parts/by-code?code=P-001",
            new { name = " " });

        Assert.Equal(HttpStatusCode.BadRequest, blankCode.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingName.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, blankName.StatusCode);
        Assert.Equal(3, (await client.GetFromJsonAsync<PartResponse[]>("/api/parts"))!.Length);
        Assert.Equal(new PartResponse("P-001", "固定ブラケット", "機構部品"),
            await client.GetFromJsonAsync<PartResponse>("/api/parts/by-code?code=P-001"));
    }

    /// <summary>必須項目が空または空白の登録を拒否する。</summary>
    /// <param name="caseName">検証するケース名。</param>
    /// <param name="code">入力する部品コード。</param>
    /// <param name="name">入力する部品名。</param>
    [Theory]
    [InlineData("Empty code", "", "保護カバー")]
    [InlineData("Whitespace code", " ", "保護カバー")]
    [InlineData("Empty name", "P-004", "")]
    [InlineData("Whitespace name", "P-004", " ")]
    public async Task Create_EmptyOrWhitespaceRequiredFields_AreRejected(
        string caseName, string code, string name)
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/parts", new { code, name });

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest,
            $"{caseName}: expected BadRequest, got {(int)response.StatusCode}.");
        Assert.Equal(3, (await client.GetFromJsonAsync<PartResponse[]>("/api/parts"))!.Length);
    }

    /// <summary>更新内容に部品コードが含まれる場合は拒否し、元の情報を保持する。</summary>
    [Fact]
    public async Task Edit_CodeInPayload_IsRejectedAndPreservesOriginal()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        using var result = await client.PutAsJsonAsync("/api/parts/by-code?code=P-001",
            new { code = "P-999", name = "別の部品", category = "" });

        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Equal(new PartResponse("P-001", "固定ブラケット", "機構部品"),
            await client.GetFromJsonAsync<PartResponse>("/api/parts/by-code?code=P-001"));
        using var missing = await client.GetAsync("/api/parts/by-code?code=P-999");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    /// <summary>存在しない部品の取得と更新は見つからない結果を返す。</summary>
    [Fact]
    public async Task MissingPart_GetAndEdit_ReturnNotFound()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        using var get = await client.GetAsync("/api/parts/by-code?code=NOT-FOUND");
        using var edit = await client.PutAsJsonAsync("/api/parts/by-code?code=NOT-FOUND",
            new { name = "保護カバー", category = "" });

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode);
    }

    /// <summary>URLの特殊文字を含むコードの部品を取得・更新できる。</summary>
    /// <param name="code">特殊文字を含む部品コード。</param>
    [Theory]
    [InlineData("P/004")]
    [InlineData("P%004")]
    public async Task Create_CodeWithUrlCharacters_CanBeRetrievedAndEdited(string code)
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var created = await client.PostAsJsonAsync("/api/parts", new { code, name = "保護カバー" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var location = Assert.IsType<Uri>(created.Headers.Location);
        Assert.Equal(new PartResponse(code, "保護カバー", ""),
            await client.GetFromJsonAsync<PartResponse>(location));

        using var updated = await client.PutAsJsonAsync(location, new { name = "保護カバー（大）" });

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(new PartResponse(code, "保護カバー（大）", ""),
            await client.GetFromJsonAsync<PartResponse>(location));
    }

    /// <summary>大文字小文字だけが異なるコードを別の部品として扱う。</summary>
    [Fact]
    public async Task Create_CodeDifferingOnlyByCase_IsTreatedAsDistinct()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        using var created = await client.PostAsJsonAsync("/api/parts",
            new { code = "p-001", name = "小文字コード部品", category = "" });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(new PartResponse("P-001", "固定ブラケット", "機構部品"),
            await client.GetFromJsonAsync<PartResponse>("/api/parts/by-code?code=P-001"));
        Assert.Equal(new PartResponse("p-001", "小文字コード部品", ""),
            await client.GetFromJsonAsync<PartResponse>("/api/parts/by-code?code=p-001"));
        Assert.Equal(new[] { "P-001", "P-002", "P-003", "p-001" },
            (await client.GetFromJsonAsync<PartResponse[]>("/api/parts"))!.Select(part => part.Code));
    }

    /// <summary>削除操作はサポートせず、既存部品を保持する。</summary>
    [Fact]
    public async Task DeletePart_IsNotSupportedAndPreservesExistingPart()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.DeleteAsync("/api/parts/by-code?code=P-001");

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(3, (await client.GetFromJsonAsync<PartResponse[]>("/api/parts"))!.Length);
        Assert.Equal(new PartResponse("P-001", "固定ブラケット", "機構部品"),
            await client.GetFromJsonAsync<PartResponse>("/api/parts/by-code?code=P-001"));
    }
}
