using System.Globalization;

namespace Cdns.Worker.Modes;

public enum WorkerMode
{
    /// <summary>No mode flag: run the hosted sync workers, as before.</summary>
    Service,

    /// <summary><c>--smoke</c>: read-only Oracle check, no Postgres.</summary>
    Smoke,

    /// <summary><c>--backfill</c>: run the sync steps over consecutive historical windows.</summary>
    Backfill,
}

/// <summary><c>--smoke [--hours N] [--only Step] [--step-timeout-seconds N]</c>. N is a positive number of hours (decimals allowed).</summary>
/// <param name="Hours">Look-back window in hours.</param>
/// <param name="Only">Run only this step (name from <see cref="SmokeSteps.ValidNames"/>); null runs all.</param>
/// <param name="StepTimeoutSeconds">Per-step timeout in seconds; null means none.</param>
public sealed record SmokeArgs(double Hours, string? Only = null, int? StepTimeoutSeconds = null)
{
    public const double DefaultHours = 2;
}

/// <summary>
/// <c>--backfill --from yyyy-MM-dd [--to yyyy-MM-dd] [--chunk-hours N] [--limit-cusdecs N] [--yes]</c>. Both dates
/// are Colombo calendar days and mean Colombo midnight at the START of that day; <c>--to</c> is
/// exclusive (null means "now"). <c>--limit-cusdecs</c> (null means no limit) keeps only that many
/// CusDecs per chunk, with their child rows, and saves no resume position.
/// </summary>
public sealed record BackfillArgs(DateOnly From, DateOnly? To, int ChunkHours, bool Yes, int? LimitCusDecs = null)
{
    public const int DefaultChunkHours = 24;
}

/// <summary>
/// Parses the worker's command line. Without <c>--smoke</c> or <c>--backfill</c> the mode is
/// <see cref="WorkerMode.Service"/> and the arguments go to the host untouched. In smoke and
/// backfill mode every argument must be one this parser knows, so a typo (e.g. <c>--chunk-hour</c>)
/// is an error instead of being silently ignored.
/// </summary>
public sealed record WorkerCommandLine(WorkerMode Mode, SmokeArgs? Smoke, BackfillArgs? Backfill, string? Error)
{
    public const string DateFormat = "yyyy-MM-dd";

    public const string Usage =
        "Usage:\n"
        + "  Cdns.Worker                                     run the sync workers (normal service)\n"
        + "  Cdns.Worker --smoke [--hours 2] [--only <Step>] [--step-timeout-seconds N]\n"
        + "      read-only Oracle check, no Postgres; --only runs one step (case-insensitive)\n"
        + "  Cdns.Worker --backfill --from yyyy-MM-dd [--to yyyy-MM-dd] [--chunk-hours 24]\n"
        + "                         [--limit-cusdecs N] [--yes]\n"
        + "      dates are Colombo days; --to is exclusive and defaults to now; nothing is written without --yes\n"
        + "      --limit-cusdecs loads only N CusDecs per chunk and their child rows; resume position not saved";

    public static WorkerCommandLine Parse(IReadOnlyList<string> args)
    {
        var smoke = args.Contains("--smoke");
        var backfill = args.Contains("--backfill");

        if (smoke && backfill)
        {
            return Fail("--smoke and --backfill cannot be used together.");
        }

        if (smoke)
        {
            return ParseSmoke(args);
        }

        if (backfill)
        {
            return ParseBackfill(args);
        }

        return new WorkerCommandLine(WorkerMode.Service, null, null, null);
    }

