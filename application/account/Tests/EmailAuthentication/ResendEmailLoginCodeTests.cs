using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Account.Database;
using Account.Features.EmailAuthentication.Commands;
using Account.Features.EmailAuthentication.Domain;
using Account.Features.Users.Domain;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using NSubstitute;
using SharedKernel.Authentication;
using SharedKernel.Cqrs;
using SharedKernel.Domain;
using SharedKernel.Integrations.Email;
using SharedKernel.Tests;
using SharedKernel.Tests.Persistence;
using Xunit;

namespace Account.Tests.EmailAuthentication;

public sealed class ResendEmailLoginCodeTests(AccountWebApplicationFactory factory) : EndpointBaseTest<AccountDbContext>(factory), IClassFixture<AccountWebApplicationFactory>
{
    [Fact]
    public async Task ResendEmailLoginCode_WhenValid_ShouldSendNewVerificationCode()
    {
        // Arrange
        var email = DatabaseSeeder.Tenant1Owner.Email;
        var emailLoginId = await StartEmailLogin(email);
        EmailClient.ClearReceivedCalls();
        TelemetryEventsCollectorSpy.Reset();

        // Act
        var response = await AnonymousHttpClient.PostAsJsonAsync(
            $"/api/account/authentication/email/login/{emailLoginId}/resend-code", new { }
        );

        // Assert
        response.EnsureSuccessStatusCode();
        var responseBody = await response.DeserializeResponse<ResendEmailLoginCodeResponse>();
        responseBody.Should().NotBeNull();
        responseBody.ValidForSeconds.Should().Be(300);

        TelemetryEventsCollectorSpy.CollectedEvents.Count.Should().Be(1);
        TelemetryEventsCollectorSpy.CollectedEvents[0].GetType().Name.Should().Be("EmailLoginCodeResend");
        TelemetryEventsCollectorSpy.AreAllEventsDispatched.Should().BeTrue();

        await EmailClient.Received(1).SendAsync(
            Arg.Is<EmailMessage>(m =>
                m.Recipient == email.ToLowerInvariant() &&
                m.Subject == "Your verification code (resend)" &&
                m.HtmlBody.Contains("your new verification code") &&
                m.PlainTextBody.Contains("Here's your new verification code") &&
                m.PlainTextBody.Contains("We're sending this code again as you requested.") &&
                m.PlainTextBody.TrimEnd().Contains("@localhost #")
            ),
            Arg.Any<CancellationToken>()
        );
    }

    [Fact]
    public async Task ResendEmailLoginCode_WhenUserHasDanishLocale_ShouldSendDanishResendEmail()
    {
        // Arrange
        var email = Faker.Internet.UniqueEmail().ToLowerInvariant();
        Connection.Insert("users", [
                ("tenant_id", DatabaseSeeder.Tenant1.Id.ToString()),
                ("id", UserId.NewId().ToString()),
                ("created_at", TimeProvider.GetUtcNow().AddDays(-30)),
                ("modified_at", null),
                ("deleted_at", null),
                ("email", email),
                ("first_name", Faker.Person.FirstName),
                ("last_name", Faker.Person.LastName),
                ("title", null),
                ("role", nameof(UserRole.Member)),
                ("email_confirmed", true),
                ("avatar", JsonSerializer.Serialize(new Avatar())),
                ("locale", "da-DK"),
                ("external_identities", "[]"),
                ("rollout_bucket", 50)
            ]
        );
        var emailLoginId = await StartEmailLogin(email);
        EmailClient.ClearReceivedCalls();
        TelemetryEventsCollectorSpy.Reset();

        // Act
        var response = await AnonymousHttpClient.PostAsJsonAsync(
            $"/api/account/authentication/email/login/{emailLoginId}/resend-code", new { }
        );

        // Assert
        response.EnsureSuccessStatusCode();

        await EmailClient.Received(1).SendAsync(
            Arg.Is<EmailMessage>(m =>
                m.Recipient == email &&
                m.Subject == "Din bekræftelseskode (gensendt)" &&
                m.HtmlBody.Contains("Her er din nye bekræftelseskode") &&
                m.PlainTextBody.Contains("Her er din nye bekræftelseskode") &&
                m.PlainTextBody.TrimEnd().Contains("@localhost #")
            ),
            Arg.Any<CancellationToken>()
        );
    }

    [Fact]
    public async Task ResendEmailLoginCode_WhenAlreadyResentOnce_ShouldReturnForbidden()
    {
        // Arrange
        var email = DatabaseSeeder.Tenant1Owner.Email;
        var emailLoginId = await StartEmailLogin(email);
        await AnonymousHttpClient.PostAsJsonAsync(
            $"/api/account/authentication/email/login/{emailLoginId}/resend-code", new { }
        );
        TelemetryEventsCollectorSpy.Reset();

        // Act
        var response = await AnonymousHttpClient.PostAsJsonAsync(
            $"/api/account/authentication/email/login/{emailLoginId}/resend-code", new { }
        );

        // Assert
        await response.ShouldHaveErrorStatusCode(HttpStatusCode.Forbidden, "Too many attempts, please request a new code.");

        TelemetryEventsCollectorSpy.CollectedEvents.Count.Should().Be(1);
        TelemetryEventsCollectorSpy.CollectedEvents[0].GetType().Name.Should().Be("EmailLoginCodeResendBlocked");
    }

