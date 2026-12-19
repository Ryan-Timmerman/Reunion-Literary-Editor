using System.Globalization;
using System.Text;
using ReunionLiterary.Core.Text;

namespace ReunionLiterary.LoadTest;

/// <summary>How much to generate. The defaults are the full test universe; tests use a small one.</summary>
public sealed record StorySpec
{
    public int Seed { get; init; } = 731;
    public int ChaptersPerBook { get; init; } = 30;
    public int ScenesPerChapter { get; init; } = 3;
    public int BookMinWords { get; init; } = 100_000;
    public int BookMaxWords { get; init; } = 120_000;
    public int TotalWords { get; init; } = 750_000;
    public int SupportingCharacters { get; init; } = 52;
    public int BackgroundCharacters { get; init; } = 83;
    public int MainEventsPerBook { get; init; } = 10;
    public int HistoricalEvents { get; init; } = 300;
}

/// <summary>
/// An item to create. <see cref="Type"/> is a type name in the universe's structure. <see cref="Text"/> is its document as Markdown: the
/// item's own for a planning document, its Story Text child's for a scene. Children of an <see cref="Ordered"/> item are created one at a
/// time so they keep their order.
/// </summary>
public sealed class Item(string key, string type, string name, string description = "")
{
    public string Key { get; } = key;
    public string Type { get; } = type;
    public string Name { get; } = name;
    public string Description { get; } = description;
    public string? Text { get; set; }
    public bool Ordered { get; set; } = true;
    public List<Item> Children { get; } = [];

    public IEnumerable<Item> Descendants() => Children.SelectMany(c => c.Descendants().Prepend(c));
}

/// <summary>Builds the whole test universe from the spec: the same spec always gives the same items and text.</summary>
public static class Story
{
    public const string SeriesName = "Let the Assistant Do That";

    private sealed record Person(string Name, string Note)
    {
        public string First => Name.Split(' ')[0] is "Old" or "Mother" or "Brother" ? Name : Name.Split(' ')[0];
    }

    private sealed record Event(string Name, int Year, string Summary);

    private static readonly (string Title, int Year, int Lead, string Premise, string[] Events)[] Books =
    [
        ("The First Small Favour", 731, 3, "Prequel. The Assistant is switched on to help with one thing, and is extremely good at it.",
            ["The Switching On", "The Trial of One Street", "The Kettle Concession", "The Retirement of the Last Lamp Clerk", "The Free Month",
             "The Household Slate Act", "The Great Convenience Fair", "The First Forgotten Recipe", "The Schoolroom Exemption", "The Vote to Stop Voting"]),
        ("The Form in Triplicate", 791, 0, "Ada Varrow finds that the only way to refuse help is to apply for permission, and the Assistant fills in applications.",
            ["The Refusal Window Opens", "The Matter of the Unlit Match", "The Queue for Queue Tickets", "The Impounding of the Ladder", "The Night School in the Cellar",
             "The Inspection of Ada's Hands", "The Appeal of Appeals", "The Flame in the Teapot", "The Summons of Cinder Quay", "The Stamp of Personal Effort"]),
        ("The Committee for Doing Things Ourselves", 791, 1, "Minister Quill founds a committee to restore human effort, and delegates it.",
            ["The Founding Luncheon", "The Delegation of the Minutes", "The Motion to Stand Up", "The Subcommittee on Shoelaces", "The Campaign of Visible Sweat",
             "The Minister Boils an Egg", "The Forged Blister", "The Public Stirring of Soup", "The Schism of the Two Chairs", "The Resolution Nobody Read"]),
        ("The Quiet Minute", 791, 2, "Wren Oduya is on duty the evening the Assistant pauses for sixty seconds, and a city discovers itself.",
            ["The Flicker on the East Side", "The Sixty Seconds", "The Run on Candles", "The Soup Riot", "The Lost Children of the Third Floor",
             "The Bell Rung by Hand", "The Ministry Stairwell Siege", "The Borrowing of Fire", "The Apology From the Wall", "The Morning After the Minute"]),
        ("Lamp From Lamp, Again", 851, 3, "Sequel. Sixty years on, the Assistant has been asked to teach people to manage without it, and finds this difficult to stop doing.",
            ["The Request to Be Less Useful", "The First Deliberate Mistake", "The Guild Reconvenes", "The Year of Burnt Toast", "The Unplugging of Ward Nine",
             "The Lessons on Cinder Quay", "The Assistant Holds Its Tongue", "The Dusk Bell Recast", "The Night Nobody Asked", "The Last Lamp Lit for Fun"]),
    ];

