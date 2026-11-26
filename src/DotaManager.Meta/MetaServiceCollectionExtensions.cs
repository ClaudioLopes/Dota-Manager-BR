using DotaManager.Meta.OpenDota;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;

namespace DotaManager.Meta;

public static class MetaServiceCollectionExtensions
{
    public static IServiceCollection AddOpenDotaMeta(this IServiceCollection services, Action<OpenDotaOptions>? configure = null)
    {
        var opt = services.AddOptions<OpenDotaOptions>();
        if (configure is not null) opt.Configure(configure);
        services.AddSingleton(TimeProvider.System);
        services.AddHttpClient<IOpenDotaClient, OpenDotaClient>((sp, http) =>
            {
                var o = sp.GetRequiredService<IOptions<OpenDotaOptions>>().Value;
                http.BaseAddress = new Uri(o.BaseUrl);
                http.DefaultRequestHeaders.UserAgent.ParseAdd("DotaManager/0.1");
                http.Timeout = TimeSpan.FromMinutes(5);
            })
            .AddResilienceHandler("opendota", builder =>
            {
                builder.AddRetry(new HttpRetryStrategyOptions
                {
                    // 429 do plano gratuito: a janela é de 1 minuto, então o backoff começa em 15 s.
                    MaxRetryAttempts = 6,
                    BackoffType = DelayBackoffType.Exponential,
                    Delay = TimeSpan.FromSeconds(15),
                    MaxDelay = TimeSpan.FromMinutes(2),
                    UseJitter = true,
                });
                builder.AddTimeout(TimeSpan.FromSeconds(120));
            });
        services.AddTransient<MetaSyncService>();
        services.AddTransient<RealData.RealDataService>();
        return services;
    }
}
