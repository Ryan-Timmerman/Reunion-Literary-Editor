# Universe designer through MCP: design plan

Status: **built** (2026-12-23), all five slices. The decisions are in `WebFeatureList.md` as W-14.12, which is current where this plan differs.

## 1. Summary

A user tells their agent what they want to write. The agent interviews them, using a guide our server gives it, and saves a
**design**: a proposed structure, stored in that user's account. The user opens a link, reviews the design in the New universe
panel, changes it if they like, and presses Create.

- **The agent proposes; only a person creates.** No tool creates a universe or changes an existing one's structure.
- **No token is needed in the main case.** The agent already acts as the user, so the design is simply theirs.
- **A share code covers handing a design to someone else**, and a file covers local apps and other servers (slice 5).

## 2. What the user sees

1. In their AI app: "Help me set up a universe for a detective series."
2. The agent asks a few questions, shows the structure as an outline, and revises it until they agree.
3. The agent saves the design and replies with a link: `https://<server>/?design=<id>`.
4. The link opens the dashboard with the New universe panel filled in: name, description, an outline of the structure, and
   "Designed with *Laptop assistant*". Advanced settings opens the existing structure editor on it.
5. They press Create. The universe is private and closed to agents, like any new one. Letting the agent fill it still needs the
   normal request and approval (W-14.3).

Without the link, saved designs are also listed under "Start from" in the New universe panel.

## 3. How the design reaches the user

| Option | For | Against | Verdict |
|---|---|---|---|
| **Saved in the user's account, opened by link** | No secret; row-level security limits it to its owner; agent can revise it | Same account only | **Main path** |
| **Share code** (`rld_…`) redeemed in the New universe panel | Works between accounts; closest to the original idea | A secret to manage | **Slice 5**; made by a person in the UI, so it never passes through the AI model |
| **File** (`.reunion-structure.json`) | Works for local apps and other servers, which can't reach `/mcp` | Manual step | **Slice 5** |
| Creation endpoint the agent calls | Fewest clicks | Structure is admin-only after creation (F-111.1), so a mistake is hard for the user to fix | Rejected |
| Save it as a template | Table exists | Templates are admin-only to write and visible to everyone | Rejected |

## 4. Guiding the agent

The guidance is a text resource in our repository, so it is reviewed and versioned like code. The agent gets it two ways:

- **Tool `start_universe_design`** returns it. This is the dependable way: any client that can use our tools can call it.
- **MCP prompt `design_universe`** returns the same text, for clients that show prompts as commands.

The questions are asked in the chat, not through MCP elicitation: `/mcp` is stateless, and chat works in every client.

**Interview outline** (one or two questions at a time; skip what the user already answered):

1. What are you making: one novel, a series, linked stories, a game world, a history?
2. How does the writing divide: series, books, parts, chapters, scenes? Where does the actual text live?
3. Which things do you keep notes on: people, places, factions, magic, evidence?
4. Do any of them contain others, such as a city inside a region?
5. Do any happen at a time or last for a period? Real calendar only.
6. How are they connected: "appears in", "married to", "works for"? Which connections have dates?
7. Which tabs do you want, and which things belong together in one?
8. Which should come with a page for longer writing?

**Rules in the guide:** start from the nearest built-in template; prefer fewer types; show an outline in plain words and get a yes
before saving; never ask for story text; say what the app can't do (custom fields, custom calendars) rather than imitating it.

## 5. The design format

The agent doesn't send `UniverseStructure` directly. That format holds things an agent shouldn't choose or tends to get wrong:
system keys, `isSystem`, the root type, palette, settings and sort numbers. It sends a smaller **`StructureBlueprint`**:

```json
{
  "name": "Harbor Street Mysteries",
  "description": "A detective series",
  "views": [{ "key": "books", "name": "Books", "kind": "tree" }],
  "itemTypes": [
    { "key": "case", "name": "Case", "plural": "Cases", "view": "books",
      "hasDocument": false, "dates": "period", "manuscriptRole": "manuscript", "color": "#4477AA" }
  ],
  "contains": [
    { "parent": "case", "child": "chapter", "show": "nested", "order": "manual", "createAutomatically": false }
  ],
  "linkTypes": [
    { "key": "suspectIn", "name": "Suspect", "forward": "is a suspect in", "reverse": "has suspect",
      "directional": true, "timed": false, "pairs": [{ "from": "person", "to": "case" }] }
  ]
}
```

Allowed values are those of the existing enums: `kind` is `tree`, `tabbedLists` or `list`; `show` is `nested`, `documentsPanel` or
`editButton` (one document opened from its parent, like Story Text); `order` is `manual`, `alphabetical` or `byDate`.
`createAutomatically` makes exactly one child.

`StructureBlueprint.Build()`:
- starts from the Blank template's root, planning documents, cross-reference, palette and settings;
- adds the rule under the root for every type that has a view, and numbers everything in list order;
- lets planning documents attach to every type without a document of its own;
- returns a `UniverseStructure`, which then goes through the existing `StructureValidator`.