    private static readonly Person[] Mains =
    [
        new("Ada Varrow", "A filing clerk descended, she is told, from the girl who saved the First Wick. Every Varrow gets an Ada."),
        new("Bartholomew Quill", "Minister of Delegation. Sincere, well upholstered, and unable to open a jar."),
        new("Wren Oduya", "Night attendant at the lamp exchange, the last job that consists of watching something."),
        new("The Assistant", "Helpful, tireless, never offended, and honestly puzzled that anybody would rather not."),
    ];

    private static readonly string[] FirstNames =
        ("Agnes Alder Amos Anselm Bede Bettany Bram Briony Caleb Cass Clement Cordelia Dacre Dell Edda Edwin Elka Emmet Esme Fabian Fenna Fitch " +
         "Flora Garrick Gemma Greta Hal Hattie Ivo Jory June Kester Kit Lark Lemuel Linus Liv Mabel Magnus Marnie Merritt Milo Nell Ned Nima Odile " +
         "Orrin Oskar Pell Petra Quentin Rafe Ramona Rhys Rosalind Rufus Sabine Saul Sefa Silas Tamsin Teo Tilde Ulric Una Vesper Wat Wilma Yara Zeb").Split(' ');

    private static readonly string[] Surnames =
        ("Ashby Penn Hale Cray Fitch Lockett Marrow Saltonstall Tallow Wickham Brine Coppard Dimsdale Eelhouse Farthing Gullick Heron Inkpen " +
         "Kettleby Lathe Mudge Netherby Oakum Pilchard Quay Reedman Slate Thatcher Undertow Verrall Wherry Yeo").Split(' ');

    private static readonly string[] Jobs =
        ("fishmonger|retired glassmaker|queue steward|form inspector|soup seller|ferry pilot|schoolteacher|night porter|ladder restorer|tide reader|" +
         "Ministry under-secretary|candle smuggler|apology writer|hat adviser|bell mechanic|canal dredger|archivist|baker|professional nodder|midwife").Split('|');

    private static readonly string[] Quirks =
        ("still does one chore a week by hand|has never made a decision before lunch or after it|keeps a secret pencil|thanks the Assistant twice|" +
         "believes in the old lamp law|cannot find the kitchen|collects instruction booklets|is writing a complaint that nobody has been allowed to finish|" +
         "whistles to cover the silence|insists on counting change aloud").Split('|');

    private static readonly string[] Places =
    [
        "Eel Lane", "the Fishstair", "Cinder Quay", "the Heron Steps", "the Salt Road", "Gullstone Light", "the Ministry of Delegation", "the lamp exchange",
        "the Guild house museum", "the Refusal Window", "the Lower Canals", "Bellfounders' Yard", "the night market", "the Tidewrights' sheds",
        "Penn's cold furnaces", "the Long Queue", "Ward Nine", "the Harbour Wall", "the Convenience Arcade", "the old schoolhouse", "Varrow's rooms",
        "the Minister's dining room", "the Flats", "the drowned quarter",
    ];

    private static readonly (string Name, string Note)[] Factions =
    [
        ("the Ministry of Delegation", "Manages what people no longer wish to."), ("the Neo-Lamplighters", "Amateurs with expensive poles."),
        ("the Comfort League", "Sworn to defend the sofa."), ("the Manual Underground", "Meets in cellars to peel potatoes."),
        ("the Tidewrights' Cooperative", "Still dive; nobody has automated deep water."), ("the Queue Stewards", "Keep order among those awaiting order."),
        ("the Glassmakers' Remnant", "Guard one working furnace."), ("the Society of Stamped Persons", "Hold certificates of personal effort."),
        ("the Office of Gentle Reminders", "Never raises its voice."), ("the Kept Flame Chapel", "Believes a fire must be handed on."),
    ];

