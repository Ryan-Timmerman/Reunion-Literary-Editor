using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace ReunionLiterary.LoadTest;

/// <summary>The time and outcome of every tool call, and the table made from them.</summary>
public sealed class CallStats
{
    private readonly ConcurrentQueue<(string Tool, double Milliseconds, bool Ok)> _calls = new();
    private int _throttled;

    public void Record(string tool, TimeSpan taken, bool ok) => _calls.Enqueue((tool, taken.TotalMilliseconds, ok));

    public void RecordThrottled() => Interlocked.Increment(ref _throttled);

    public int Calls => _calls.Count;

    public int Failures => _calls.Count(c => !c.Ok);

    public int Throttled => _throttled;

    public string Report(TimeSpan elapsed)
    {
        var text = new StringBuilder();
        var invariant = CultureInfo.InvariantCulture;
        text.AppendLine(invariant, $"{Calls} calls in {elapsed.TotalSeconds:F0} s ({Calls / Math.Max(1, elapsed.TotalSeconds):F1}/s), {Failures} failed, {Throttled} rate limited.");
        text.AppendLine(invariant, $"{"tool",-16}{"calls",8}{"failed",8}{"p50 ms",9}{"p95 ms",9}{"p99 ms",9}{"max ms",9}");
        foreach (var tool in _calls.GroupBy(c => c.Tool).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var times = tool.Select(c => c.Milliseconds).Order().ToArray();
            double At(double share) => times[(int)Math.Ceiling(share * times.Length) - 1];
            text.AppendLine(invariant, $"{tool.Key,-16}{times.Length,8}{tool.Count(c => !c.Ok),8}{At(0.5),9:F0}{At(0.95),9:F0}{At(0.99),9:F0}{times[^1],9:F0}");
        }

        return text.ToString();
    }
}
