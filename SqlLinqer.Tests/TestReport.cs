using System.Diagnostics;

namespace SqlLinqer.Tests;

// Shared by every suite: selects checks by name, and lists each suite's time and every
// failure at the end of a run so a failure never has to be found in the full log.
internal static class TestReport
{
    private static readonly object gate = new();
    private static readonly List<(string Suite, string Name, string Detail)> failures = new();
    private static readonly List<(string Suite, bool Passed, TimeSpan Elapsed)> suites = new();
    private static int skipped;

    /// <summary>Case-insensitive text a check name must contain to run, or null to run every check.</summary>
    internal static string Filter { get; set; }
    internal static string CurrentSuite { get; private set; }

    /// <summary>
    /// True when a filter is set. Each database suite then skips its own checks, which depend
    /// on one another, and runs only the shared checks, which set up their own tables.
    /// </summary>
    internal static bool Focused => Filter != null;

    /// <summary>Returns whether a check runs; a check excluded by the filter is counted as skipped.</summary>
    internal static bool Selected(string name)
    {
        if (Filter == null || name.Contains(Filter, StringComparison.OrdinalIgnoreCase)) return true;
        Interlocked.Increment(ref skipped);
        return false;
    }

    internal static void Failed(string name, Exception error) => Failed(name, FirstLine(error.Message));

    internal static void Failed(string name, string detail)
    {
        lock (gate) failures.Add((CurrentSuite, name, detail));
    }

    internal static int RunSuite(string suite, Func<int> run)
    {
        CurrentSuite = suite;
        var clock = Stopwatch.StartNew();
        int result = run();
        lock (gate) suites.Add((suite, result == 0, clock.Elapsed));
        CurrentSuite = null;
        return result;
    }

    internal static void PrintSummary()
    {
        Console.WriteLine("=== summary ===");
        foreach (var (suite, passed, elapsed) in suites)
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {suite,-12} {elapsed.TotalSeconds,7:0.0}s");
        if (Filter != null)
            Console.WriteLine($"--filter \"{Filter}\" skipped {skipped} checks.");
        if (failures.Count > 0)
        {
            Console.WriteLine($"{failures.Count} failed checks:");
            foreach (var (suite, name, detail) in failures)
                Console.WriteLine($"  [{suite}] {name}" + (string.IsNullOrEmpty(detail) ? "" : $"\n      {detail}"));
        }
    }

    private static string FirstLine(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        int end = text.IndexOf('\n');
        string line = (end < 0 ? text : text[..end]).TrimEnd('\r');
        return line.Length > 400 ? line[..400] + "…" : line;
    }
}
