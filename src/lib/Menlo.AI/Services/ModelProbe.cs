using Menlo.AI.Configuration;
using Menlo.AI.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net.Http.Headers;

namespace Menlo.AI.Services;

/// <summary>
/// Asks llama-server for its models, with the key model calls use and a short patience. Logs why when the model is
/// unavailable.
/// </summary>
public sealed class ModelProbe(IHttpClientFactory httpClients, IOptions<AiSettings> settings, ILogger<ModelProbe> logger) : IModelProbe
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken)
    {
        if (settings.Value.Endpoint is not { } endpoint)
        {
            return false;
        }

        using CancellationTokenSource patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(Patience);
        try
        {
            using HttpClient client = httpClients.CreateClient(nameof(ModelProbe));
            using HttpRequestMessage request = new(HttpMethod.Get, new Uri($"{endpoint.AbsoluteUri.TrimEnd('/')}/models"));
            if (!string.IsNullOrWhiteSpace(settings.Value.ApiKey))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.Value.ApiKey);
            }

            using HttpResponseMessage response = await client.SendAsync(request, patience.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("The model is unavailable: the model server answered HTTP {StatusCode}.", (int)response.StatusCode);
            }

            return response.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("The model is unavailable: the model server didn't answer within {Patience}.", Patience);
            return false;
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "The model is unavailable: the model server couldn't be reached.");
            return false;
        }
    }
}
