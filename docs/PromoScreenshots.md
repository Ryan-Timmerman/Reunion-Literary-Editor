# Promotional screenshots

Modeled on the sections and voice of reunionliteraryeditor.app: plain, a bit self-deprecating, "everything is permanent",
no AI. Each entry: what to show, then a draft caption. Use a made-up sample universe, never real manuscripts. Hide the instance
label and any real names. Windows at 1280x800, phone at 375x812. Check each shot against what is actually built first.

## Hero
1. **The wide layout:** tree on the left, a scene open on the right, colored tags visible.
   *Bringing order to chaos, one document at a time.*
2. **Desktop, tablet and phone side by side:** the same universe on each.
   *Your tangents now fit in your pocket.*

## The Main Page
3. **A series with books, chapters and scenes,** mid-drag so a scene is being moved to another book.
   *Does that scene make more sense in the sci-fi series? Drag it there.*
4. **Colored tags and symbols** across the tree, with the tag editor open.
   *The colors mean whatever you want them to mean.*
5. **The phone's one-pane view** with the bottom tab bar. *Moves by button when your thumb can't drag.*

## Planning Documents
6. **A scene with several planning documents attached,** plus the documents panel on a chapter and the series.
   *Put your notes right next to your content.*
7. **Cross-references and backlinks panel.** *Everything you wrote about that one character, in one place.*

## The Text Editor
8. **The editor mid-sentence,** with live word count, pages and reading time and the draft/save state.
   *It's not Microsoft Word. It has what you need to write a story.*
9. **Quick Open (Ctrl+K)** over the editor. *Jump to any document by typing half its name.*

## Total Document History
10. **Two versions of a scene in the diff view,** with a tagged version in the list.
    *Every version of every document, forever. Including the ones you'd like to forget.*
11. **The "as of" banner** with the universe shown at an earlier date.
    *Look at your whole universe as it was last March.*

## Deleted (and Old) Content
12. **Historical library** listing a deleted chapter and its versions.
    *Delete a chapter. Get it back. Nothing stays deleted, so don't write anything you wouldn't want found.*
13. **Removed types list** and the delete log. *Even removing a whole kind of thing loses nothing.*

## People, Places, Things, Events and Ideas
14. **A person's page** showing relationship lists ("7 People, 3 Factions") with dates.
    *Use the tools, or don't. It's up to you.*
15. **The Event Timeline view,** ordered by date. *Chronological order, if you feel like it.*
16. **A family-history universe** built in the structure editor.
    *Not just for novels.*

## Scratchpads
17. **A scratchpad topic list with free-form documents.** *For when structure feels revolting.*

## Make it your own
18. **The structure editor** ("What goes where" tab). *Rename it, rearrange it, make your own kinds of things.*
19. **Template picker** with Classic and History and Politics. *Start from a shape, or from nothing.*
20. **A dark theme and a custom theme** of the same screen.

## Transcript Export
21. **The Export menu** on a book, with the `.docx` open in Word beside it (title page, "Chapter 1", Courier, double-spaced).
    *Ready for the Journal of Universal Rejection, or any other reputable publisher.*

## Other Tools
22. **Search results** with excerpts. *Admittedly less polished. It still finds things.*
23. **The statistics page:** cards, story tree, where the words are.
    *Watch the numbers go up. Or down, if you're a really good editor.*
24. **The Over time chart** of daily word counts. *Proof you wrote something.*

## Sharing and hosting (the newer parts)
25. **The share dialog** with groups and access levels.
26. **The first-run setup page** and the admin page.
27. **The `.trw3` import report** (counts and keys only). *Bring your old universe with its whole history.*
28. **A terminal finishing the install script,** once it has run on a real container.
    *Runs in a homelab container. No data leaves your network.*

## Sample universe
Pick one setting and use it everywhere: a fantasy series, with a family-history side universe for shots 14 and 16. Seed a few
revisions of one scene (for 10), a deleted chapter (12), 3 to 5 events with dates (15), and two people linked "Spouse" with
a period (14).

## Theme of the sample universe (decided)
**The whole seed universe must be about things going horribly wrong because the people in the story rely on AI for everything.**
This replaces the "fantasy series" setting above (the series name "The Lantern Wars" and similar are placeholders). Every book,
scene, planning document, person, place, faction and event should serve that theme, so the screenshots carry the joke: the site
mocks AI-written stories, so the demo is a cautionary tale. All text is original, never copied from anything. The family-history side universe can
stay as it is or be dropped.

## Seed script outline (not written yet)
A throwaway console project **outside the repo** (as the History and Politics template seeder was), referencing the Data, Core and
Html projects. Never commit it or its output. Service names below are from CLAUDE.md and the phase notes; check their current
signatures before writing it.

**Rules to follow**
- Write only through the services (`UniverseService`, `NodeService`, `DocumentService`, link/reference service), never raw SQL: they
  keep word counts, search and history right (R-13, A.8). `IHtmlCleaner` must be registered, as in the hosts.
- Spread history over weeks with a `FakeTimeProvider`: advance it before each write so revisions have real gaps (shots 10, 11, 24).
  Times through `UtcTime.Now(TimeProvider)`, IDs through `Ids.New`.
- Target a throwaway SQLite file (set `REUNION_DB`, or open it from the dashboard), never your real universe.
- Fictional text only: write short original passages, a few paragraphs per scene.

**Steps**
1. Create a universe from **TRWEdit3 Classic**: series "The Lantern Wars" with 2 books, 3 chapters each, 2 to 3 scenes per chapter.
2. Give 6 scenes 300 to 800 words of text; leave the rest empty so statistics show a plan/story split. Attach planning documents at
   scene, chapter, book and series level (shot 6).
3. **History for shot 10:** one scene revised 4 times over 6 weeks (add, cut, rewrite); tag one version.
4. **Deletion for shot 12:** write a chapter with 2 scenes, then delete it two days later.
5. **People, places, factions** (about 10 nodes), some linked to scenes; tag colors on a dozen nodes (shot 4).
6. **Timeline for shot 15:** add the Event Timeline view as in the Phase 8 acceptance test (or use the History and Politics
   template); 5 events with ISO dates; link 2 people to an event.
7. **Family side universe for shots 14 and 16:** two people linked "Spouse" with a period (1955 to 1980) and 2 children.
8. A scratchpad topic with two free-form documents (shot 17).
9. Print the universe ID and the shot-to-node map so each screenshot can be found again.

**Check:** open the file in the app and confirm the statistics page, history, search and the Over time chart all show data before
shooting. Back the file up so a shoot can be repeated.