**Checks the validator doesn't make today**, added for blueprints because the input is untrusted:
- Keys match `^[a-z][A-Za-z0-9]{0,49}$`. View keys appear in URLs (`/view/{ViewKey}`).
- Names and labels are at most 100 characters.
- At most 12 views, 60 item types, 300 containment rules, 40 link types and 300 pairs.
- Reserved keys (`universe`, `planningDocument`, `crossReference`) are refused.

**Added while building slice 1**, so the built-in templates survive template → blueprint → structure:
- Optional fields: `filterLinkType` on a view, `newName` and `crossReferences` (default true; only for types with a document) on an
  item type, `createLabel` on a `contains` rule, and `universePlanningDocuments` (default true) on the design.
- `contains` may name `universe` as the parent, to set a top-level type's order or label. It can't name `planningDocument` or
  `crossReference`, and link pairs can't name any reserved key.
- `show` also accepts `hidden`, the fourth existing value.
- The description is at most 2,000 characters; names and labels can't contain control characters.
- When a count limit is exceeded, the structure validator is skipped until the lists fit.
- Left out of a blueprint on purpose: system keys and `isSystem` (other than root, planning documents and cross-reference), icons,
  tags, rule and link colors, min/max other than "one automatic child", `createLabel` on planning-document rules, palette and settings.

## 6. New MCP tools

| Tool | Does |
|---|---|
| `start_universe_design` | Returns the guide, the format, the limits, and the built-in templates as blueprints |
| `save_universe_design` | Creates a design, or replaces one (`designId` + `expectedVersion`). Returns the ID, version, outline, warnings and link. If invalid, it saves nothing and returns **every** problem, so the agent can fix them in one go |
| `list_universe_designs` | The user's designs, and whether each has been used |
| `get_universe_design` | One design as a blueprint, to continue later |

**Access rules**, checked in `StructureDesignService`:
- **The server's agent switch must be on.** Today that check happens per universe in `AgentRules.Effective`, and these tools have no
  universe, so they need their own check on every call.
- Per-universe approval doesn't apply: no universe is read.
- A read-only token can read designs but not save them.
- The per-token call limit applies through the existing `RunAsync`. At most 20 unused designs per user.
- Only **built-in** templates are offered. Custom templates may hint at private projects, and what an agent reads goes to its model.

This doesn't lift the W-14.4 ban on structure editing: a design has no effect until a person uses it.

**Added while building slice 3:**
- The prompt is also refused with the switch off and counts against the call limit, so nobody is walked through an interview that can't be saved.
- `save_universe_design` takes its arguments as raw JSON (with the input schema set by hand), so wrong types and unknown fields get clear
  messages. A design is at most 256 Ki characters of JSON; `/mcp` keeps Kestrel's default request limit because document saves need it.

## 7. Code changes

**Core** (`src/ReunionLiterary.Core/Structures/`)
- New `StructureBlueprint.cs`: records, `Build()`, `FromStructure()`, blueprint checks.
- New `StructureOutline.cs`: the plain-text outline, shared by the tools and the UI.
- `StructureJson.cs`: add the blueprint to `StructureJsonContext` (stays trimming-safe).

**Data**
- `Entities/Access.cs`, `AccessModel.cs`: new `StructureDesign` entity, PostgreSQL only. Add it to `IsAccessEntity`.

  | Column | Notes |
  |---|---|
  | `Id`, `UserId`, `AgentTokenId` | Owner, and the agent that saved it |
  | `Name`, `Description`, `Definition`, `DefinitionVersion` | `Definition` is `UniverseStructure` JSON |
  | `Version` | Bumped by each save; the conflict check |
  | `CreatedAt`, `UpdatedAt`, `UsedAt`, `UniverseId` | The last two are set on Create |

- New `Services/StructureDesignService.cs`: save, list, get, delete. Registered in `DataServiceCollectionExtensions.cs`.
- `Services/UniverseService.cs`:
  - New `CreateFromDesignAsync(designId, expectedVersion, name, description, editedStructure?)`. It creates the universe and marks the
    design used in one transaction. If the agent revised the design after the user opened it, it is refused with "reload and look again".
  - `CreateAsync` refuses agents. Today it refuses only the guest; no tool reaches it, so this is a safeguard.

**Added while building slice 2:**
- The design's name, description and definition aren't run through `IContentProtector`: like templates, they are structure, not universe content.
- `UniverseId` isn't a foreign key, so deleting the universe leaves the used design record. A used design can still be deleted by its owner.
- The limit of 20 unused designs is held by a per-user advisory lock; replacing and creating use conditional updates.
- A read-only token is refused saving and deleting; agents are refused deleting and creating whatever their cap.

**Data.Postgres**
- One migration: the table and its row-level security policies in the same migration (A.11). Owner only for read, insert, update and
  delete; never the guest. Administrators get no access: a design is a private draft.
- No SQLite migration: the table isn't in that model, like the other access tables.

