param([string]$BaseUrl = 'http://localhost:5082')
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($env:WebhookSecret)) { throw 'Set WebhookSecret to match the running app.' }
$id = [guid]::NewGuid().ToString('N')
$payload = '{"event":"invoice.paid"}'
$key = [Text.Encoding]::UTF8.GetBytes($env:WebhookSecret)
$message = [Text.Encoding]::UTF8.GetBytes("$id.$payload")
$signature = [Convert]::ToHexString([Security.Cryptography.HMACSHA256]::HashData($key, $message))
$headers = @{ 'X-Delivery-Id' = $id; 'X-Signature' = $signature }
foreach ($attempt in 1..2) {
    Invoke-RestMethod "$BaseUrl/api/webhooks" -Method Post -Headers $headers -ContentType 'application/json' -Body $payload
}
