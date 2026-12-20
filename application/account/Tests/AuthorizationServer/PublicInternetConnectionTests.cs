using System.Net;
using Account.Database;
using Account.Features.AuthorizationServer.ClientIdMetadataDocuments;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Account.Tests.AuthorizationServer;

public sealed class PublicInternetConnectionTests(AccountWebApplicationFactory factory) : EndpointBaseTest<AccountDbContext>(factory), IClassFixture<AccountWebApplicationFactory>
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.5")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.254")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    [InlineData("::1")]
    [InlineData("::")]
    [InlineData("fe80::1")]
    [InlineData("fd00::1")]
    [InlineData("::ffff:10.0.0.5")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("64:ff9b::a00:5")]
    [InlineData("64:ff9b:1::a00:5")]
    [InlineData("2002:a00:5::1")]
    [InlineData("2001:0:a00:5::1")]
    [InlineData("::10.0.0.5")]
    public void IsPublicAddress_WhenAddressIsInternal_ShouldReturnFalse(string address)
    {
        // Act
        var isPublic = PublicInternetConnection.IsPublicAddress(IPAddress.Parse(address));

        // Assert
        isPublic.Should().BeFalse();
    }

    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("172.32.0.1")]
    [InlineData("100.128.0.1")]
    [InlineData("192.0.1.1")]
    [InlineData("198.20.0.1")]
    [InlineData("2606:4700:4700::1111")]
    public void IsPublicAddress_WhenAddressIsOnTheInternet_ShouldReturnTrue(string address)
    {
        // Act
        var isPublic = PublicInternetConnection.IsPublicAddress(IPAddress.Parse(address));

        // Assert
        isPublic.Should().BeTrue();
    }

    [Theory]
    [InlineData("https://127.0.0.1/client.json")]
    [InlineData("https://localhost/client.json")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    public async Task Authorize_WhenMetadataDocumentUrlPointsAtAnInternalAddress_ShouldRefuseTheClientWithoutFetching(string clientId)
    {
        // Arrange
        var client = CreateHttpClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
        client.DefaultRequestHeaders.Authorization = AuthenticatedOwnerHttpClient.DefaultRequestHeaders.Authorization;
        var authorizeUrl = $"/oauth/authorize?response_type=code&client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString("https://client.example.com/callback")}" +
                           "&scope=mcp&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256";

        // Act
        var response = await client.GetAsync(authorizeUrl);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await response.Content.ReadAsStringAsync()).Should().Contain("invalid_client");
    }
}
