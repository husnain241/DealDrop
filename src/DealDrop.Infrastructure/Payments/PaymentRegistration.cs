using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DealDrop.Application.Payments;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DealDrop.Infrastructure.Payments;

public static class PaymentRegistration
{
    public static IServiceCollection AddPaymentManagement(this IServiceCollection services)
    {
        services.AddOptions<PaymentOptions>().BindConfiguration("PaymentMock")
            .Validate(options => options.IsValid(), "Invalid payment client or reconciliation configuration.").ValidateOnStart();
        services.AddScoped<IPaymentStore, PostgresPaymentStore>();
        services.AddScoped<PaymentService>();
        services.AddScoped<PaymentReconciliation>();
        services.AddHttpClient<IPaymentProvider, PaymentMockClient>((provider, client) =>
        {
            var options = provider.GetRequiredService<IOptions<PaymentOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
            client.MaxResponseContentBufferSize = 4096;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = false
        }).RemoveAllLoggers();
        return services;
    }
}

internal sealed class PaymentMockClient(HttpClient client, IConfiguration configuration) : IPaymentProvider
{
    public async Task<ChargeResult?> SubmitAsync(ProviderPayment payment, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "charges") { Content = JsonContent.Create(payment.Request) };
        request.Headers.Add("Idempotency-Key", payment.Key);
        return (await SendAsync(request, cancellationToken)).Charge;
    }

    public async Task<ChargeLookup> LookupAsync(string key, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "charges/" + Uri.EscapeDataString(key));
        return await SendAsync(request, cancellationToken);
    }

    private async Task<ChargeLookup> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (configuration["PaymentMock:ServiceKey"] is not { Length: >= 32 and <= 128 } key ||
            !request.Headers.TryAddWithoutValidation("X-PaymentMock-Key", key))
        {
            return default;
        }
        try
        {
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound && request.Method == HttpMethod.Get)
            {
                return new(true, null);
            }
            if (response.StatusCode != HttpStatusCode.OK)
            {
                return default;
            }
            return new(false, await response.Content.ReadFromJsonAsync<ChargeResult>(cancellationToken));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return default;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException)
        {
            return default;
        }
    }
}
