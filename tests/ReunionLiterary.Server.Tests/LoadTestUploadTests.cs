using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Data.Services;
using ReunionLiterary.LoadTest;

namespace ReunionLiterary.Server.Tests;

public sealed partial class McpEndpointTests
{
    [Fact]
    public async Task The_load_test_tool_uploads_a_small_story_and_a_second_run_adds_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await AsPersonAsync(async sp =>
        {
            await sp.GetRequiredService<ServerSettingsService>().SetNumberAsync(ServerSettingKeys.AgentCallsPerMinute, 100_000);
            return true;
        });
        var token = await NewTokenAsync();
        var story = Story.Build(new StorySpec
        {
            ChaptersPerBook = 1, ScenesPerChapter = 2, BookMinWords = 300, BookMaxWords = 400, TotalWords = 5_000,
            SupportingCharacters = 3, BackgroundCharacters = 2, MainEventsPerBook = 1, HistoricalEvents = 3,
        });
        var journalPath = Path.GetTempFileName();
        try
        {
            var stats = new CallStats();
            var log = new List<string>();
            await using var agents = await AgentPool.ConnectAsync(4, _ => ConnectAsync(token), stats, TimeSpan.FromMilliseconds(100));
            var universe = await Uploader.FindUniverseAsync(agents, "Saga", ct);

            using (var journal = new Journal(journalPath))
            {
                var uploader = new Uploader(agents, journal, log.Add);
                await uploader.UploadAsync(universe, story, ct);
                Assert.True(uploader.Failures == 0, string.Join('\n', log));

                using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
                stop.CancelAfter(TimeSpan.FromSeconds(3));
                await Readers.RunAsync(agents, journal, _universeId, 3, stop.Token);
            }

            Assert.True(stats.Failures == 0, stats.Report(TimeSpan.FromSeconds(1)));
            var scene = story.Descendants().First(i => i.Type == "Scene");
            using var again = new Journal(journalPath);
            var text = await agents.CallAsync("read_document", Uploader.Args(("itemId", again.Entries.Single(e => e.Key == scene.Key + "#text").Value)), ct);
            Assert.Equal(ReunionLiterary.Core.Text.WordCounter.Count(scene.Text), text.GetProperty("words").GetInt32());

            var before = stats.Calls;
            await new Uploader(agents, again, log.Add).UploadAsync(universe, story, ct);
            Assert.Equal(before + 1, stats.Calls); // only the structure check
        }
        finally
        {
            File.Delete(journalPath);
        }
    }
}
