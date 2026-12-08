using Menlo.AI.Configuration;
using Menlo.AI.Interfaces;
using Microsoft.Extensions.Options;

namespace Menlo.AI.Services;

/// <summary>
/// Asks llama-server for its models, with a short patience.
/// </summary>
public sealed class ModelProbe(IHttpClientFactory httpClients, IOptions<AiSettings> settings) : IModelProbe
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
            using HttpResponseMessage response = await client.GetAsync(
                new Uri($"{endpoint.AbsoluteUri.TrimEnd('/')}/models"),
                patience.Token);

            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
