using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using OpenIddict.Abstractions;

namespace Account.Features.AuthorizationServer.Shared;

/// <summary>
///     Carries an authorization request through the sign-in and consent pages as one short, encrypted value, instead
///     of the raw request: the request holds URLs that the sign-in page refuses in a return path, and a request sent
///     as a form post has no URL to return to at all. The value is signed and expires, so nobody can alter the
///     request on the way or replay an old one.
///     A decline is a value of its own kind, so it can only come from the decline command, never from a link.
/// </summary>
public sealed class AuthorizationRequestProtector(IDataProtectionProvider dataProtectionProvider)
{
    public const string ResumeParameter = "resume";

    public const string DeclinedParameter = "declined";

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly ITimeLimitedDataProtector _declinedProtector = dataProtectionProvider.CreateProtector("AuthorizationServer.DeclinedRequest").ToTimeLimitedDataProtector();

    private readonly ITimeLimitedDataProtector _requestProtector = dataProtectionProvider.CreateProtector("AuthorizationServer.Request").ToTimeLimitedDataProtector();

    public string Protect(OpenIddictRequest request)
    {
        return _requestProtector.Protect(Serialize(request), Lifetime);
    }

    public string ProtectDeclined(OpenIddictRequest request)
    {
        return _declinedProtector.Protect(Serialize(request), Lifetime);
    }

    public OpenIddictRequest? Unprotect(string protectedRequest)
    {
        return Unprotect(_requestProtector, protectedRequest);
    }

    public OpenIddictRequest? UnprotectDeclined(string protectedRequest)
    {
        return Unprotect(_declinedProtector, protectedRequest);
    }

    private static string Serialize(OpenIddictRequest request)
    {
        var parameters = request.GetParameters()
            .Where(parameter => parameter.Key is not (ResumeParameter or DeclinedParameter))
            .ToDictionary(parameter => parameter.Key, parameter => (string?)parameter.Value);
        return JsonSerializer.Serialize(parameters);
    }

    private static OpenIddictRequest? Unprotect(ITimeLimitedDataProtector protector, string protectedRequest)
    {
        try
        {
            var parameters = JsonSerializer.Deserialize<Dictionary<string, string?>>(protector.Unprotect(protectedRequest))!;
            return new OpenIddictRequest(parameters.Select(parameter => KeyValuePair.Create(parameter.Key, parameter.Value)));
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            // The value comes from a URL: expired, altered, or not one of ours.
            return null;
        }
    }
}
