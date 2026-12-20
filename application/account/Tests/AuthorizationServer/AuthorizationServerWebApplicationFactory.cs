using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Account.Features.AuthorizationServer.ClientIdMetadataDocuments;
using Microsoft.Extensions.DependencyInjection;

namespace Account.Tests.AuthorizationServer;

// The account host with the internet replaced: client metadata documents come from PublishedClientMetadataDocuments
// instead of being fetched, keyed by their URL. A URL that is not in it answers 404.
public sealed class AuthorizationServerWebApplicationFactory : AccountWebApplicationFactory
{
    protected override void ConfigureAdditionalTestServices(IServiceCollection services)
    {
        services.AddSingleton<PublishedClientMetadataDocuments>();
        services.AddKeyedSingleton<HttpMessageHandler>(
            ClientIdMetadataDocumentClient.HttpMessageHandlerKey, (provider, _) => new DocumentHandler(provider.GetRequiredService<PublishedClientMetadataDocuments>())
        );
    }

    private sealed class DocumentHandler(PublishedClientMetadataDocuments documents) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = documents.TryGetValue(request.RequestUri!.AbsoluteUri, out var document)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(document, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound);
            return Task.FromResult(response);
        }
    }
}

public sealed class PublishedClientMetadataDocuments : ConcurrentDictionary<string, string>;
