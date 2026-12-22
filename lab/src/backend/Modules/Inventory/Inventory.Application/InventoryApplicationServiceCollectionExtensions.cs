using Microsoft.Extensions.DependencyInjection;

namespace Inventory.Application;

/// <summary>在庫アプリケーションサービスの登録。</summary>
public static class InventoryApplicationServiceCollectionExtensions
{
    /// <summary>在庫照会と取引のサービスをスコープ単位で登録する。</summary>
    /// <param name="services">登録先のサービスコレクション。</param>
    public static IServiceCollection AddInventoryApplication(this IServiceCollection services)
    {
        services.AddScoped<InventoryInquiryService>();
        services.AddScoped<InventoryTransactionService>();
        return services;
    }
}