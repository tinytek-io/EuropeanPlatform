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
///     There are three kinds of value, and one is never accepted as another:
///     - a request to resume, which anyone can obtain for any request, since it is made before the request is
///     validated. It is only good for sending the request to the authorization endpoint again, which validates it;
///     - a request to consent to, made only after the client and its redirect URI have been validated, so the
///     consent page never shows, and the user never allows, a request that would have been refused;
///     - a declined request, which only the decline command makes, never a link.
/// </summary>
public sealed class AuthorizationRequestProtector(IDataProtectionProvider dataProtectionProvider)
{
    public const string ResumeParameter = "resume";

    public const string DeclinedParameter = "declined";

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly ITimeLimitedDataProtector _consentProtector = dataProtectionProvider.CreateProtector("AuthorizationServer.ConsentRequest").ToTimeLimitedDataProtector();

    private readonly ITimeLimitedDataProtector _declinedProtector = dataProtectionProvider.CreateProtector("AuthorizationServer.DeclinedRequest").ToTimeLimitedDataProtector();

    private readonly ITimeLimitedDataProtector _requestProtector = dataProtectionProvider.CreateProtector("AuthorizationServer.Request").ToTimeLimitedDataProtector();

    public string Protect(OpenIddictRequest request)
    {
        return _requestProtector.Protect(Serialize(request), Lifetime);
    }

    public string ProtectForConsent(OpenIddictRequest request)
    {
        return _consentProtector.Protect(Serialize(request), Lifetime);
    }

    public string ProtectDeclined(OpenIddictRequest request)
    {
        return _declinedProtector.Protect(Serialize(request), Lifetime);
    }

    public OpenIddictRequest? Unprotect(string protectedRequest)
    {
        return Unprotect(_requestProtector, protectedRequest);
    }

    public OpenIddictRequest? UnprotectConsent(string protectedRequest)
    {
        return Unprotect(_consentProtector, protectedRequest);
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
