using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebhookInbox.Authentication;
using WebhookInbox.Inbox;

namespace WebhookInbox.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = InboxSchemes.Operator)]
[Route("api/inbox")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InboxController(IReceiptStore store, TimeProvider clock) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<InboxReceiptResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<InboxReceiptResponse>>> List([FromQuery] bool? reviewed, [FromQuery] int take = 50, CancellationToken ct = default)
    {
        if (take is < 1 or > 100) return BadRequest(new { message = "Take must be between 1 and 100." });
        var receipts = await store.ListAsync(reviewed, take, ct);
        return Ok(receipts.Select(receipt => new InboxReceiptResponse(
            receipt.DeliveryId, receipt.EventType, receipt.ReceivedAt, receipt.ReviewedAt)).ToArray());
    }

    [HttpPost("{id}/review")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Review(string id, CancellationToken ct)
    {
        var found = await store.ReviewAsync(id, clock.GetUtcNow(), ct);
        return found ? NoContent() : NotFound();
    }
}

public sealed record InboxReceiptResponse(string DeliveryId, string EventType, DateTimeOffset ReceivedAt, DateTimeOffset? ReviewedAt);

[ApiController]
[Route("api/status")]
public sealed class StatusController : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => Ok(new { ready = true });
}