    [Fact]
    public async Task ResendEmailLoginCode_WhenIdNotFound_ShouldReturnNotFound()
    {
        // Arrange
        var unknownId = EmailLoginId.NewId();

        // Act
        var response = await AnonymousHttpClient.PostAsJsonAsync(
            $"/api/account/authentication/email/login/{unknownId}/resend-code", new { }
        );

        // Assert
        await response.ShouldHaveErrorStatusCode(HttpStatusCode.NotFound, $"Email login with id '{unknownId}' not found.");
        await EmailClient.DidNotReceive().SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResendEmailLoginCode_WhenAlreadyCompleted_ShouldReturnBadRequest()
    {
        // Arrange
        var email = DatabaseSeeder.Tenant1Owner.Email;
        var oneTimePasswordHash = new PasswordHasher<object>().HashPassword(this, OneTimePasswordHelper.GenerateOneTimePassword(6));
        var emailLoginId = EmailLoginId.NewId();
        Connection.Insert("email_logins", [
                ("id", emailLoginId.ToString()),
                ("created_at", TimeProvider.GetUtcNow()),
                ("modified_at", null),
                ("email", email.ToLowerInvariant()),
                ("type", nameof(EmailLoginType.Login)),
                ("one_time_password_hash", oneTimePasswordHash),
                ("retry_count", 0),
                ("resend_count", 0),
                ("completed", true)
            ]
        );

        // Act
        var response = await AnonymousHttpClient.PostAsJsonAsync(
            $"/api/account/authentication/email/login/{emailLoginId}/resend-code", new { }
        );

        // Assert
        await response.ShouldHaveErrorStatusCode(
            HttpStatusCode.BadRequest, $"The email login with id '{emailLoginId}' has already been completed."
        );
        await EmailClient.DidNotReceive().SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("login", EmailLoginType.Login)]
    [InlineData("signup", EmailLoginType.Signup)]
    public async Task ResendEmailLoginCode_WhenEmailProviderRefusesTheRecipientDomain_ShouldReturnServiceUnavailableAndKeepTheResendAllowance(string flow, EmailLoginType type)
    {
        // Arrange
        var oneTimePasswordHash = new PasswordHasher<object>().HashPassword(this, OneTimePasswordHelper.GenerateOneTimePassword(6));
        var emailLoginId = EmailLoginId.NewId();
        Connection.Insert("email_logins", [
                ("id", emailLoginId.ToString()),
                ("created_at", TimeProvider.GetUtcNow()),
                ("modified_at", null),
                ("email", Faker.Internet.UniqueEmail().ToLowerInvariant()),
                ("type", type.ToString()),
                ("one_time_password_hash", oneTimePasswordHash),
                ("retry_count", 0),
                ("resend_count", 0),
                ("completed", false)
            ]
        );
        EmailClient.SendAsync(null!, CancellationToken.None).ReturnsForAnyArgs(Result.ServiceUnavailable(
                "Email to 'example.com' cannot be delivered right now.", TimeSpan.FromMinutes(15),
                new Dictionary<string, object?> { ["reason"] = "email-recipient-domain-unavailable", ["recipientDomain"] = "example.com" }
            )
        );
        var resendPath = $"/api/account/authentication/email/{flow}/{emailLoginId}/resend-code";

        // Act
        var response = await AnonymousHttpClient.PostAsJsonAsync(resendPath, new { });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        response.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromMinutes(15));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("reason").GetString().Should().Be("email-recipient-domain-unavailable");
        problem.GetProperty("recipientDomain").GetString().Should().Be("example.com");

        Connection.ExecuteScalar<string>("SELECT one_time_password_hash FROM email_logins WHERE id = @id", [new { id = emailLoginId.ToString() }]).Should().Be(oneTimePasswordHash);
        Connection.ExecuteScalar<long>("SELECT resend_count FROM email_logins WHERE id = @id", [new { id = emailLoginId.ToString() }]).Should().Be(0);
        TelemetryEventsCollectorSpy.CollectedEvents.Should().BeEmpty();

        // Once the provider recovers, the refused attempt has not used up the resend allowance.
        EmailClient.SendAsync(null!, CancellationToken.None).ReturnsForAnyArgs(Result.Success());
        var retryResponse = await AnonymousHttpClient.PostAsJsonAsync(resendPath, new { });
        retryResponse.EnsureSuccessStatusCode();
    }

    private async Task<EmailLoginId> StartEmailLogin(string email)
    {
        var response = await AnonymousHttpClient.PostAsJsonAsync(
            "/api/account/authentication/email/login/start", new StartEmailLoginCommand(email)
        );
        response.EnsureSuccessStatusCode();
        var responseBody = await response.DeserializeResponse<StartEmailLoginResponse>();
        return responseBody!.EmailLoginId;
    }
}
