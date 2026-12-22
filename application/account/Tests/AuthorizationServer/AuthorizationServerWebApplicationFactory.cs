using System.Collections;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Account.Features.AuthorizationServer.ClientIdMetadataDocuments;
using Account.Features.AuthorizationServer.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Account.Tests.AuthorizationServer;

// The account host with the internet replaced: client metadata documents come from PublishedClientMetadataDocuments
// instead of being fetched, keyed by their URL. A URL that is not in it answers 404. The provider catalog is replaced
// too: an assistant and a developer tool whose document URLs the tests add as they publish clients.
public sealed class AuthorizationServerWebApplicationFactory : AccountWebApplicationFactory
{
    public static readonly DocumentUrls AssistantDocumentUrls = new();

    public static readonly DocumentUrls DeveloperToolDocumentUrls = new();

    public static readonly AiClientProvider Assistant = new("example-assistant", "Example Assistant", AiClientProviderGroup.Assistant, AssistantDocumentUrls);

    public static readonly AiClientProvider DeveloperTool = new(
        "example-developer-tool", "Example Developer Tool", AiClientProviderGroup.DeveloperTool, DeveloperToolDocumentUrls
    );

    protected override void ConfigureAdditionalTestServices(IServiceCollection services)
    {
        services.AddSingleton(new AiClientProviderCatalog([Assistant, DeveloperTool, AiClientProviderCatalog.Other], true));
        services.AddSingleton<PublishedClientMetadataDocuments>();
        services.AddKeyedSingleton<HttpMessageHandler>(
            ClientIdMetadataDocumentClient.HttpMessageHandlerKey, (provider, _) => new DocumentHandler(provider.GetRequiredService<PublishedClientMetadataDocuments>())
        );
    }

    private sealed class DocumentHandler(PublishedClientMetadataDocuments documents) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            documents.RequestedUrls.Enqueue(request.RequestUri!.AbsoluteUri);
            var response = documents.TryGetValue(request.RequestUri!.AbsoluteUri, out var document)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(document, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound);
            return Task.FromResult(response);
        }
    }
}

public sealed class PublishedClientMetadataDocuments : ConcurrentDictionary<string, string>
{
    public ConcurrentQueue<string> RequestedUrls { get; } = new();
}

public sealed class DocumentUrls : IReadOnlyCollection<string>
{
    private readonly ConcurrentDictionary<string, bool> _urls = new();

    public int Count => _urls.Count;

    public IEnumerator<string> GetEnumerator()
    {
        return _urls.Keys.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    public void Add(string url)
    {
        _urls[url] = true;
    }
}
