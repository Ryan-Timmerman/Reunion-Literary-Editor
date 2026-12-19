using ReunionLiterary.Core.Text;
using ReunionLiterary.LoadTest;

namespace ReunionLiterary.Server.Tests;

/// <summary>What the load test tool generates: the sizes it promises.</summary>
public sealed class LoadTestStoryTests
{
    private static int Words(Item item) => WordCounter.Count(item.Text);

    [Fact]
    public void The_full_story_has_the_promised_books_cast_events_and_words()
    {
        var all = Story.Build(new StorySpec()).Descendants().ToList();

        var books = all.Where(i => i.Type == "Book").ToList();
        Assert.Equal(5, books.Count);
        Assert.All(books, b => Assert.InRange(b.Descendants().Where(i => i.Type == "Scene").Sum(Words), 100_000, 120_000));
        Assert.Equal(["Y731", "Y791", "Y791", "Y791", "Y851"], books.Select(b => b.Description[..4]));
        Assert.InRange(all.Sum(Words), 745_000, 755_000);

        var people = all.Where(i => i.Type == "Person").ToList();
        Assert.Equal(4, people.Count(p => p.Description.StartsWith("Main", StringComparison.Ordinal)));
        Assert.Equal(52, people.Count(p => p.Description.StartsWith("Supporting", StringComparison.Ordinal)));
        Assert.Equal(83, people.Count(p => p.Description.StartsWith("Background", StringComparison.Ordinal)));
        Assert.Equal(people.Count, people.Select(p => p.Name).Distinct().Count());

        var events = all.Where(i => i.Type == "Event").ToList();
        Assert.Equal(50, events.Count(e => e.Description.StartsWith("Main event", StringComparison.Ordinal)));
        Assert.Equal(300, events.Count(e => e.Description.StartsWith("Historical", StringComparison.Ordinal)));

        Assert.All(all.Where(i => i.Text is not null), i => Assert.DoesNotContain('{', i.Text!));
        Assert.All(all, i => Assert.DoesNotContain('{', i.Name + i.Description));
        Assert.Equal(all.Count, all.Select(i => i.Key).Distinct().Count());
    }

    [Fact]
    public void The_same_seed_gives_the_same_story()
    {
        static string All() => string.Concat(Story.Build(new StorySpec()).Descendants().Select(i => i.Name + i.Text));
        Assert.Equal(All(), All());
    }
}