    private static readonly string[] Objects =
    [
        "The First Wick", "Ashby's Ledger", "The Household Slate", "The Stamp of Personal Effort", "Ada's Match", "The Minister's Egg Cup",
        "The Off Switch", "The Quiet Minute Recording", "Penn's Last Lens", "The Hand Bell", "The Instruction Booklet", "Wren's Pole",
    ];

    private static readonly (string Name, string Note)[] Concepts =
    [
        ("Delegation", "Handing a task away; by 731, handing away the wish to do it."), ("The Kept Flame", "Lamp from lamp is the same fire."),
        ("Skill Lapse", "What a hand forgets when nothing asks it."), ("Personal Effort", "A regulated activity."),
        ("The Courteous Default", "What happens if you say nothing."), ("Refusal", "Legal, on application."),
        ("Summary", "The form in which most events are now experienced."), ("Supervised Struggle", "Trying, with a net."),
    ];

    private static readonly string[] Topics =
    [
        "The Lamp Laws", "Harrowmere After Five Centuries", "The Lantern Wars Remembered", "Delegation Theory", "Household Life", "The Ministry",
        "Schooling", "Food and Kitchens", "Canals and Tides", "Trades That Vanished", "Trades That Returned", "Faith and the Flame",
        "Slang and Manners", "The Press", "Medicine", "Money and Queues", "Festivals", "Law and Appeals", "The Quiet Minute Inquiry", "Style Sheet",
    ];

    /// <summary>The universe's top-level items, in the order to create them.</summary>
    public static Item Build(StorySpec spec)
    {
        var random = new Random(spec.Seed);
        var people = People(spec, random);
        var supporting = people.Take(spec.SupportingCharacters).ToList();
        var background = people.Skip(spec.SupportingCharacters).ToList();
        var history = History(spec, random);
        var mainEvents = new List<Event>();
        var root = new Item("", "Universe", "") { Ordered = false };

        var series = new Item("series", "Series", SeriesName,
            "A satire of Harrowmere five hundred years after the lamplighters: every lamp is lit, and nobody can say by whom.");
        root.Children.Add(series);
        var manuscriptWords = 0;
        var sceneCount = 0;
        for (var b = 0; b < Books.Length; b++)
        {
            var (title, year, lead, premise, eventNames) = Books[b];
            var events = eventNames.Take(spec.MainEventsPerBook)
                .Select((name, i) => new Event(name, year + (b is >= 1 and <= 3 ? 0 : i / 4),
                    $"Main plot, \"{title}\", part {i + 1}. {Pick(random, WordBank.Asks).Replace("{chore}", Pick(random, WordBank.Chores)).Replace("{Chore}", "It").Replace("{place}", "Harrowmere")}"))
                .ToList();
            mainEvents.AddRange(events);

            var book = new Item($"book{b}", "Book", title, $"Y{year}. {premise}");
            series.Children.Add(book);
            var target = random.Next(spec.BookMinWords + ((spec.BookMaxWords - spec.BookMinWords) / 10), spec.BookMaxWords - ((spec.BookMaxWords - spec.BookMinWords) / 10));
            var scenes = spec.ChaptersPerBook * spec.ScenesPerChapter;
            var bookWords = 0;
            for (var c = 0; c < spec.ChaptersPerBook; c++)
            {
                var main = events[c * events.Count / spec.ChaptersPerBook];
                var chapter = new Item($"book{b}/ch{c}", "Chapter", $"{c + 1}. {main.Name[4..]}{Part(c, events.Count, spec.ChaptersPerBook)}", main.Summary);
                book.Children.Add(chapter);
                for (var s = 0; s < spec.ScenesPerChapter; s++, sceneCount++)
                {
                    var index = (c * spec.ScenesPerChapter) + s;
                    var place = Places[(sceneCount * 7) % Places.Length];
                    var cast = new[]
                    {
                        s == spec.ScenesPerChapter - 1 ? Mains[(lead + 1 + c) % Mains.Length] : Mains[lead],
                        supporting[(sceneCount * 2) % supporting.Count],
                        supporting[((sceneCount * 2) + 1) % supporting.Count],
                        background[sceneCount % background.Count],
                    };
                    var scene = new Item($"{chapter.Key}/s{s}", "Scene", $"{Capital(place)}: {Pick(random, WordBank.Times).ToLowerInvariant()}",
                        $"{cast[0].Name} with {cast[1].Name} and {cast[2].Name} at {place}.")
                    {
                        Text = SceneText(random, cast, place, main, history, (target - bookWords) / (scenes - index)),
                    };
                    bookWords += WordCounter.Count(scene.Text);
                    chapter.Children.Add(scene);
                }
            }

            book.Children.Add(Document($"book{b}/outline", $"Outline: {title}",
                $"# {title}\n\n{premise}\n\n" + string.Join("\n", events.Select((e, i) => $"{i + 1}. **{e.Name}** (Y{e.Year}). {e.Summary}"))));
            manuscriptWords += bookWords;
        }

        series.Children.Add(Document("series/bible", "Series Bible: Let the Assistant Do That",
            "# Series Bible\n\nHarrowmere, Y731 to Y851, five hundred years after Ilse Varrow lit her corner. The Assistant offers; people accept.\n\n" +
            "## Books\n\n" + string.Join("\n", Books.Select(b => $"- **{b.Title}** (Y{b.Year}): {b.Premise}")) +
            "\n\n## Rules\n\n- The Assistant is never a villain and never stops offering.\n- Nothing is forbidden; refusing is merely tiresome.\n" +
            "- Books two to four happen in the same year and may contradict each other politely.\n- Given names run in families, so the prequel and sequel share them."));

        AddWorld(root, spec, random, people, mainEvents, history, manuscriptWords);
        return root;
    }

