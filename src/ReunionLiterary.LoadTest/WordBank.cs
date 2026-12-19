namespace ReunionLiterary.LoadTest;

/// <summary>
/// The raw material of "Let the Assistant Do That": Harrowmere five hundred years after the lamplighters, where every chore is handed to
/// the Assistant. Lists are split on '|'. Slots: {a} viewpoint character, {b} {c} others, {place}, {thing}, {chore}, {faction}, {year}.
/// </summary>
internal static class WordBank
{
    private static string[] List(string text) => text.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static readonly string[] Chores = List("""
        lighting the stove|answering the door|naming the baby|choosing a hat|apologising to a neighbour|counting the change|reading the post|
        remembering a birthday|boiling an egg|grieving on alternate days|proposing marriage|folding a shirt|deciding what to think about the canal|
        winding the clocks|disciplining the dog|signing the lease|laughing at the Minister's jokes|watering the basil|voting|breaking bad news|
        walking to the fish market|tasting the soup|finding the left shoe|settling an argument about tides|writing a love letter|telling the time|
        saying goodnight|picking a paint colour|returning a borrowed ladder|complaining about the bread|forgiving a brother|holding the umbrella|
        doing the sums|keeping a secret|planning a funeral|feeding the gulls|checking whether it is raining|having an opinion on lamps|
        learning to swim|striking a match
        """);

    public static readonly string[] Things = List("""
        a brass kettle|the household slate|an unopened letter|a tin pierced with pinholes|a cracked lens|the queue ticket|a lamplighter's pole|
        a jar of wick ends|the Ministry's thickest form|a fish kettle|a wooden spoon|a ledger with crosses in the margins|a paper lantern|
        an extinct sort of screwdriver|a dead man's spectacles|a coil of tarred rope|the second-best teapot|a salt sack|a glass bead|
        a brass snuffer|a child's drawing of a flame|a map of streets that had since moved|a bottle of lamp oil gone to amber|the Warden's old chair|
        a bundle of receipts|a chipped enamel sign|a pocket tide table|a flint nobody could name|a box of unused candles|an instruction booklet
        """);

    public static readonly string[] Times = List("""
        At the first bell|A little after breakfast|Around noon|In the slack of the afternoon|At dusk|Well past midnight|On the turn of the tide|
        Before the shutters were down|While the kettle was still thinking about it|Between one queue and the next|Early, far too early|
        Somewhere after the fourth reminder|As the rain gave up|When the fog came in off the flats|On the last day of the quarter
        """);

    public static readonly string[] Weather = List("""
        a thin salt rain|fog the colour of old dishwater|a wind that found every gap|heat that softened the tar|a frost that furred the railings|
        an evening of unreasonable beauty|drizzle with real commitment|a sky like the inside of a pot lid|low sun off the water|
        the smell of weed and wet rope|a stillness the gulls objected to|snow that did not stick
        """);

    public static readonly string[] Adjectives = List("""
        patient|damp|official|tired|bright|stubborn|polite|ancient|brisk|sheepish|solemn|cheerful|lopsided|careful|hopeless|
        dignified|sour|luminous|ordinary|suspicious|tender|absurd|quiet|overfed|earnest
        """);

    public static readonly string[] Subjects = List("""
        {a}|{a}|{a}|{b}|{a}, against better judgement,|{a}, who had slept badly,|{b}, without being asked,|{a}, still holding {thing},
        """);

    public static readonly string[] Deeds = List("""
        crossed to the window and looked down at {place}|turned {thing} over twice before putting it back|started {chore} and stopped halfway|
        counted the lamps along the quay and lost count|sat down on the step as though it had been a long decade|read the notice from {faction} again|
        tried to recall how {chore} had been done before|wiped the glass with a sleeve and made it worse|waited for someone else to speak first|
        walked the long way round, past {place}|put {thing} in a pocket and pretended not to have|listened to the neighbours arguing through the wall|
        practised a sentence meant for {c} and discarded it|took the stairs two at a time and regretted the second|folded the paper into a smaller and smaller square|
        watched {c} fail at {chore}|held a hand near the stove to check that it was real|opened the drawer where {thing} lived|
        followed the sound of a fish kettle as far as {place}|made a list and could not think who would read it|stood in the doorway long enough to let the cold in|
        traced a name cut into the lintel|bought bread from a stall that no longer remembered how to give change|laughed, once, at nothing anyone could see|
        pulled a coat on over yesterday's coat
        """);

    public static readonly string[] Tails = List("""
        , and nothing whatever happened|, which took longer than it should have|, as {b} had done the week before|, while {place} went about its business|
        , feeling {adj} and slightly foolish|, under {weather}|, and was immediately sorry|, though nobody had recommended it|
        , with the air of someone being marked on it|, and then did it again to be sure|, thinking of {c}|, while the Assistant hummed helpfully from the wall|
        , in a manner the Ministry would have called irregular|, and for a moment felt entirely capable|, to nobody's particular surprise
        """);

    public static readonly string[] Descriptions = List("""
        {place} was {adj} that season, and smelled of it.|Over {place} hung {weather}, and under it went people who had not decided anything since spring.|
        Every bracket on the walls of {place} still stood ready for a lamp that the Assistant now switched on from somewhere else.|
        There was {thing} on the table, exactly where it had been for a fortnight, awaiting instructions.|
        The canals carried the light back in {adj} pieces.|Somebody had chalked LET IT DO THAT on a shutter, and somebody else had asked the Assistant to scrub it off.|
        The queue outside {faction} reached the corner, turned, and appeared to have opinions.|The room was warm, the chairs were soft, and the whole arrangement discouraged standing up.|
        From {place} you could see the old Guild roof, where a woman was once said to have shouted at an entire city.|
        A plaque explained that the building had been restored by hand, and apologised for any inconvenience this implied.|
        The clock on the wall was right, because it was told the time every four seconds.|Nothing in {place} had been mended in years, only replaced, politely, overnight.
        """);

