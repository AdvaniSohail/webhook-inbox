using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace WebhookInbox.Authentication;

public static class InboxSchemes
{
    public const string Webhook = "WebhookSignature";
    public const string Operator = "InboxOperator";
}

public sealed class InboxSecrets(string webhookSecret, string inboxAccessKey)
{
    public byte[] SignatureKey { get; } = Encoding.UTF8.GetBytes(webhookSecret);
    public byte[] OperatorKeyDigest { get; } = SHA256.HashData(Encoding.UTF8.GetBytes(inboxAccessKey));
}

public sealed record VerifiedDelivery(string Id, byte[] Payload);

public sealed class WebhookSignatureHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    InboxSecrets secrets) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const int MaxPayloadBytes = 65_536;
    private bool _payloadTooLarge;

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (_payloadTooLarge)
        {
            Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return Response.WriteAsJsonAsync(new { message = "Webhook payloads must be 64 KiB or smaller." });
        }

        Response.Headers.WWWAuthenticate = InboxSchemes.Webhook;
        return base.HandleChallengeAsync(properties);
    }

    private AuthenticateResult RejectLargePayload()
    {
        _payloadTooLarge = true;
        return AuthenticateResult.Fail("Payload too large.");
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("X-Delivery-Id", out var ids) || ids.Count != 1 ||
            ids[0] is not { Length: >= 1 and <= 100 } id ||
            id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            return AuthenticateResult.Fail("Invalid delivery ID.");

        if (!Request.Headers.TryGetValue("X-Signature", out var signatures) || signatures.Count != 1 ||
            signatures[0] is not { Length: 64 } signature || signature.Any(c => !Uri.IsHexDigit(c)))
            return AuthenticateResult.Fail("Invalid signature.");

        if (Request.ContentLength > MaxPayloadBytes) return RejectLargePayload();
        var buffer = new byte[MaxPayloadBytes + 1];
        var bytesRead = 0;
        try
        {
            while (bytesRead < buffer.Length)
            {
                var count = await Request.Body.ReadAsync(buffer.AsMemory(bytesRead), Context.RequestAborted);
                if (count == 0) break;
                bytesRead += count;
            }
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return RejectLargePayload();
        }
        if (bytesRead > MaxPayloadBytes) return RejectLargePayload();

        var payload = buffer.AsSpan(0, bytesRead).ToArray();
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, secrets.SignatureKey);
        hmac.AppendData(Encoding.UTF8.GetBytes(id + "."));
        hmac.AppendData(payload);
        if (!CryptographicOperations.FixedTimeEquals(hmac.GetHashAndReset(), Convert.FromHexString(signature)))
            return AuthenticateResult.Fail("Invalid signature.");

        Context.Features.Set(new VerifiedDelivery(id, payload));
        return AuthenticateResult.Success(new AuthenticationTicket(
            new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, id)], Scheme.Name)), Scheme.Name));
    }
}

public sealed class InboxKeyHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    InboxSecrets secrets) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = InboxSchemes.Operator;
        return base.HandleChallengeAsync(properties);
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("X-Inbox-Key", out var keys) || keys.Count != 1 ||
            keys[0] is not { Length: >= 32 and <= 512 } key ||
            !CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(key)), secrets.OperatorKeyDigest))
            return Task.FromResult(AuthenticateResult.Fail("Invalid inbox key."));

        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(
            new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Name, "Operator")], Scheme.Name)), Scheme.Name)));
    }
}
