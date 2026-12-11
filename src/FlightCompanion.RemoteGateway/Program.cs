using System.Security.Cryptography;
using System.Text;
using FlightCompanion.Core;
using FlightCompanion.RemoteGateway;

var token = Environment.GetEnvironmentVariable("MSFS_COMPANION_TOKEN");
if (string.IsNullOrWhiteSpace(token))
{
    Console.Error.WriteLine("Set the MSFS_COMPANION_TOKEN environment variable before starting the gateway.");
    return 1;
}

// Loopback by default. On the Model PC set MSFS_COMPANION_BIND to the overlay (Tailscale) address only.
var bind = Environment.GetEnvironmentVariable("MSFS_COMPANION_BIND") ?? "http://127.0.0.1:5051";

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(bind);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 2_000_000);
var app = builder.Build();

var pipeline = new Pipeline(
    new FakeStt(),
    new FakeLlm(TimeSpan.FromSeconds(4), TimeSpan.FromMilliseconds(300)),
    new FakeTts());
var limiter = new RateLimiter(20, TimeSpan.FromSeconds(10));
var tokenBytes = Encoding.UTF8.GetBytes(token);

bool Authorized(HttpContext c)
{
    const string prefix = "Bearer ";
    var header = c.Request.Headers.Authorization.ToString();
    return header.StartsWith(prefix, StringComparison.Ordinal)
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(header[prefix.Length..]), tokenBytes);
}

app.MapGet("/v1/health", IResult (HttpContext c) =>
    Authorized(c) ? Results.Ok(new { ok = true, backends = "fake" }) : Results.Unauthorized());

app.MapPost("/v1/infer", async Task<IResult> (HttpContext c, InferenceRequest req) =>
{
    if (!Authorized(c)) return Results.Unauthorized();
    if (!limiter.TryAcquire()) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
    try
    {
        return Results.Ok(await pipeline.RunAsync(req, c.RequestAborted));
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

Console.WriteLine($"Gateway (fake backends) listening on {bind}");
app.Run();
return 0;
