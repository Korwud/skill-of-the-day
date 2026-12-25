using System.Diagnostics;

public sealed record ServiceHealth(string Name, string Status, int? StatusCode, long DurationMs);
public sealed record GatewayHealthReport(string Status, DateTimeOffset CheckedAt, ServiceHealth[] Services);

public sealed class GatewayHealth(IHttpClientFactory clients)
{
    public static readonly string[] Services = ["auth", "profile", "skills", "recommendations", "market", "vacancies"];

    public static void Register(WebApplicationBuilder builder)
    {
        foreach (var name in Services)
        {
            var key = $"ReverseProxy:Clusters:{name}:Destinations:primary:Address";
            if (!Uri.TryCreate(builder.Configuration[key], UriKind.Absolute, out var address) ||
                address.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(address.UserInfo) ||
                address.AbsolutePath != "/" || !string.IsNullOrEmpty(address.Query) || !string.IsNullOrEmpty(address.Fragment))
                throw new InvalidOperationException($"Set {key} to the service HTTP(S) origin.");

            builder.Services.AddHttpClient("readiness-" + name, client =>
            {
                client.BaseAddress = address;
                client.Timeout = TimeSpan.FromSeconds(3);
            }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
            });
        }
        builder.Services.AddSingleton<GatewayHealth>();
    }

    public async Task<GatewayHealthReport> CheckAsync(CancellationToken cancellation)
    {
        // All probes share the caller's cancellation and run in parallel.
        var services = await Task.WhenAll(Services.Select(name => ProbeAsync(name, cancellation)));
        return new(services.All(service => service.Status == "ready") ? "ready" : "unavailable",
            DateTimeOffset.UtcNow, services);
    }

    private async Task<ServiceHealth> ProbeAsync(string name, CancellationToken cancellation)
    {
        var started = Stopwatch.GetTimestamp();
        int? statusCode = null;
        var status = "unavailable";
        try
        {
            // Never forward the visitor's cookies or Bearer, follow redirects or read response bodies.
            using var request = new HttpRequestMessage(HttpMethod.Get, "health/ready");
            using var response = await clients.CreateClient("readiness-" + name)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
            statusCode = (int)response.StatusCode;
            if (response.IsSuccessStatusCode) status = "ready";
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
        {
            cancellation.ThrowIfCancellationRequested();
        }
        return new(name, status, statusCode, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }
}
