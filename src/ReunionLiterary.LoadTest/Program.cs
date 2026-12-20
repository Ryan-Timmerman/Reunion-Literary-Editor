using System.Diagnostics;
using System.Globalization;
using ReunionLiterary.Core.Text;
using ReunionLiterary.LoadTest;

const string Help = """
    reunion-loadtest: fills a universe with "Let the Assistant Do That" through the server's MCP endpoint, and load tests it.

      --url <address>       the server, such as https://reunion.example (or its /mcp address)
      --token <rla_...>     an agent token; repeat for several. Or set REUNION_MCP_TOKEN (comma-separated).
      --universe <name|id>  needed only if the token can use more than one
      --concurrency <n>     calls in flight for the upload (default 8)
      --readers <n>         simulated users browsing and editing meanwhile (default 4, 0 for none)
      --load-only <minutes> upload nothing: run the readers over what an earlier run created
      --seed <n>            a different story (default 731)
      --state <folder>      where progress and reports are kept (default: the current folder)
      --links               upload nothing: link what an earlier run created (with --dry-run, only count the links)
      --dry-run             count what would be generated, and stop

    The universe should be made from TRWEdit3 Classic, with agent access approved and the token able to edit.
    Running again carries on where the last run stopped; a new universe starts from the beginning.
    """;

var options = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
for (var i = 0; i < args.Length; i++)
{
    var value = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : "";
    var name = value.Length == 0 ? args[i] : args[i - 1];
    if (!options.TryGetValue(name, out var values))
    {
        options[name] = values = [];
    }

    values.Add(value);
}

string[] known = ["--url", "--token", "--universe", "--concurrency", "--readers", "--load-only", "--seed", "--state", "--links", "--dry-run", "--help"];
if (args.Length == 0 || options.ContainsKey("--help") || options.Keys.Any(k => !known.Contains(k, StringComparer.OrdinalIgnoreCase)))
{
    Console.WriteLine(Help);
    return args.Length == 0 || options.ContainsKey("--help") ? 0 : 2;
}

string? Option(string name) => options.TryGetValue(name, out var v) ? v[^1] : null;
int Number(string name, int fallback) => Option(name) is { } v ? int.Parse(v, CultureInfo.InvariantCulture) : fallback;

try
{
    var spec = new StorySpec { Seed = Number("--seed", 731) };
    var story = Story.Build(spec);
    var all = story.Descendants().ToList();
    Console.WriteLine($"Generated {all.Count} items and {all.Sum(i => (long)WordCounter.Count(i.Text))} words.");
    if (options.ContainsKey("--dry-run") && !options.ContainsKey("--links"))
    {
        foreach (var type in all.GroupBy(i => i.Type))
        {
            Console.WriteLine($"  {type.Key}: {type.Count()} items, {type.Sum(i => (long)WordCounter.Count(i.Text))} words");
        }

        foreach (var book in all.Where(i => i.Type == "Book"))
        {
            var words = book.Descendants().Where(i => i.Type == "Scene").Sum(i => WordCounter.Count(i.Text));
            Console.WriteLine($"  {book.Name}: {words} words of story ({book.Description[..4]})");
        }

        return 0;
    }

    var tokens = options.TryGetValue("--token", out var given)
        ? given
        : [.. (Environment.GetEnvironmentVariable("REUNION_MCP_TOKEN") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    if (Option("--url") is not { } url || tokens.Count == 0)
    {
        Console.Error.WriteLine("Give --url and a token (--token or REUNION_MCP_TOKEN). --help lists the options.");
        return 2;
    }

    var endpoint = new Uri(url.TrimEnd('/').EndsWith("/mcp", StringComparison.OrdinalIgnoreCase) ? url : url.TrimEnd('/') + "/mcp");
    var concurrency = Math.Max(1, Number("--concurrency", 8));
    var loadOnly = Number("--load-only", 0);
    var readers = Math.Max(0, Number("--readers", 4));
    var folder = Option("--state") ?? ".";
    Directory.CreateDirectory(folder);

    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        stop.Cancel();
    };

    var stats = new CallStats();
    await using var agents = await AgentPool.ConnectAsync(
        concurrency + readers, i => AgentPool.ConnectHttpAsync(endpoint, tokens[i % tokens.Count]), stats);
    var universe = await Uploader.FindUniverseAsync(agents, Option("--universe"), stop.Token);
    var universeId = universe.GetProperty("id").GetGuid();
    using var journal = new Journal(Path.Combine(folder, $"loadtest-{universeId}-{spec.Seed}.journal"));
    Console.WriteLine($"Universe \"{universe.GetProperty("name").GetString()}\", {journal.Count} steps already done. Ctrl+C stops; run again to resume.");

    var watch = Stopwatch.StartNew();
    var uploader = new Uploader(agents, journal, Console.WriteLine);
    using var readersStop = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
    if (loadOnly > 0)
    {
        readersStop.CancelAfter(TimeSpan.FromMinutes(loadOnly));
        readers = Math.Max(1, readers);
    }

    if (options.ContainsKey("--links"))
    {
        var linker = new Linker(agents, journal, Console.WriteLine);
        using var linking = new Timer(
            _ => Console.WriteLine($"{watch.Elapsed:hh\\:mm\\:ss}  {linker.Added} added, {linker.Failures} failed, {stats.Throttled} rate limited"),
            null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
        await linker.LinkAsync(universeId, story, options.ContainsKey("--dry-run"), stop.Token);
        Console.WriteLine($"{linker.Added} links added, {linker.Failures} failed.");
        Console.WriteLine(stats.Report(watch.Elapsed));
        return linker.Failures == 0 ? 0 : 1;
    }

    var reading = Readers.RunAsync(agents, journal, universeId, readers, readersStop.Token);
    using var progress = new Timer(
        _ => Console.WriteLine($"{watch.Elapsed:hh\\:mm\\:ss}  {stats.Calls} calls, {journal.Count} steps, {stats.Failures} failed, {stats.Throttled} rate limited"),
        null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
    try
    {
        if (loadOnly == 0)
        {
            await uploader.UploadAsync(universe, story, stop.Token);
            await readersStop.CancelAsync();
        }

        await reading;
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
        Console.WriteLine("Stopped.");
    }
    finally
    {
        await readersStop.CancelAsync();
        await reading;
    }

    var report = stats.Report(watch.Elapsed);
    Console.WriteLine(report);
    var reportPath = Path.Combine(folder, $"loadtest-report-{DateTime.UtcNow:yyyyMMdd-HHmmss}.txt");
    File.WriteAllText(reportPath, $"concurrency {concurrency}, readers {readers}, {uploader.Failures} items failed\n{report}");
    Console.WriteLine($"Report: {Path.GetFullPath(reportPath)}");
    return uploader.Failures == 0 && !stop.IsCancellationRequested ? 0 : 1;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
