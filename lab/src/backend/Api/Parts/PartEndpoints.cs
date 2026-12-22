using Microsoft.AspNetCore.Http.HttpResults;
using Parts.Application;

namespace Api.Parts;

/// <summary>部品マスターのAPI。</summary>
public static class PartEndpoints
{
    /// <summary>部品の照会、登録、更新ルートを登録する。</summary>
    /// <param name="app">ルートを登録するアプリケーション。</param>
    public static void MapParts(this WebApplication app)
    {
        var group = app.MapGroup("/api/parts");

        group.MapGet("/", async (PartService service, CancellationToken cancellationToken) =>
            TypedResults.Ok((await service.ListAsync(cancellationToken)).Select(ToResponse)))
            .WithName("ListParts").WithSummary("登録済みの部品をすべて取得します。");

        group.MapGet("/by-code", async Task<Results<Ok<PartResponse>, ProblemHttpResult>> (
            string code, PartService service, CancellationToken cancellationToken) =>
        {
            var part = await service.GetAsync(code, cancellationToken);
            return part is null
                ? TypedResults.Problem(statusCode: 404, title: "部品が見つかりません。")
                : TypedResults.Ok(ToResponse(part));
        }).WithName("GetPart").WithSummary("部品コードで部品を取得します。");

        group.MapPost("/", async Task<Results<Created<PartResponse>, ProblemHttpResult>> (
            CreatePartRequest request, PartService service, CancellationToken cancellationToken) =>
        {
            var part = await service.TryCreateAsync(
                request.Code, request.Name, request.Category, request.MinimumStock, cancellationToken);
            return part is null
                ? TypedResults.Problem(statusCode: 409, title: "同じ部品コードが登録されています。")
                : TypedResults.Created($"/api/parts/by-code?code={Uri.EscapeDataString(part.Code)}", ToResponse(part));
        }).WithName("CreatePart").WithSummary("新しい部品を登録します。");

        group.MapPut("/by-code", async Task<Results<Ok<PartResponse>, ProblemHttpResult>> (
            string code, UpdatePartRequest request, PartService service, CancellationToken cancellationToken) =>
        {
            var part = await service.UpdateAsync(
                code, request.Name, request.Category, request.MinimumStock, cancellationToken);
            return part is null
                ? TypedResults.Problem(statusCode: 404, title: "部品が見つかりません。")
                : TypedResults.Ok(ToResponse(part));
        }).WithName("UpdatePart").WithSummary("部品名、分類、最低在庫数を変更します。");
    }

    private static PartResponse ToResponse(PartDetails part) =>
        new(part.Code, part.Name, part.Category, part.MinimumStock);
}