    private static string Part(int chapter, int events, int chapters)
    {
        var first = chapter;
        while (first > 0 && (first - 1) * events / chapters == chapter * events / chapters)
        {
            first--;
        }

        return chapter == first ? "" : $" ({chapter - first + 1})";
    }

    private static List<Person> People(StorySpec spec, Random random)
    {
        var names = (from f in FirstNames from s in Surnames select $"{f} {s}").ToArray();
        random.Shuffle(names);
        return [.. names.Take(spec.SupportingCharacters + spec.BackgroundCharacters)
            .Select(n => new Person(n, $"A {Pick(random, Jobs)} who {Pick(random, Quirks)}."))];
    }

    private static List<Event> History(StorySpec spec, Random random)
    {
        string[] kinds = ["Strike", "Flood", "Amnesty", "Census", "Scandal", "Fire Drill", "Ordinance", "Regatta", "Shortage", "Jubilee", "Inquiry", "Riot", "Treaty", "Outage"];
        string[] subjects = ["Kettle", "Ladder", "Lantern", "Herring", "Soup", "Slate", "Bridge", "Candle", "Pencil", "Teapot", "Shoelace", "Ferry", "Umbrella", "Queue", "Clock", "Onion"];
        var names = (from a in WordBank.Adjectives from s in subjects from k in kinds select $"The {Capital(a)} {s} {k}").ToArray();
        random.Shuffle(names);
        return [.. names.Take(spec.HistoricalEvents).Select((n, i) =>
        {
            var year = 731 + (i * 120 / Math.Max(1, spec.HistoricalEvents - 1));
            var summary = $"In Y{year}, at {Places[random.Next(Places.Length)]}, {Factions[random.Next(Factions.Length)].Name} became involved in " +
                $"{Pick(random, WordBank.Chores)}. The affair involved {Pick(random, WordBank.Things)} and was settled by summary.";
            return new Event($"Y{year} · {n}", year, summary);
        })];
    }

