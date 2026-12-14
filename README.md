# Webhook Inbox

An ASP.NET Core controller API and operator inbox for signed event notifications. Send a delivery, inspect its receipt, and mark it reviewed.

## Architecture and authentication

- **Webhook API:** `POST /api/webhooks` verifies HMAC-SHA256 over the delivery ID, a period, and the exact request body through ASP.NET Core authentication and authorization. Unknown or invalid signatures receive an unauthorized response. Valid signatures reach the controller for JSON validation.
- **Operator API:** `GET /api/inbox?reviewed=false&take=50` and `POST /api/inbox/{id}/review` use a separate key in the `X-Inbox-Key` header. The browser keeps that key in memory until the operator locks or reloads the inbox.
- **Storage:** PostgreSQL uses parameterized commands and a unique delivery ID to handle retries safely. An identical repeat is a duplicate. Reusing an ID for different content returns a conflict. Only receipt metadata and a payload digest are stored.
- **Scheduled jobs:** A review reminder checks hourly for deliveries waiting at least 30 minutes. A summary logs deliveries received and reviewed during the previous 24 hours once a day. Jobs run in the host and write to its log. They do not send email or call external services. Configure `Jobs__ReminderInterval`, `Jobs__SummaryInterval`, and `Jobs__ReviewAge` as .NET time spans. Intervals start when the process starts. Run a single job-enabled instance for the demo to avoid duplicate logs across replicas.

## API contract

| Request | Required headers | Success |
| --- | --- | --- |
| `POST /api/webhooks` | `Content-Type: application/json`, `X-Delivery-Id` (1–100 ASCII letters, digits, or hyphens), and `X-Signature` (64 hexadecimal characters) | `200` with delivery ID, event type, receipt time, and duplicate flag |
| `GET /api/inbox` | `X-Inbox-Key` | `200` with delivery IDs, event types, received times, and reviewed times. Optional `reviewed=true/false` and `take=1–100`. |
| `POST /api/inbox/{id}/review` | `X-Inbox-Key` | `204` for a known delivery, including a repeated review |

The webhook body is a JSON object containing an `event` string. Authenticated malformed bodies return `400`. Missing or invalid credentials return `401` with the authentication challenge. An unknown receipt returns `404`, a delivery ID reused with different content returns `409`, an oversized webhook returns `413`, and an unsupported media type returns `415`. Inbox responses are marked no-store.

If required credentials or database settings are missing, the app opens in setup mode and its API returns `503`. Supply the required runtime settings and restart to enable receipt processing. Invalid job intervals fall back to the documented defaults.

## Run locally

Use the .NET 10 SDK. Create a separate PostgreSQL demo database and run [database/schema.sql](database/schema.sql). Apply it again if upgrading an existing demo database. Give the runtime user select, insert, and update permissions on the receipt table.

```powershell
$env:ConnectionStrings__WebhookInbox = Read-Host 'PostgreSQL connection string' -MaskInput
$env:WebhookSecret = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$env:InboxAccessKey = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
dotnet run --no-launch-profile --urls http://localhost:5082
```

Open http://localhost:5082 and enter your operator key. Use the same webhook signing secret in a second terminal and run `./send-demo.ps1`. The second request returns `duplicate: true`. Refresh the inbox to see the single receipt.

For local review without PostgreSQL, set `ASPNETCORE_ENVIRONMENT=Development` and `Demo__UseInMemory=true` before starting. Supply both runtime secrets. This mode clears receipts on restart.

For hosting, use HTTPS, a secrets store, and a separate database identity. The app ships without actual connection strings or credentials.
