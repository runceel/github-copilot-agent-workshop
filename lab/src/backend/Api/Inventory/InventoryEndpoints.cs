using Inventory.Application;
using Inventory.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Api.Inventory;

/// <summary>在庫照会の1行。quantityがnullの場合は在庫記録がない（数量0とは区別する）。</summary>
/// <param name="PartCode">部品コード。</param>
/// <param name="PartName">部品名。</param>
/// <param name="PartCategory">部品の分類。</param>
/// <param name="Quantity">現在庫数。記録がなければnull。</param>
/// <param name="MinimumStock">最低在庫数。未設定ならnull。</param>
/// <param name="IsBelowMinimum">在庫数が最低在庫数以下か。比較できない場合はnull。</param>
public sealed record InventoryItemResponse(
    string PartCode, string PartName, string PartCategory, int? Quantity,
    int? MinimumStock = null, bool? IsBelowMinimum = null);

/// <summary>入出庫または在庫調整の登録内容。棚IDがnullなら未割当。</summary>
/// <param name="Type">取引種別。</param>
/// <param name="Quantity">入出庫は正数、調整は符号付きの数量。</param>
/// <param name="Reason">取引理由。調整では必須。</param>
/// <param name="ShelfId">対象棚ID。nullは未割当。</param>
public sealed record CreateStockTransactionRequest(string? Type, int Quantity, string? Reason, int? ShelfId = null);

/// <summary>移動元と移動先の棚。nullは未割当。</summary>
/// <param name="SourceShelfId">移動元棚ID。</param>
/// <param name="DestinationShelfId">移動先棚ID。</param>
/// <param name="Quantity">移動する正の数量。</param>
/// <param name="Reason">移動理由。省略可能。</param>
public sealed record CreateStockTransferRequest(int? SourceShelfId, int? DestinationShelfId, int Quantity, string? Reason);

/// <summary>取引履歴の応答。場所が判明しない旧履歴はLocationKnownがfalse。</summary>
/// <param name="Id">取引ID。</param>
/// <param name="PartCode">部品コード。</param>
/// <param name="Type">取引種別。</param>
/// <param name="QuantityDelta">符号付き増減数。移動の場合は0。</param>
/// <param name="CreatedAtUtc">取引時刻。</param>
/// <param name="Reason">取引理由。</param>
/// <param name="ShelfId">取引場所または移動元の棚ID。nullは未割当または不明。</param>
/// <param name="DestinationShelfId">移動先棚ID。未割当または移動以外はnull。</param>
/// <param name="LocationKnown">取引場所が記録されているか。</param>
/// <param name="TransferQuantity">移動数量。移動以外はnull。</param>
public sealed record StockTransactionResponse(
    int Id,
    string PartCode,
    string Type,
    int QuantityDelta,
    DateTimeOffset CreatedAtUtc,
    string? Reason,
    int? ShelfId = null,
    int? DestinationShelfId = null,
    bool LocationKnown = false,
    int? TransferQuantity = null);