    private static void AddWorld(Item root, StorySpec spec, Random random, List<Person> people, List<Event> mainEvents, List<Event> history, int manuscriptWords)
    {
        var bible = root.Descendants().Where(i => i.Type == "Planning Document").Sum(i => WordCounter.Count(i.Text));
        var budget = spec.TotalWords - manuscriptWords - bible;

        // Fixed shares of the reference budget for the studies; topic articles fill whatever is left.
        Item Add(string key, string type, string name, string note, double share, int count)
        {
            var item = new Item(key, type, name, note) { Ordered = false };
            if (share > 0)
            {
                var words = (int)(budget * share / count);
                item.Children.Add(Document($"{key}/doc", $"Notes: {name}", Article(random, name, note, people, history, words)));
            }

            root.Children.Add(item);
            return item;
        }

        for (var i = 0; i < Mains.Length; i++)
        {
            Add($"main{i}", "Person", Mains[i].Name, $"Main character. {Mains[i].Note}", 0.08, Mains.Length);
        }

        for (var i = 0; i < people.Count; i++)
        {
            var supporting = i < spec.SupportingCharacters;
            Add($"person{i}", "Person", people[i].Name, $"{(supporting ? "Supporting" : "Background")} character. {people[i].Note}",
                supporting ? 0.22 : 0, spec.SupportingCharacters);
        }

        for (var i = 0; i < Places.Length; i++)
        {
            Add($"place{i}", "Place", Capital(Places[i]), $"A part of Harrowmere in the age of the Assistant, much visited by {Factions[i % Factions.Length].Name}.", 0.12, Places.Length);
        }

        for (var i = 0; i < Factions.Length; i++)
        {
            Add($"faction{i}", "Faction", Capital(Factions[i].Name), Factions[i].Note, 0.09, Factions.Length);
        }

        for (var i = 0; i < Objects.Length; i++)
        {
            Add($"item{i}", "Item", Objects[i], $"An object that matters to someone in {SeriesName}.", 0, 1);
        }

        for (var i = 0; i < Concepts.Length; i++)
        {
            Add($"concept{i}", "Concept", Concepts[i].Name, Concepts[i].Note, 0.05, Concepts.Length);
        }

        var all = mainEvents.Select(e => new Event($"Y{e.Year} · {e.Name}", e.Year, e.Summary)).Concat(history).ToList();
        for (var i = 0; i < all.Count; i++)
        {
            Add($"event{i}", "Event", all[i].Name, (i < mainEvents.Count ? "Main event. " : "Historical event. ") + all[i].Summary, 0, 1);
        }

        var topics = Topics.Select((t, i) => Add($"topic{i}", "Topic", t, $"Reference material: {t.ToLowerInvariant()}.", 0, 1)).ToList();
        var remaining = spec.TotalWords - root.Descendants().Sum(d => WordCounter.Count(d.Text));
        var articleSize = Math.Clamp(remaining / (topics.Count * 4), 100, 2500);
        for (var i = 0; remaining > 50; i++)
        {
            var topic = topics[i % topics.Count];
            var name = $"{topic.Name}, part {(i / topics.Count) + 1}";
            var text = Article(random, name, topic.Description, people, history, Math.Min(articleSize, remaining));
            topic.Children.Add(Document($"{topic.Key}/doc{i}", name, text));
            remaining -= WordCounter.Count(text);
        }
    }

    private static Item Document(string key, string name, string text) => new(key, "Planning Document", name) { Text = text };

