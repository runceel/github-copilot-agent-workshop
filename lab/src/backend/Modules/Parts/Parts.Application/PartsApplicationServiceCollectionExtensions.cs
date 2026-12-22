using Microsoft.Extensions.DependencyInjection;
using Parts.Contracts;

namespace Parts.Application;

/// <summary>部品アプリケーションサービスの登録。</summary>
public static class PartsApplicationServiceCollectionExtensions
{
    /// <summary>部品サービスと他モジュール向けカタログを登録する。</summary>
    /// <param name="services">登録先のサービスコレクション。</param>
    public static IServiceCollection AddPartsApplication(this IServiceCollection services)
    {
        services.AddScoped<PartService>();
        services.AddScoped<IPartCatalog, PartCatalog>();
        return services;
    }
}