/// <summary>在庫照会、取引、場所間移動のAPI。</summary>
public static class InventoryEndpoints
{
    /// <summary>在庫関連のルートを登録する。</summary>
    /// <param name="app">ルートを登録するアプリケーション。</param>
    public static void MapInventory(this WebApplication app)
    {
        var group = app.MapGroup("/api/inventory");

        group.MapGet("/", async (InventoryInquiryService service, CancellationToken cancellationToken) =>
            TypedResults.Ok((await service.ListAsync(cancellationToken)).Select(item =>
                new InventoryItemResponse(item.PartCode, item.PartName, item.PartCategory, item.Quantity,
                    item.MinimumStock, item.IsBelowMinimum))))
            .WithName("ListInventory").WithSummary("部品ごとの在庫数を部品コードの昇順で取得します。");

        group.MapGet("/{partCode}/transactions", async Task<Results<Ok<StockTransactionResponse[]>, ProblemHttpResult>> (
            string partCode, InventoryTransactionService service, CancellationToken cancellationToken) =>
        {
            var transactions = await service.ListTransactionsAsync(partCode, cancellationToken);
            return transactions is null
                ? TypedResults.Problem(statusCode: 404, title: "部品が見つかりません。")
                : TypedResults.Ok(transactions.Select(ToResponse).ToArray());
        }).WithName("ListInventoryTransactions").WithSummary("部品ごとの在庫取引を新しい順で取得します。");

        group.MapGet("/{partCode}/locations", async Task<IResult> (
            string partCode, InventoryTransactionService service, CancellationToken cancellationToken) =>
        {
            var locations = await service.ListLocationsAsync(partCode, cancellationToken);
            return locations is null ? TypedResults.Problem(statusCode: 404, title: "部品が見つかりません。") : TypedResults.Ok(locations);
        }).WithSummary("部品の場所別在庫を取得します。");

        group.MapPost("/{partCode}/transactions", async Task<Results<Created<StockTransactionResponse>, ProblemHttpResult>> (
            string partCode,
            CreateStockTransactionRequest request,
            InventoryTransactionService service,
            CancellationToken cancellationToken) =>
        {
            if (!Enum.TryParse<StockTransactionType>(request.Type, ignoreCase: true, out var type) ||
                type == StockTransactionType.OpeningBalance)
            {
                return TypedResults.Problem(statusCode: 400, title: "取引種別を選択してください。");
            }

            var result = await service.RecordAsync(
                partCode, type, request.Quantity, request.Reason, cancellationToken, request.ShelfId);
            if (result.Transaction is { } recorded)
            {
                return TypedResults.Created(
                    $"/api/inventory/{Uri.EscapeDataString(partCode)}/transactions",
                    ToResponse(recorded));
            }

            return result.Failure switch
            {
                RecordTransactionFailure.PartNotFound =>
                    TypedResults.Problem(statusCode: 404, title: "部品が見つかりません。"),
                RecordTransactionFailure.ReasonRequired =>
                    TypedResults.Problem(statusCode: 400, title: "在庫調整の理由を入力してください。"),
                RecordTransactionFailure.InvalidTransaction =>
                    TypedResults.Problem(statusCode: 400, title: "数量は0以外の整数で入力してください。"),
                RecordTransactionFailure.StockOutOfRange =>
                    TypedResults.Problem(statusCode: 409, title: "在庫数が0未満または上限を超えるため、登録できません。"),
                RecordTransactionFailure.ShelfNotFound =>
                    TypedResults.Problem(statusCode: 404, title: "棚が見つかりません。"),
                _ => TypedResults.Problem(statusCode: 400, title: "在庫取引を登録できませんでした。")
            };
        }).WithName("CreateInventoryTransaction").WithSummary("在庫取引を登録し、現在庫に反映します。");

        group.MapPost("/{partCode}/transfers", async Task<IResult> (
            string partCode, CreateStockTransferRequest request,
            InventoryTransactionService service, CancellationToken cancellationToken) =>
        {
            var result = await service.TransferAsync(partCode, request.SourceShelfId, request.DestinationShelfId,
                request.Quantity, request.Reason, cancellationToken);
            if (result.Transaction is { } recorded)
                return TypedResults.Created($"/api/inventory/{Uri.EscapeDataString(partCode)}/transactions", ToResponse(recorded));
            return result.Failure switch
            {
                RecordTransactionFailure.PartNotFound => TypedResults.Problem(statusCode: 404, title: "部品が見つかりません。"),
                RecordTransactionFailure.ShelfNotFound => TypedResults.Problem(statusCode: 404, title: "棚が見つかりません。"),
                RecordTransactionFailure.StockOutOfRange => TypedResults.Problem(statusCode: 409, title: "移動元の在庫不足または移動先の上限超過です。"),
                _ => TypedResults.Problem(statusCode: 400, title: "移動先と数量を確認してください。")
            };
        }).WithSummary("在庫を場所間で移動します。");
    }

    private static StockTransactionResponse ToResponse(StockTransaction transaction) =>
        new(transaction.Id, transaction.PartCode, transaction.TransactionType.ToString(),
            transaction.QuantityDelta, transaction.CreatedAtUtc, transaction.Reason,
            transaction.ShelfId, transaction.DestinationShelfId, transaction.LocationKnown, transaction.TransferQuantity);
}