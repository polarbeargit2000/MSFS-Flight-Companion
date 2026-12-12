namespace FlightCompanion.Core.Framework;

/// <summary>Turns an advisory into the words that are spoken. The deterministic template is always available.</summary>
public interface IAdvisoryRenderer
{
    Task<string> RenderAsync(Advisory advisory, CancellationToken ct = default);
}

public sealed class TemplateRenderer : IAdvisoryRenderer
{
    public Task<string> RenderAsync(Advisory advisory, CancellationToken ct = default) => Task.FromResult(advisory.TemplateText);
}

/// <summary>
/// Uses the primary renderer (for example an AI) but only keeps its words if every required fact is still present;
/// otherwise, or on any failure, the fallback (the template) is used.
/// </summary>
public sealed class GuardedRenderer(IAdvisoryRenderer primary, IAdvisoryRenderer fallback) : IAdvisoryRenderer
{
    public async Task<string> RenderAsync(Advisory advisory, CancellationToken ct = default)
    {
        try
        {
            var text = await primary.RenderAsync(advisory, ct);
            if (!string.IsNullOrWhiteSpace(text) && AdvisoryValidator.Check(advisory, text, out _)) return text;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { }
        return await fallback.RenderAsync(advisory, ct);
    }
}