    private static WorkerCommandLine ParseSmoke(IReadOnlyList<string> args)
    {
        var hours = SmokeArgs.DefaultHours;
        string? only = null;
        int? stepTimeout = null;
        var seen = new HashSet<string>();

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (!seen.Add(arg) && arg.StartsWith("--", StringComparison.Ordinal))
            {
                return Fail($"{arg} is given more than once.");
            }

            switch (arg)
            {
                case "--smoke":
                    break;
                case "--hours":
                    if (!TryValue(args, ref i, out var text)
                        || !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out hours)
                        || !double.IsFinite(hours) || hours <= 0)
                    {
                        return Fail("--hours needs a positive number, e.g. --hours 2 or --hours 0.5.");
                    }
                    break;
                case "--only":
                    if (!TryValue(args, ref i, out var onlyText))
                    {
                        return Fail("--only needs a step name. " + SmokeSteps.ValidNamesText);
                    }
                    only = SmokeSteps.Resolve(onlyText);
                    if (only is null)
                    {
                        return Fail($"Unknown step '{onlyText}'. {SmokeSteps.ValidNamesText}");
                    }
                    break;
                case "--step-timeout-seconds":
                    if (!TryValue(args, ref i, out var timeoutText)
                        || !int.TryParse(timeoutText, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                        || seconds <= 0)
                    {
                        return Fail("--step-timeout-seconds needs a positive whole number of seconds.");
                    }
                    stepTimeout = seconds;
                    break;
                case "--limit-cusdecs":
                    return Fail("--limit-cusdecs is only for --backfill, not --smoke.");
                default:
                    return Fail($"Unknown argument for --smoke: {arg}");
            }
        }

        return new WorkerCommandLine(WorkerMode.Smoke, new SmokeArgs(hours, only, stepTimeout), null, null);
    }

    private static WorkerCommandLine ParseBackfill(IReadOnlyList<string> args)
    {
        DateOnly? from = null;
        DateOnly? to = null;
        var chunkHours = BackfillArgs.DefaultChunkHours;
        var yes = false;
        int? limitCusDecs = null;
        var seen = new HashSet<string>();

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (!seen.Add(arg) && arg.StartsWith("--", StringComparison.Ordinal))
            {
                return Fail($"{arg} is given more than once.");
            }

            switch (arg)
            {
                case "--backfill":
                    break;
                case "--yes":
                    yes = true;
                    break;
                case "--from":
                    if (!TryValue(args, ref i, out var fromText) || !TryDate(fromText, out var f))
                    {
                        return Fail($"--from needs a date in the form {DateFormat}.");
                    }
                    from = f;
                    break;
                case "--to":
                    if (!TryValue(args, ref i, out var toText) || !TryDate(toText, out var t))
                    {
                        return Fail($"--to needs a date in the form {DateFormat}.");
                    }
                    to = t;
                    break;
                case "--chunk-hours":
                    if (!TryValue(args, ref i, out var chunkText)
                        || !int.TryParse(chunkText, NumberStyles.None, CultureInfo.InvariantCulture, out chunkHours)
                        || chunkHours <= 0)
                    {
                        return Fail("--chunk-hours needs a positive whole number of hours.");
                    }
                    break;
                case "--limit-cusdecs":
                    if (!TryValue(args, ref i, out var limitText)
                        || !int.TryParse(limitText, NumberStyles.None, CultureInfo.InvariantCulture, out var limit)
                        || limit <= 0)
                    {
                        return Fail("--limit-cusdecs needs a positive whole number.");
                    }
                    limitCusDecs = limit;
                    break;
                default:
                    return Fail($"Unknown argument for --backfill: {arg}");
            }
        }

        if (from is null)
        {
            return Fail("--backfill needs --from yyyy-MM-dd.");
        }

        if (to is not null && to <= from)
        {
            return Fail("--to must be a later date than --from.");
        }

        return new WorkerCommandLine(WorkerMode.Backfill, null, new BackfillArgs(from.Value, to, chunkHours, yes, limitCusDecs), null);
    }

    private static bool TryValue(IReadOnlyList<string> args, ref int i, out string value)
    {
        if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            value = args[++i];
            return true;
        }

        value = "";
        return false;
    }

    private static bool TryDate(string text, out DateOnly date) =>
        DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static WorkerCommandLine Fail(string error) => new(WorkerMode.Service, null, null, error);
}
