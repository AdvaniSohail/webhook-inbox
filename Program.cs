using WebhookInbox.Authentication;
using WebhookInbox.Inbox;
using WebhookInbox.Jobs;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = WebhookSignatureHandler.MaxPayloadBytes);
var missing = new List<string>();
var signingSecret = ReadSecret("WebhookSecret", 16);
var operatorKey = ReadSecret("InboxAccessKey", 32, 512);
var inMemory = builder.Environment.IsDevelopment() &&
    bool.TryParse(builder.Configuration["Demo:UseInMemory"], out var enabled) && enabled;
var connection = builder.Configuration.GetConnectionString("WebhookInbox");
if (!inMemory && string.IsNullOrWhiteSpace(connection))
    missing.Add("ConnectionStrings__WebhookInbox");

if (missing.Count > 0)
{
    var setup = builder.Build();
    var message = "Setup required. Set " + string.Join(", ", missing) + " and restart Webhook Inbox.";
    setup.Logger.LogWarning("{SetupMessage}", message);
    setup.UseDefaultFiles();
    setup.UseStaticFiles();
    setup.Map("/api", api => api.Run(async context =>
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers.CacheControl = "no-store";
        await context.Response.WriteAsJsonAsync(new { message });
    }));
    setup.Run();
    return;
}

builder.Services.AddControllers();
builder.Services.AddSingleton(new InboxSecrets(
    signingSecret!, operatorKey!));
builder.Services.AddAuthentication()
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, WebhookSignatureHandler>(InboxSchemes.Webhook, _ => { })
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, InboxKeyHandler>(InboxSchemes.Operator, _ => { });
builder.Services.AddAuthorization();
builder.Services.AddSingleton(TimeProvider.System);

if (inMemory)
    builder.Services.AddSingleton<IReceiptStore, MemoryReceiptStore>();
else
{
    builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connection!));
    builder.Services.AddSingleton<IReceiptStore, PostgresReceiptStore>();
}

var jobs = JobSettings.FromConfiguration(builder.Configuration);
builder.Services.AddSingleton(jobs);
builder.Services.AddHostedService<InboxJobs>();

var app = builder.Build();
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    context.Response.StatusCode = 500;
    await context.Response.WriteAsJsonAsync(new { message = "The inbox could not process the request." });
}));
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();

string? ReadSecret(string name, int minimum, int maximum = int.MaxValue)
{
    var value = builder.Configuration[name];
    if (!string.IsNullOrWhiteSpace(value) && value.Length >= minimum && value.Length <= maximum)
        return value;

    missing.Add(name + (maximum == int.MaxValue ? $" (at least {minimum} characters)" : $" ({minimum}–{maximum} characters)"));
    return null;
}