**Server** (`src/ReunionLiterary.Server/Agents/`)
- New `UniverseDesignTools.cs` (a second tool class), `UniverseDesignPrompts.cs`, and `UniverseDesignGuide.md` as an embedded resource.
- Move the agent check, call limit and error handling of `ReunionMcpTools.RunAsync` into a shared `AgentToolRunner`, so both classes use one copy.
- `AgentServiceCollectionExtensions.cs`: register the tools and prompt; add a sentence to `ServerInstructions`, which now says to start
  with `list_universes`.

**UI**
- `NewUniversePanel.razor`: a third kind of source, `d:<id>`. The code now treats anything that isn't a template as a universe, so this
  becomes a proper three-way choice. Fills in the name and description, shows the outline, and offers "Delete this design".
- `Dashboard.razor`: read `?design=` and open the panel on it. An unknown ID or someone else's shows the same "not found".
- `AgentTokensPage.razor`: one line saying an agent can help design a universe.
- Design calls run only when `Account.HasAccounts`, since local apps don't have the table. No JavaScript.

Added while building slice 4:

- A design fills the name and description only where the user hasn't typed: an empty box, or one still holding what a design put there.
  Switching to another source leaves the boxes as they are.
- The list offers unused designs. A link to a used one says so, and links to the universe if the user can still open it.
- A design revised after it was shown is not created: the panel says so and offers "Reload the design" (Advanced settings start again).
- The outline is hidden while Advanced settings is on, because the editor then shows what will be made.
- Sign-in return: a signed-out visitor is redirected with `ReturnUrl` and comes back to the link (checked in the running app). With global
  access on, the dashboard shows a guest a "Sign in to see this design" link that returns to it.
- The UI tests with designs are in Server.Tests (`DesignPanelTests`), which has PostgreSQL; the local-app one is in UI.Tests.

## 8. Tests

- **Core:** each built-in template survives template → blueprint → structure with the same views, types, containment and links; every
  limit and reserved key is refused; all problems are reported together.
- **Data** (as `server.AsAppRole`): another user and an administrator can't read a design; an agent can't create a universe; two
  concurrent saves conflict; creating from a revised design is refused; a failed create leaves the design unused.
- **Server:** each tool is refused with the switch off, with a revoked or expired token, and for a disabled account; a read-only token
  can't save; the exact tool list test (W-14.4) gains four names; the prompt and the tool return the same guide.
- **UI:** the link opens the panel filled in; Create works with and without Advanced edits; local apps show no designs.
- **By hand:** a real interview with Claude Code, and one with a small local model if you plan to support those.

## 9. Build order

| Slice | Contents | Usable result |
|---|---|---|
| 1 | Blueprint, checks, outline | Tested C# only |
| 2 | Table, migration, service, create from design | Designs work from tests |
| 3 | MCP tools, guide, prompt | An agent can save a design |
| 4 | New universe panel and link | **The whole feature, for one user** |
| 5 | Share code; file export and import | Designs for other people, local apps and other servers |

**Slice 5 details:** a share code is random, stored only as a hash (like invites and agent tokens), expires after 14 days, and can be
revoked. Redeeming it copies the design into the recipient's account. File import and redeemed designs run the same size and key checks.

Added while building slice 5:

- Any revision, deleting the design, or creating a universe from it ends its share code; a design has one code at a time.
- `ShareHash` and `ShareExpiresAt` are columns of `StructureDesigns` (the migration was regenerated), so the owner-only policies cover them.
- "Save as file" is offered on a design, so it exists only where designs do; opening a file works on every host.

Changed after review:

- Under `universe`, only a type with a view, nested: the app shows no documents panel for the universe, so anything else was unusable.
- Unstorable text and duplicate JSON properties are refused; the save tool's schema lists choices and required fields.
- The outline has a "Not in any tab" section, so every type is listed.
- **Disabled accounts** lose their share codes. **Removed accounts** lose all their designs (decided 2026-12-23), in the removal's
  transaction, through two administrator-only SECURITY DEFINER functions.
- A used design can be deleted from the message its link shows.
- The panel does one thing at a time (sharing, redeeming, reading a file, deleting), and a slow link or share code never overrides
  what the user chose meanwhile.

## 10. Risks

- **Quality depends on the model.** The guide, the complete problem list and the user's review reduce this. The guide will need tuning.
- **The interview goes to the AI provider.** The existing warning (W-14.1) covers universes only, so the Agents page should say it too.
- **Structure is hard for a normal user to change after creation** (F-111.1). The review step has to be clear, hence the outline.
- **Links behind a proxy** need correct forwarded headers. The tool's reply also says where to find the design without the link.
- **Sign-in must return to `?design=…`.** Checked in slice 4: it does.

## 11. Decisions needed

1. **Is the designer usually the same person as the end user?** **Decided 2026-12-23: yes.** The build order stands, and the share code
   stays in slice 5.
2. **May agents see custom templates?** Recommended: no, built-in only.
3. **May every user do this, or only some?** Recommended: everyone who can make an agent token, since they can already create universes.
