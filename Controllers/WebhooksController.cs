using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebhookInbox.Authentication;
using WebhookInbox.Inbox;

namespace WebhookInbox.Controllers;

[ApiController]
[Route("api/webhooks")]
[Authorize(AuthenticationSchemes = InboxSchemes.Webhook)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class WebhooksController(IReceiptStore store, TimeProvider clock) : ControllerBase
{
    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<DeliveryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DeliveryResponse>> Receive(CancellationToken ct)
    {
        var delivery = HttpContext.Features.Get<VerifiedDelivery>()!;
        string eventType;
        try
        {
            using var json = JsonDocument.Parse(delivery.Payload);
            if (json.RootElement.ValueKind != JsonValueKind.Object ||
                !json.RootElement.TryGetProperty("event", out var property) ||
                property.ValueKind != JsonValueKind.String ||
                property.GetString() is not { Length: > 0 and <= 100 } value ||
                string.IsNullOrWhiteSpace(value))
                return BadRequest(new { message = "Provide an event name of up to 100 characters." });
            eventType = value;
        }
        catch (JsonException)
        {
            return BadRequest(new { message = "Send a valid JSON body." });
        }

        var hash = Convert.ToHexString(SHA256.HashData(delivery.Payload));
        var saved = await store.RecordAsync(new Receipt(delivery.Id, eventType, hash, clock.GetUtcNow(), null), ct);
        if (saved is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "Delivery could not be confirmed. Retry with the same delivery ID." });
        if (!string.Equals(saved.Receipt.PayloadHash, hash, StringComparison.Ordinal))
            return Conflict(new { message = "This delivery ID was already used for a different payload." });

        return Ok(new DeliveryResponse(saved.Receipt.DeliveryId, saved.Receipt.EventType, saved.Receipt.ReceivedAt, saved.Duplicate));
    }
}

public sealed record DeliveryResponse(string DeliveryId, string EventType, DateTimeOffset ReceivedAt, bool Duplicate);
