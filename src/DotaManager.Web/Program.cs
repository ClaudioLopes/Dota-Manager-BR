using DotaManager.Web;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.JSInterop;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddSingleton<OwnerKey>();
builder.Services.AddScoped(sp =>
{
    var http = new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) };
    http.DefaultRequestHeaders.Add("X-Owner-Key", sp.GetRequiredService<OwnerKey>().Value);
    return http;
});
builder.Services.AddScoped<Api>();

var host = builder.Build();

// Sem login: a chave deste navegador identifica as carreiras dele (fica no localStorage).
var js = host.Services.GetRequiredService<IJSRuntime>();
var key = await js.InvokeAsync<string?>("localStorage.getItem", "dm-owner-key");
if (string.IsNullOrWhiteSpace(key))
{
    key = Guid.NewGuid().ToString("N");
    await js.InvokeVoidAsync("localStorage.setItem", "dm-owner-key", key);
}
host.Services.GetRequiredService<OwnerKey>().Value = key;

await host.RunAsync();

namespace DotaManager.Web
{
    /// <summary>Chave do dono das carreiras deste navegador.</summary>
    public sealed class OwnerKey
    {
        public string Value { get; set; } = "";
    }
}
