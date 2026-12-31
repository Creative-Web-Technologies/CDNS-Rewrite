namespace Cdns.Application.Interfaces;

/// <summary>One paging event of an Oracle extraction step.</summary>
/// <param name="Step">Step name.</param>
/// <param name="Page">1-based page number.</param>
/// <param name="Completed">False when the page query is about to run, true once it has been read.</param>
/// <param name="Rows">Raw Oracle rows on the page (0 while not completed).</param>
/// <param name="Elapsed">Time the page took (zero while not completed).</param>
public sealed record SyncPageEvent(string Step, int Page, bool Completed, int Rows, TimeSpan Elapsed);

/// <summary>
/// Optional, ambient page-progress hook. Smoke mode sets <see cref="Current"/> for the duration
/// of a step so a stalled page is visible; with nothing set (the normal service) reporting is a no-op.
/// </summary>
public static class SyncPageProgress
{
    private static readonly AsyncLocal<Action<SyncPageEvent>?> Handler = new();

    public static Action<SyncPageEvent>? Current
    {
        get => Handler.Value;
        set => Handler.Value = value;
    }

    public static void Started(string step, int page) =>
        Handler.Value?.Invoke(new SyncPageEvent(step, page, false, 0, TimeSpan.Zero));

    public static void Completed(string step, int page, int rows, TimeSpan elapsed) =>
        Handler.Value?.Invoke(new SyncPageEvent(step, page, true, rows, elapsed));
}