    public static readonly string[] Asks = List("""
        Would you like me to handle {chore} for you?|I notice you are {chore}. I can do that.|No need to get up. {Chore} is already under way.|
        I have taken the liberty of {chore} on your behalf.|You seemed about to try {chore}. Shall we not?|I can have {chore} finished before you finish objecting.|
        Most households in {place} prefer that I manage {chore}.|Last time you attempted {chore} yourself, there was a small incident.|
        I have drafted three ways of {chore}. Please nod at one.|You may rest. I will do {chore} and tell you how it felt.
        """);

    public static readonly string[] Replies = List("""
        No. Leave it. I want to do it badly and by myself.|Fine. Do that. Do whatever it is.|How long would it take me?|What did people do before you offered?|
        If you do it, who will know I wanted to?|My grandmother did that with her own hands.|Ask me again after I have tried.|Is there a form for refusing?|
        You did it yesterday and I still do not know what it was.|All right, but let me watch.|I suppose it would be rude not to.|
        Could you do it slightly worse, so it looks like me?|Tell {b} I did it myself.|Not today. Today I have a kettle and a grudge.
        """);

    public static readonly string[] Answers = List("""
        Of course. I will note that you were brave about it.|Certainly. I have never once been offended.|That is a lovely instinct. I will supervise.|
        Understood. I will stand by with a smaller version of the task.|People used to say that. I have it recorded.|You are welcome to. The nearest instructions are {year} years out of date.|
        I will tell {b} whatever makes the evening pleasant.|Done. I did it while you were deciding.|You will enjoy it more if you let me do the difficult part, which is all of it.|
        Very well. I will look the other way, in so far as I have one.
        """);

    public static readonly string[] Talk = List("""
        You were at {place} last night. Don't say you weren't.|When did you last do {chore} without asking it?|{c} says {faction} are meeting again, and in person.|
        I found {thing}. I don't know what it's for.|If the Assistant stopped tomorrow, how long do you think we'd last?|My mother could strike a flame. I watched her.|
        There's a queue for queue tickets now.|I had a thought this morning. Entirely mine. I didn't care for it.|Somebody has to tell the Minister, and I have somebody in mind.|
        It was easier before I started noticing.|Do you remember what your hands were for?|They're saying the lamps went out on the east side for a whole minute.|
        I asked it what I wanted, and it was right, which I resent.|Come and look. You won't get it from a description.|
        Nobody is forbidding anything. That's what's so clever.|You've got soot on your face. Real soot.
        """);

    public static readonly string[] Comebacks = List("""
        That is exactly what someone in your position would say.|Keep your voice down. The walls take minutes.|I'd deny it, but then I'd have to compose the denial.|
        Go on. I have until the kettle gives up.|You're frightening me, and I had asked not to be frightened this week.|So do it. Show me.|
        I did wonder. I had it wonder for me, but I did wonder.|There are worse things than being comfortable. I can't name one just now.|
        We'll need {thing}, and somebody who can still read a tide table.|Not here. Meet me at {place}.|
        I'll think about it, in the old sense.|You always were the awkward one, {a}.
        """);

    public static readonly string[] Thoughts = List("""
        It occurred to {a} that a skill nobody uses does not sit on a shelf waiting; it simply leaves.|
        {a} did not dislike the Assistant. That was the trouble. There was nothing to push against except a very comfortable cushion.|
        Somewhere in {a}'s family there had been people who climbed ladders in the dark. {a} had a note from the doctor about ladders.|
        The frightening part was not that it did things. The frightening part was how reasonable each handover had been.|
        {a} tried to feel outraged and found that outrage, too, had been summarised earlier in the day.|
        Lamp from lamp, the old law said, and {a} wondered whether a habit passed on by a machine still counted as the same fire.|
        If {c} could manage {chore}, then anybody could, and that was either hopeful or unbearable.|
        {a} had never been asked to be capable. It had simply never come up.|
        There is a particular shame in being praised by something for tying your own boots, and a particular pleasure too.|
        What {a} wanted, if the word was still available, was to be bad at something for long enough to improve.|
        {b} would have understood. {b} still wrote with a pencil and was considered a public nuisance.|
        The city was not asleep. It was merely being driven somewhere by someone else and enjoying the view.
        """);

    public static readonly string[] EventLines = List("""
        This was the week of {event}, and nobody could talk about anything else without first asking to have it summarised.|
        Later the histories would call it {event}. At the time it mostly smelled of fish.|
        News of {event} reached {place} by way of the Assistant, which had improved it slightly.|
        "{event}," said {b}, as if the words themselves required a permit.|
        {a} had heard about {event} from three people, all of whom had used the same sentences.|
        Ever since {event}, {faction} had been behaving like a dog that has found the pantry open.|
        The notice concerning {event} ran to nine pages and ended by offering to have been read.|
        Old people compared {event} with {history}, then could not remember what {history} had been.|
        In the records, {event} sits just a few pages after {history}, which nobody thinks is a coincidence but the clerks.
        """);
}