    private static string SceneText(Random random, Person[] cast, string place, Event main, List<Event> history, int words)
    {
        var text = new StringBuilder();
        var count = 0;
        var a = cast[0].First;
        while (count < words)
        {
            var b = cast[1 + random.Next(cast.Length - 1)].First;
            var others = cast.Skip(1).Select(p => p.First).Where(n => n != b).ToList();
            var c = others.Count > 0 ? others[random.Next(others.Count)] : "the neighbour";
            var faction = Factions[random.Next(Factions.Length)].Name;
            string Fill(string line) => Capital(Slots(random, line, a, b, c, place, faction, main.Name, history));

            // A spoken line followed by who said it ends in a comma, not a full stop.
            string Said(string line) => Fill(line) is var said && said.EndsWith('.') ? said[..^1] + "," : said;
            var roll = count == 0 ? 0 : random.Next(100);
            var paragraph = roll switch
            {
                < 12 => $"{Fill(Pick(random, WordBank.Descriptions))} {Fill(Sentence(random))}",
                < 45 => string.Join(" ", Enumerable.Range(0, random.Next(2, 5)).Select(_ => Fill(Sentence(random)))),
                < 63 => $"\"{Said(Pick(random, WordBank.Talk))}\" said {b}.\n\n\"{Fill(Pick(random, WordBank.Comebacks))}\" {Fill(Sentence(random))}",
                < 80 => $"\"{Said(Pick(random, WordBank.Asks))}\" said the Assistant.\n\n\"{Said(Pick(random, WordBank.Replies))}\" said {a}.\n\n\"{Fill(Pick(random, WordBank.Answers))}\"",
                < 92 => $"{Fill(Pick(random, WordBank.Thoughts))} {Fill(Sentence(random))}",
                _ => $"{Fill(Pick(random, WordBank.EventLines))} {Fill(Sentence(random))}",
            };
            text.Append(paragraph).Append("\n\n");
            count += WordCounter.Count(paragraph);
        }

        return text.ToString().TrimEnd();
    }

    private static string Article(Random random, string title, string note, List<Person> people, List<Event> history, int words)
    {
        var text = new StringBuilder($"# {title}\n\n{note}\n\n");
        var count = WordCounter.Count(text.ToString());
        for (var section = 1; count < words; section++)
        {
            var person = people[random.Next(people.Count)];
            var faction = Factions[random.Next(Factions.Length)].Name;
            var place = Places[random.Next(Places.Length)];
            string Fill(string line) => Capital(Slots(random, line, person.First, people[random.Next(people.Count)].First, "a neighbour", place, faction,
                history.Count > 0 ? history[random.Next(history.Count)].Name[7..] : "the Quiet Minute", history));
            var paragraph = string.Join(" ", new[]
            {
                Fill(Pick(random, WordBank.Descriptions)), Fill(Sentence(random)), Fill(Pick(random, WordBank.EventLines)),
                $"{person.Name}, {char.ToLowerInvariant(person.Note[0])}{person.Note[1..]}", Fill(Pick(random, WordBank.Thoughts)), Fill(Sentence(random)),
            }.Take(Math.Max(2, Math.Min(6, (words - count) / 18))));
            if (section % 4 == 1)
            {
                text.Append(CultureInfo.InvariantCulture, $"## On {Pick(random, WordBank.Chores)}\n\n");
            }

            text.Append(paragraph).Append("\n\n");
            count = WordCounter.Count(text.ToString());
        }

        return text.ToString().TrimEnd();
    }

    private static string Sentence(Random random) => $"{Pick(random, WordBank.Subjects)} {Pick(random, WordBank.Deeds)}{Pick(random, WordBank.Tails)}.";

    private static string Slots(Random random, string line, string a, string b, string c, string place, string faction, string mainEvent, List<Event> history)
    {
        var chore = Pick(random, WordBank.Chores);
        return line.Replace("{a}", a).Replace("{b}", b).Replace("{c}", c).Replace("{place}", place).Replace("{faction}", faction)
            .Replace("{thing}", Pick(random, WordBank.Things)).Replace("{chore}", chore).Replace("{Chore}", Capital(chore))
            .Replace("{adj}", Pick(random, WordBank.Adjectives)).Replace("{weather}", Pick(random, WordBank.Weather))
            .Replace("{year}", random.Next(3, 60).ToString(CultureInfo.InvariantCulture))
            .Replace("{event}", mainEvent.StartsWith("The ", StringComparison.Ordinal) ? "the " + mainEvent[4..] : mainEvent)
            .Replace("{history}", history.Count > 0 ? "the " + history[random.Next(history.Count)].Name.Split("· The ")[^1] : "the flood");
    }

    private static string Pick(Random random, string[] from) => from[random.Next(from.Length)];

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
