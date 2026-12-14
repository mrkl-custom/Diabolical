# Diabolical — Project Spec

## Purpose
A lightweight Windows desktop app that scrapes equipment data from Diablo 4
screenshots and maintains a local JSON "database" of a character's gear.
That JSON is later fed to an AI assistant as context for build/gear planning.

This is a **hobby project** — prioritize simplicity and low maintenance
over robustness, scalability, or high-availability concerns.

## Core Flow
1. **Capture** — User presses a global hotkey, then drag-selects the tooltip
   region on screen. Fixed-region cropping isn't feasible since the item
   tooltip's position moves depending on where the cursor/item is in the
   game window, so the user manually selects the area each time.
2. **Vision LLM parse** — The cropped image is sent to the configured vision
   provider (Gemini, a local Ollama model, Grok, or Mistral) with
   a fixed prompt asking for strict JSON output matching the schema below.
   - No OCR library. No regex parsing. The vision model replaces both steps.
3. **Parse response** — Strip any markdown code fences, deserialize into
   the `EquipmentItem` model via `System.Text.Json`.
4. **Review/Edit UI** — Show the parsed item to the user for confirmation
   or correction before it's saved. LLM output isn't blindly trusted
   (unless YOLO Mode is enabled — see Decisions Log).
5. **Save** — Merge/update the item into the character's local JSON file.
   On successful save, a short, gentle audio cue plays and the status
   indicator reflects completion (see UX Feedback below).
6. **Export** — From the UI, export a character's equipment JSON to the
   clipboard or to a standalone file, for handing off to an AI assistant
   as context. This is the actual point of the app, so it should be a
   one-click/one-command action, not buried in a menu. The export carries
   the character's Gear Targets alongside the equipment (a top-level
   `targets` object, ranked by upgrade priority), the same JSON
   `get_equipment` returns over MCP.
7. **Quick Copy (alternate flow)** — A second global hotkey drag-selects
   a tooltip the same way as the main capture flow, sends it to the same
   configured vision provider, and copies the raw extracted item JSON
   straight to the clipboard. No Review/Edit dialog, no character context,
   no save to `data/characters/`. This is a throwaway lookup for pasting a
   single item into an AI assistant mid-session — not part of gear
   tracking, and doesn't touch `ItemDatabaseService`.
8. **MCP server (alternate read path)** — while the app runs with
   `Mcp.Enabled`, an AI assistant (Claude Code, Claude Desktop) can read
   saved equipment directly over MCP instead of the user exporting and
   pasting JSON. Scanned gear is read-only over MCP; the only thing an
   assistant can write is the separate per-slot Gear Targets store (see
   MCP Server and Gear Targets below).

No fallback LLM providers needed (hobby scope) — if a provider is
rate-limited, just wait and retry.

**Provider priority:** the local Ollama model is the primary, day-to-day
provider; testing and prompt verification go through it first. Gemini,
Grok and Mistral are kept working but are secondary (mostly a curiosity
for comparison), so they never drive a design or prompt decision.

## UX Feedback
- **Status indicator** — the existing "Vision Provider" status box (dot +
  text) doubles as an activity indicator, not just a connectivity check.
  It cycles through `Idle` → `Capturing` → `Processing` → back to `Idle`
  (or `Error` on failure) during both the main capture flow and Quick
  Copy, so the user has a visible "is it working right now" cue instead
  of only the scrolling status list.
- **Sound cue** — a short, gentle tone plays on a *successful* save
  (main capture flow) and a successful clipboard copy (Quick Copy).
  Does not play on failure/cancel, to avoid noise during misfires. No
  bundled licensed audio asset needed — a small synthesized tone (or
  `SystemSounds.Asterisk` as a trivial fallback) is enough for hobby scope.
- **Status log is collapsible** — collapsed by default to one line that
  shows the newest event, with a toggle to expand it into the full
  scrolling log (a few lines tall, not half the window). The equipment
  list gets the rest of the window height, since ten slots plus a seal
  and six charms no longer fit beside a large log. Expanded/collapsed
  only lasts for the session (no setting).
- **Gear list grouping and sorting** (UI-1, a trial) — two independent
  controls, BI-tool style:
  - **Group by** dropdown above the list: None, Slot category (default;
    Armor = helm/chest/gloves/pants/boots, Weapons, Jewelry =
    amulet/ring, Talisman = seal/charm), Rarity (Mythic down to Common),
    Quality (Ancestral, Normal), Target (Ranked, then No target). One
    level only; each group has a collapsible header with a row count;
    groups keep that fixed order whatever the sort.
  - **Sort**: column headers sort rows within each group, with an arrow
    on the sorted header. Default order is game order (helm, chest,
    gloves, pants, boots, weapon, amulet, ring, seal, charm). The Slot
    header sorts in game order too, so clicking it returns to the default.
  - The Quality column adds an Ancestral item's Greater Affix count,
    e.g. `Ancestral (2)`; plain `Ancestral` when it has none (UI-2).
    Display only: sorting and grouping still use the `quality` value.
  - Group by, sort and collapsed groups last for the session only.
  - The Export buttons stay visible however long the Vision Provider
    status text gets.

## MCP Server
- Hosted **inside the running app** with the official MCP C# SDK
  (`ModelContextProtocol.AspNetCore`), Streamable HTTP transport,
  stateless mode, on a background Kestrel host. Never on the UI thread,
  never touches WPF objects; status lines are marshalled to the UI by
  `MainWindow`.
- Binds **`127.0.0.1` only**, port `Mcp.Port` (default `47474`), path
  `/mcp` → `http://127.0.0.1:47474/mcp`. No bind-address setting, no
  auth. Host-header filtering (loopback names only) blocks DNS-rebinding
  requests from a browser.
- **Seven tools** (`Services/Mcp/DiabolicalMcpTools.cs`). Three read the
  scanned gear, four read/write Gear Targets:
  - `list_characters` — `[{ character, class, lastUpdated }]` for every
    saved character (an unreadable file is listed with an `error` field
    rather than failing the whole call).
  - `get_equipment(character)` — the whole character, exactly the same
    JSON as Export: the scanned character (`ItemDatabaseService.Serialize`)
    plus a top-level `targets` object (category → array of targets, same
    shape as `get_targets`) next to `equipment`, so one call gives the
    assistant "current vs. wanted". `targets` is `{}` when the character
    has none.
  - `get_slot(character, slot)` — a JSON array of the category's items,
    each in the Quick Copy / "Copy JSON" slot-inlined shape
    (`ItemDatabaseService.SerializeItems` → same node builder as
    `SerializeItem`). Always an array, even for single-item slots.
    Unchanged by Gear Targets.
  - `get_targets(character)` — the character's whole targets file,
    categories ordered by upgrade priority (the category holding rank 1
    first; see Gear Targets → `priority`). When it has no targets at all,
    the answer also carries a short `example` target so the assistant's
    first write comes out in the right shape.
  - `set_slot_target(character, slot, target, index?)` — create or
    replace one target, optionally at a given `priority` rank. Writes
    only to the targets store.
  - `set_target_priority(character, slot, priority, index?,
    priorityReason?)` — move one target to another rank without
    resending the whole target.
  - `clear_slot_target(character, slot, index?)` — remove one target, or
    every target in the category when `index` is omitted.
  - The three write tools answer with the category's targets plus a
    compact `ranking` (`[{ priority, slot, index, item }]`) of the whole
    character, since one write can shift ranks in other categories.
- **Writes never touch scanned gear.** The only writable data over MCP is
  `data/targets/`. Scanned items still change only through capture →
  review → save, so the "LLM output isn't blindly trusted" step can't be
  bypassed. Targets are the assistant's own planning notes, so they are
  not reviewed.
- **Server instructions:** the server sends MCP `instructions` on
  connect, a short usage note telling any client what targets are for and
  when to read/update them (text in the MCP-2 handoff), plus how to
  rank them: priority 1 is the user's next upgrade, and when a new goal
  is added or one is met, place it in the ranking rather than leaving it
  at the end by default (MCP-3 handoff). Tool and
  parameter descriptions document every target field. Together with the
  `example` from `get_targets`, that is the whole "how to write a good
  target" guidance; nothing is enforced beyond the fixed frame below.
- Character names match existing files case-insensitively and only
  against `ListCharacterNames()` (so no path built from raw input). Reads
  go through `ItemDatabaseService.LoadExistingAsync`, which never creates
  a character and lets corruption surface as an error.
- Errors come back as MCP tool errors (`isError: true`): unknown
  character lists the known ones; unknown/empty slot lists the slots that
  have items (for target tools: lists all valid categories); a corrupted
  file says so; a bad `rarity` lists the allowed values; an out-of-range
  `index` says the category's capacity. Clearing a slot that has no
  targets is an error too. Arguments of the wrong JSON type (e.g. an
  affix as a plain string) say what didn't match.
- Status list: one line on start (with URL), one on failure (e.g. port in
  use — the rest of the app keeps working), one per tool call (write
  calls name the character and slot).
- Out of scope: writes to scanned gear, search, MCP resources/prompts, a
  settings UI.

**Connecting clients** (default port 47474, endpoint path `/mcp`):
- Claude Code: `claude mcp add --transport http diabolical
  http://127.0.0.1:47474/mcp`
- Claude Desktop: `claude_desktop_config.json` only accepts stdio servers,
  and Custom Connectors are opened from Anthropic's cloud so they can't
  reach localhost. Use the `mcp-remote` bridge (needs Node.js):
  `"command": "npx", "args": ["-y", "mcp-remote",
  "http://127.0.0.1:47474/mcp", "--transport", "http-only"]`.

## Tech Stack
- **C# + WPF** (.NET, Windows-only)
- `System.Net.Http.HttpClient` — direct REST calls to vision providers (no SDK)
- `System.Text.Json` — serialization
- `ModelContextProtocol.AspNetCore` + the ASP.NET Core shared framework —
  in-app MCP server only
- Local JSON files for storage — no database engine

## JSON Schema (character equipment file)
```json
{
  "character": "MyBarb",
  "class": "Barbarian",
  "lastUpdated": "2026-07-06T00:00:00Z",
  "equipment": {
    "helm": [
      {
        "name": "Rage of Harrogath",
        "itemType": "Helm",
        "rarity": "Unique",
        "quality": "Ancestral",
        "itemPower": 800,
        "masterworkingQuality": 25,
        "affixes": [
          { "text": "+40% Fury Generation", "greaterAffix": false },
          { "text": "+180 Dexterity +[150 - 180] (Class Only)", "greaterAffix": false }
        ],
        "specialEffects": ["..."],
        "sockets": [],
        "transfigured": false,
        "modifiable": true,
        "horadric": false,
        "talismanSet": ""
      }
    ],
    "weapon": [ { }, { }, { }, { } ],
    "seal": [ { } ],
    "charm": [ { }, { }, { } ]
  }
}
```

Field notes:
- `itemType`: the tooltip's type line, verbatim (e.g. "Two-Handed Mace
  (Bludgeoning)", "Chest Armor", "Unique Quarterstaff"). Disambiguates
  same-category items that would otherwise serialize identically — most
  useful for `weapon` (up to 4 entries) and armor slots. Empty string if
  the tooltip had no such line.
- `rarity`: `Common | Magic | Rare | Legendary | Unique | Mythic`
- `quality`: `Normal | Ancestral` — separate axis from rarity
- `masterworkingQuality`: the tooltip's numeric "Quality" stat shown near
  Item Power (e.g. "29 (⊛ +25) Quality" -> `29`) — a completely separate
  axis from `quality` (Normal/Ancestral) above, which shares the word
  "Quality" only by coincidence. Normally `0`-`25` (Masterworking upgrade
  ranks), but Transfiguration can push it higher, so no upper bound is
  enforced or validated.
- `affixes`: each entry has `text` (verbatim stat line, in tooltip order —
  inherent lines, rolled affixes, tempered/transfigured lines, all of it)
  and `greaterAffix` (bool, marks a sunburst Greater Affix glyph). There
  is deliberately no "origin" field distinguishing Base/Tempered/
  Transfigured/Implicit rolls — that distinction isn't reliably readable
  from a screenshot alone (see Decisions Log), so it isn't tracked.
- `specialEffects`: replaces a single `aspect` field. Holds zero entries
  (normal rares/magic items), one entry (a Legendary's imprinted aspect),
  or several (a Unique/Mythic's multiple passive effect paragraphs, or a
  Transfigured amulet's extra Legendary power via Kullean Tuning Prism)
- `sockets`: one entry per socket, in order, verbatim. Socket capacity is
  fixed by the game and category, not something the schema enforces:
  gloves/boots never have sockets; amulet/ring hold 0-1; helm/chest/pants
  and two-handed weapons/bows hold 0-2; one-handed weapons/Focus/Shield
  hold 0-1. Not every eligible item actually has a socket added (the
  Jeweler adds them one at a time via a Scattered Prism), so fewer than
  the max is normal. A socket entry is one of: the literal `"Empty
  Socket"`; a socketed Gem's resulting stat line with no gem name
  attached (e.g. `"+250 Resistance to All Elements"`, a weapon Gem's
  damage multiplier) — a 2-socket item can show the identical line twice,
  one entry per socket, since Gems are independent per socket; or a
  completed Runeword — only possible when both sockets of a 2-socket item
  hold a matching Ritual+Invocation rune pair — as one combined `"<Name>
  (<ratio>) - <Runeword Name>: <effect text>"` string representing both
  sockets together. Gems and Runes share the same sockets (filling one
  type clears the other), so an item never shows both at once.
- `transfigured` / `modifiable`: tracks Horadric Cube crafting state —
  whether the item has been Transfigured, and whether it can still be
  modified (tempered/masterworked/enchanted/imprinted) or is locked
- `horadric`: `true` when the item is a Horadric item (Season 16) — the
  word "Horadric" appears in its type line (e.g. "Ancestral Horadric
  Legendary Helm"). The Horadric line itself (gold star bullet with the set
  name in green text, sitting just above the Legendary power) is still captured in `affixes` in tooltip order
  like any other stat line — the flag only marks the item, it doesn't
  move the line. Whether that line is currently active (it shows dimmed
  until its Talisman set's 2-piece bonus is active) is live character
  state and is not tracked. Defaults to `false`.
- `talismanSet`: the name of the Talisman set the item belongs to or
  feeds, verbatim (e.g. "Berserker's Crucible", "Rite of the Nameless"),
  or empty string when none. For a set Charm it's the charm's own set;
  for a Horadric item it's the set its Horadric line names (jewelry's
  "+1 Set count to <set>", or the set a weapon/armor line depends on).
  One set per item. Set-bonus effect paragraphs on a Charm (the 2-/4-/
  5-piece text) go in `specialEffects`; a Seal's "Charm Set Bonus"
  affixes stay in `affixes`. Defaults to `""`, so character files saved
  before this field existed still load unchanged.
- Category capacities: single-instance slots (helm, chest, gloves, pants,
  boots, amulet, seal) hold 1 item; `ring` holds 2; `weapon` holds 4
  (Barbarian's weapon-swap mechanic — up to two full one-hand/one-hand
  sets); `charm` holds 6 (the game's hard maximum). Authoritative source is
  `ItemDatabaseService.CategoryCapacities`.

### Talisman items (Seal + Charms)
Seals and Charms (Lord of Hatred's Talisman system) are stored as two more
**categories inside the same `equipment` dictionary**, using the exact same
`EquipmentItem` shape as gear — they carry rarity, item power, and affixes
the same way a piece of gear does, so no separate model or JSON section
was needed:
- `"seal"` — capacity 1, like any single-instance gear slot.
- `"charm"` — capacity 6 (the game's hard maximum). The seal currently
  equipped may unlock fewer than 6 charm slots, but that's an in-game
  current-state detail, not something the schema tracks — the array will
  only ever contain charms the user actually captured, so it self-limits.
- Vision extraction's `slot` field recognizes `"seal"` and `"charm"` as
  valid values alongside the existing gear categories.

This reuses `ItemDatabaseService`'s existing category-capacity/merge/evict
logic as-is (see Decisions Log) — no new storage code path.

## Gear Targets (per-slot upgrade goals)
A per-character set of "what I want in this slot next" notes, written by
the AI assistant over MCP (see MCP Server) and shown read-only in the app.
They let any assistant compare the scanned item against the goal in one
call, instead of relying on its own chat memory.

**Storage:** one file per character, `data/targets/{characterName}.json`
(gitignored, like `data/characters/`). Separate directory on purpose:
`ItemDatabaseService.ListCharacterNames()` lists every `*.json` in
`data/characters/`, and a broken targets write must never be able to
touch scan data. A targets file exists only for a character that already
has an equipment file; character names resolve the same way as the read
tools (case-insensitive, only against `ListCharacterNames()`). Removing
gear never touches targets, and vice versa.

```json
{
  "character": "MyBarb",
  "lastUpdated": "2026-12-13T00:00:00Z",
  "targets": {
    "amulet": [
      {
        "base": {
          "rarity": "Mythic",
          "uniqueName": "Blood-Mad Idol",
          "itemType": "Amulet",
          "ancestral": true
        },
        "affixes": [
          { "text": "Vulnerable Damage Multiplier", "greaterAffix": true },
          { "text": "Damage Over Time Multiplier", "greaterAffix": true },
          { "text": "Dexterity", "greaterAffix": true },
          { "text": "Attack Speed", "greaterAffix": true }
        ],
        "tempers": ["Damage Over Time"],
        "masterwork": "Max rank (25)",
        "power": "",
        "source": "Mythic drop, or the Horadric Cube",
        "notes": "Own one already with a GA on Vulnerable. Chase GAs on the other three.",
        "priority": 1,
        "priorityReason": "Biggest damage gain left; the rest of the gear is close to done",
        "updatedAt": "2026-12-13T00:00:00Z"
      }
    ]
  }
}
```

Field notes (the frame is fixed; values are plain text the assistant
writes, never validated against game data):
- **Category key** — same category names as `equipment` (`helm`,
  `chest`, `gloves`, `pants`, `boots`, `amulet`, `ring`, `weapon`,
  `seal`, `charm`). Each holds an array of targets, capped at the same
  `ItemDatabaseService.CategoryCapacities` as gear (`ring` 2, `weapon` 4,
  `charm` 6, everything else 1). Targets are positional within their
  category but are NOT paired to a specific scanned item; for multi-item
  categories, `base.itemType`/`uniqueName` and `notes` say which piece a
  target is about.
- **`base`** — the only typed part:
  - `rarity`: `Any | Legendary | Unique | Mythic` (`Mythic` matches the
    scanned items' `rarity` value, so current and target compare
    directly). `Any` + a `power` gives a plain "Ancestral amulet with
    Aspect X" target. Rejected with the allowed list if unknown.
  - `uniqueName`: the Unique/Mythic's name; `""` otherwise.
  - `itemType`: as generic as the goal is. Jewelry and armor just say
    the slot ("Amulet", "Helm"); weapons name the type ("Dagger",
    "Two-Handed Mace") because the type matters there.
  - `ancestral`: bool.
- **`affixes`** — `{ text, greaterAffix }`, the same shape as a scanned
  item's affixes. `text` is the stat name as the tooltip words it, without
  roll numbers unless a minimum roll is the point. `greaterAffix: true`
  means "want this as a GA". For a Unique/Mythic the affixes are fixed by
  the item, so the list just says which ones should be GA.
- **`tempers`** — string list of wanted Tempering lines (the anvil-icon
  lines on a tooltip), kept apart from `affixes`.
- **`masterwork`**, **`power`** (aspect name for a Legendary; `""` for a
  Unique/Mythic, whose power is built in), **`source`** (where it most
  likely comes from), **`notes`** — free text, `""` when unused.
- **`priority`** — the target's upgrade rank across the whole
  character (all categories together), `1` = chase this next. The app
  keeps ranks unique and contiguous (`1..n`, n = the character's target
  count): writing a target at rank N moves the targets at N and below
  down one; clearing one closes the gap; a rank past the end lands last.
  A replaced target keeps its rank unless a new one is given; a new
  target without one goes last. Targets files from before this field
  load as unranked and get ranks after the ranked ones, in file order.
- **`priorityReason`** — free text, why it ranks there ("biggest DPS
  gain", "cheap: one Cube craft"); `""` when unused.
- **`updatedAt`** (per target) and **`lastUpdated`** (file) are set by
  the app on write; the assistant never supplies them.
- No `sockets` field: a wanted gem/runeword goes in `notes` (see Open
  Decisions).

## Project Structure
```
Diabolical/
├── .gitignore
├── README.md
├── LICENSE
├── Diabolical.sln
│
├── src/
│   └── Diabolical/
│       ├── Diabolical.csproj
│       ├── App.xaml
│       ├── App.xaml.cs
│       ├── app.manifest                   # requireAdministrator + PerMonitorV2 DPI — see Decisions Log
│       │
│       ├── Properties/
│       │   └── AssemblyInfo.cs
│       │
│       ├── Views/
│       │   ├── MainWindow.xaml
│       │   ├── MainWindow.xaml.cs
│       │   ├── EquipmentRow.cs            # gear list row incl. best target rank (unit tested)
│       │   ├── GearListLayout.cs          # game order + Group by options (unit tested)
│       │   ├── ReviewEditDialog.xaml      # confirm/edit parsed item before save
│       │   ├── ReviewEditDialog.xaml.cs
│       │   ├── ItemDetailsDialog.xaml
│       │   ├── ItemDetailsDialog.xaml.cs
│       │   ├── SelectionOverlayWindow.xaml
│       │   └── SelectionOverlayWindow.xaml.cs
│       │
│       ├── Services/
│       │   ├── ScreenCaptureService.cs    # hotkey + screenshot/crop
│       │   ├── QuickCopyService.cs        # independent throwaway lookup flow
│       │   ├── OverlayCaptureSession.cs   # shared overlay-open/reentrancy-guard helper
│       │   ├── ScreenRegionCapture.cs     # shared screen-region → PNG bytes capture
│       │   ├── DisplayMonitors.cs         # monitor bounds in physical pixels (per-monitor overlays)
│       │   ├── IVisionService.cs
│       │   ├── GeminiVisionService.cs     # API call + prompt template
│       │   ├── GeminiApiModels.cs
│       │   ├── OllamaVisionService.cs
│       │   ├── OllamaApiModels.cs
│       │   ├── GrokVisionService.cs
│       │   ├── GrokApiModels.cs
│       │   ├── MistralVisionService.cs
│       │   ├── MistralApiModels.cs
│       │   ├── VisionServiceFactory.cs
│       │   ├── ExtractionJsonParser.cs
│       │   ├── ItemDatabaseService.cs     # read/write character JSON
│       │   ├── GearTargetService.cs       # read/write data/targets/ (Gear Targets)
│       │   ├── GearTargetFormatter.cs     # targets as text for the item details Target panel
│       │   ├── ProviderStatusPresenter.cs # connectivity/activity status text, UI-free
│       │   ├── ClipboardHelper.cs         # Clipboard.SetText with a flake retry
│       │   ├── HotkeyManager.cs           # global hotkey registration
│       │   ├── AppSettingsLoader.cs
│       │   ├── RepoPaths.cs
│       │   ├── DarkTitleBar.cs
│       │   └── Mcp/
│       │       ├── DiabolicalMcpTools.cs  # gear read tools + target read/write tools (Kestrel-free, unit tested)
│       │       ├── GearTargetInput.cs     # set_slot_target's argument + its field descriptions
│       │       └── McpServerHost.cs       # background Kestrel host, loopback-only
│       │
│       ├── Models/
│       │   ├── EquipmentItem.cs
│       │   ├── CharacterEquipment.cs
│       │   ├── GearTarget.cs              # targets file model
│       │   ├── ParsedItemExtraction.cs
│       │   ├── ItemExtractionResult.cs
│       │   ├── ItemRarity.cs
│       │   ├── ItemQuality.cs
│       │   ├── ItemAffix.cs
│       │   ├── ActivityState.cs           # Idle/Capturing/Processing/Error
│       │   └── AppSettings.cs             # API key, hotkey config, etc.
│       │
│       ├── Prompts/
│       │   └── item_extraction_prompt.txt # vision system prompt + schema/examples
│       │
│       └── Resources/
│           ├── DarkTheme.xaml             # app-wide dark WPF theme (see App.xaml)
│           └── (icons, background art, sound asset if any)
│
├── data/
│   ├── characters/                        # gitignored — user's actual JSON output
│   │   └── .gitkeep
│   ├── targets/                           # gitignored — Gear Targets, written over MCP
│   │   └── .gitkeep
│   └── exports/
│       └── .gitkeep
│
└── tests/
    └── Diabolical.Tests/
        ├── Diabolical.Tests.csproj
        └── ... (unit tests per component)
```

## Deployment
For running a standalone "production" copy independent of the dev
checkout (so active development in VS Code isn't interrupted):

```
dotnet publish src/Diabolical/Diabolical.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```

Framework-dependent, not self-contained — requires the .NET 10 Desktop
Runtime installed on the machine running it, but produces a much smaller
output (~a few MB vs. ~160MB self-contained). Does not reduce runtime
memory usage (the CLR + WPF stack still loads into the process either
way) — this is a disk-footprint choice, not a memory one.

The in-app MCP server adds a framework reference to
`Microsoft.AspNetCore.App`, so the machine also needs the **ASP.NET Core
Runtime 10** (the .NET 10 *Hosting Bundle* or the *ASP.NET Core Runtime*
installer) next to the Desktop Runtime. The publish command above works
unchanged (single-file exe ~3.8 MB, both frameworks listed in its
runtimeconfig); this is required even with `Mcp.Enabled: false`, since
the runtime resolves frameworks at startup.

Copy the resulting `publish/` output to a separate folder outside the
repo, alongside its own `appsettings.local.json` and `data/characters/`.
`RepoPaths.FindRepoRoot()` already supports this with no code changes —
it walks up looking for `Diabolical.sln`, and falls back to the exe's own
directory when none is found, which is exactly where the standalone
copy's config/data live.

Don't run the dev build and a standalone copy simultaneously — both
register the same global hotkeys (and the same MCP port), and the second
instance will fail.

## Config & Secrets
- Vision provider credentials/config live in `appsettings.local.json`, gitignored.
- Check in `appsettings.example.json` showing the expected shape, no real key.
- `appsettings.local.json` has two hotkey blocks, `Hotkey` (main capture)
  and `QuickCopyHotkey`, same `Modifiers`/`Key` shape, defaulting to
  non-colliding bindings (e.g. `Ctrl+Alt+D` and `Ctrl+Alt+C`).
- `appsettings.local.json` also has a top-level `YoloMode` boolean
  (default `false`) — see Decisions Log for what it skips.
- `appsettings.local.json` has an `Mcp` block: `Enabled` (default
  `false`) and `Port` (default `47474`). A config without the block loads
  with those defaults.
- `.gitignore` includes:
  ```
  bin/
  obj/
  *.user
  data/characters/*.json
  data/exports/*.json
  data/targets/*.json
  appsettings.local.json
  .vs/
  .vscode/
  ```
- **Open**: first-run population mechanism for `appsettings.local.json`
  (manual copy-and-edit vs. a first-run settings UI) is still unspecified —
  see Open Decisions.

## Decisions Log
- **Item model refactored to support Mythic rarity, Ancestral quality,
  Tempering, and Transfiguration.** Rarity enum now includes `Mythic`.
  `quality` (`Normal`/`Ancestral`) added as a separate axis. `affixes`
  changed from flat strings to `{ text, source }` objects, where `source`
  is `Base`, `Tempered`, or `Transfigured` — needed because Tempering and
  Transfiguration add rolls distinct from an item's base affixes. The
  single `aspect` field was replaced with `specialEffects: string[]` to
  hold a Legendary's one aspect, a Unique/Mythic's several passive effect
  paragraphs, or a Transfigured amulet's extra Legendary power. Added
  `transfigured` and `modifiable` flags to track Horadric Cube crafting
  state (a Transfigured item is usually locked from further crafting).
- **Vision output includes an inferred `slot` field**, separate from the
  final stored schema, so the merge step knows which equipment slot the
  parsed item belongs to. Review UI allows correcting it if the vision
  model guesses wrong.
- **Capture: drag-select, not fixed-region.** Tooltip position in-game
  moves depending on cursor/item location, so a fixed crop region isn't
  reliable. User hits the hotkey, then drags a selection box over the
  tooltip each time.
- **Storage: one JSON file per character**, stored under
  `data/characters/{characterName}.json`. `ItemDatabaseService`
  reads/writes/merges against a single character's file at a time, and
  supports removing a single item from a category without touching the
  rest of the file.
- **HotkeyManager generalized to support multiple registered hotkeys**
  (previously supported exactly one, via a hardcoded id/event pair).
  Needed to add the Quick Copy hotkey without touching the existing
  capture hotkey's registration.
- **Quick Copy is implemented as an independent service, not a
  modification of ScreenCaptureService.** It reuses the same
  `SelectionOverlayWindow` drag-select and the same `IVisionService`, but
  has no character context and never touches `ItemDatabaseService` —
  keeping the tracked-gear flow and the throwaway-lookup flow fully
  decoupled.
- **Quick Copy's clipboard JSON uses the same shape as
  `ItemDatabaseService.SerializeItem`** (slot inlined as a leading property
  ahead of the item fields) — consistent formatting for anything handed to
  an AI assistant as a standalone item, whether it came from the equipment
  list or a quick lookup.
- **Vision pipeline generalized behind `IVisionService`.** Gemini 2.5
  Flash, a local Ollama model (Qwen3-VL family), Grok, and Mistral are all
  supported via `VisionServiceFactory`, selected by the `VisionProvider`
  config key. No automatic fallback between providers — switching is
  deliberate and config-driven, matching this project's hobby-scope "no
  fallback LLM providers" principle.
- **Grok support added via `GrokVisionService`** (2026-07-11), using xAI's
  OpenAI-compatible `/v1/chat/completions` REST endpoint (Bearer auth,
  base64 `image_url` content part) — no SDK, matching Gemini/Ollama's
  direct-REST approach. `GrokSettings` (`appsettings.local.json`) holds
  `ApiKey` and `Model` (default `grok-2-vision-1212`, since xAI has
  multiple vision-capable model tags). Availability check hits
  `GET /v1/models` with the same Bearer token.
- **Mistral support added via `MistralVisionService`** (2026-07-11), using
  Mistral's `/v1/chat/completions` REST endpoint (Bearer auth). Mostly
  OpenAI-compatible like Grok's, but with one wire-format difference:
  Mistral's `image_url` content part is a bare data-URL string, not a
  nested `{"url": ...}` object — `MistralContentPart.ImageUrl` is typed
  as `string?` accordingly, unlike `GrokContentPart.ImageUrl`. Defaults
  to `mistral-small-latest` rather than a dated Pixtral tag, since
  Pixtral-12B-2409 (the earlier dedicated vision model) carries a
  12/2025 deprecation date in Mistral's own docs — the `-latest` alias
  avoids baking in a model tag that goes stale.
- **Talisman system (Seal + Charms) folded into the existing `equipment`
  dictionary, reversing the earlier "separate top-level section" plan.**
  Confirmed via screenshots that a Seal and Charms are structurally
  identical to gear items (rarity, item power, affixes), so they reuse
  `EquipmentItem` directly. Added as two new categories: `"seal"`
  (capacity 1) and `"charm"` (capacity 6, the game's hard maximum — the
  currently-equipped Seal may unlock fewer slots than 6, but the schema
  doesn't model that live-state detail since captured charms are
  inherently self-limiting). `ItemDatabaseService`'s existing
  capacity/merge/eviction logic (already used for `weapon`/`ring`) covers
  this with just one new `CategoryCapacities` entry — no new storage code
  path. The extraction prompt's `slot` enum gains `"seal"` and `"charm"`.
- **Status indicator doubles as an activity indicator.** The existing
  Vision Provider status box (dot + text) now also reflects
  Idle/Capturing/Processing/Error state for both the main capture flow
  and Quick Copy, not just provider connectivity.
- **Sound cue added on successful save/copy only**, not on failure or
  cancel, to avoid noise during misfires. No bundled audio asset required
  for hobby scope — a small synthesized tone or a system sound is enough.
- **YOLO Mode (`AppSettings.YoloMode`, `appsettings.local.json`, off by
  default).** When enabled, skips the Review/Edit dialog on a scanned item
  (the vision model's parse is saved as-is) and skips the "are you sure"
  confirmation on equipment removal, for a faster capture loop once a user
  trusts the vision model's output. Referenced by Core Flow step 4.
- **App runs elevated (`requireAdministrator` in `app.manifest`).** Needed
  because Windows UIPI blocks `WM_HOTKEY` delivery to a non-elevated
  process while an elevated game (Diablo 4, if it's running as admin) has
  foreground focus — without elevation, the capture/Quick Copy hotkeys
  would silently stop firing mid-game. The alternative, `uiAccess`,
  requires code-signing, which isn't a good fit for a hobby project, so
  full elevation is the pragmatic trade-off. This does mean everything
  else in the process — HTTP calls, clipboard, file dialogs/exports —
  also runs elevated; kept in check by sanitizing character-name input
  used as a file name and not crashing on malformed provider responses.
- **Item model extended with `itemType`, `sockets`, and
  `ItemAffix.GreaterAffix`** (2026-07-11 tooltip-screenshot review,
  BACKLOG.md V1–V6). `itemType` captures the tooltip's type line verbatim
  so same-category items (esp. the 4-slot `weapon` category) don't
  serialize identically. `sockets: string[]` holds one entry per socket
  (`"Empty Socket"` or the rune/gem name + runeword effect text verbatim)
  — previously dropped or leaked into `specialEffects`. `ItemAffix.
  GreaterAffix: bool` marks a line carrying the sunburst Greater Affix
  glyph. The prompt also gained an explicit ignore-list (flavor text,
  Sell Value, Durability, Requires Level, Account Bound, expansion tags,
  Crafted/Armory Loadout badges) so these don't leak into
  `specialEffects`. (This entry originally also added an `AffixSource`
  origin field — see below for its removal.)
- **Extraction prompt hardened against two real-world misextractions**
  found via live captures (2026-07-11): (1) `quality` was being flipped to
  `Ancestral` off the unrelated numeric "`<NN> (⊛ +MM) Quality`" roll-score
  stat shown near Item Power this season — the field-name collision with
  our own `quality` (Normal/Ancestral) confused the vision model, so the
  prompt now says explicitly that `quality`/`rarity` must come only from
  the literal words on the item's type line. (2) Socketed runewords (e.g.
  "NeoOhm (200/600) - Graceful Trickery" plus its effect text) were being
  dropped entirely instead of populating `sockets` — the prompt now
  describes the socket block's concrete visual pattern and position
  (after specialEffects, before footer metadata) and includes a worked
  example. A third issue found in the same pass — an explicit red
  "Unmodifiable" tag being ignored in favor of a default `true` — is why
  `modifiable` guidance keys strictly off that tag's presence rather than
  inferring from Transfigured/Tempers state.
- **`AffixSource` (`Base | Tempered | Transfigured | Implicit`) removed
  from `ItemAffix` entirely** (2026-07-11) — after using the app against
  real tooltips, distinguishing an affix's origin (Base vs. Tempered vs.
  Transfigured) turned out not to be reliably readable from a screenshot:
  the marker-icon heuristic the prompt relied on (added in the entry
  above) doesn't hold up in practice, and repeated attempts to refine it
  weren't worth the complexity for a stat that "does not matter that
  much" for build planning. `ItemAffix` now has only `text` and
  `greaterAffix`; every stat line (implicit, rolled, tempered,
  transfigured alike) is captured in tooltip order with no origin
  classification. `Implicit`'s positional detection (above the item's
  divider) was comparatively reliable, but it was removed too for
  consistency — one field for "this is a stat line on the item," not a
  partially-reliable taxonomy.
- **`masterworkingQuality: int` added to `EquipmentItem`/`ParsedItemExtraction`**
  (2026-07-11) to track the tooltip's numeric "Quality" stat (e.g. "29 (⊛
  +25) Quality") as real data instead of ignoring it — it's the item's
  Masterworking quality score, normally `0`-`25` but uncapped since
  Transfiguration can push it higher (confirmed via a live Tuskhelm of
  Joritz capture showing 29). This is a separate axis from the `quality`
  field (Normal/Ancestral) despite the shared word "Quality" in-game; the
  extraction prompt now calls out both fields by name to keep the vision
  model from conflating them, since that exact confusion was the root
  cause of the `Ancestral` misdetections fixed just above.
- **Socket extraction guidance grounded in Diablo 4's actual socket rules**
  (2026-07-11) after repeated icon-guessing attempts from screenshots
  alone kept missing real sockets. Researched current-season mechanics:
  socket capacity is fixed per category (gloves/boots never have sockets;
  amulet/ring 0-1; helm/chest/pants and two-handed weapons/bows 0-2;
  one-handed weapons/Focus/Shield 0-1), and a filled socket holds either
  an independent Gem (bare resulting stat line, no name — e.g. a Skull
  gem's weapon Physical Damage Multiplier) or, only on a 2-socket item,
  a completed Runeword from a matching Ritual+Invocation rune pair (one
  combined name+ratio+effect line covering both sockets). The prompt
  now states these capacities explicitly per category so the model knows
  how many socket-icon lines to look for instead of only whether to look,
  and distinguishes the two content shapes (repeatable bare Gem lines vs.
  one combined Runeword line) with worked examples for each. Schema
  itself (`sockets: string[]`) didn't change — this was a prompt-accuracy
  fix grounded in facts, not a data-shape fix. No code guarantees
  vision-model reliability here; this raises the ceiling, it doesn't
  eliminate misses.
- **Extraction prompt rewritten for weaker vision models** (2026-07-11).
  Gemini handled the previous ~280-line prompt fine, but Mistral and the
  local Ollama model kept missing sockets (or seeing only one of two) and
  Greater Affixes — the guidance for those two tasks was buried in dense
  inline schema comments and five long examples. The rewrite (~150 lines)
  keeps the schema and all hardening rules from the entries above, but
  restructures: a fixed top-to-bottom tooltip-layout map first (so the
  model knows *where* the socket block sits), then dedicated GREATER
  AFFIXES and SOCKETS sections with imperative scan instructions, then
  one combined example (Greater Affix + two identical gem sockets)
  replacing the previous five. Two new mechanisms: a cross-check rule
  (sunburst-glyph count after the item name must equal the number of
  `greaterAffix: true` lines — the tooltip provides this verification
  signal for free) and a three-item pre-output checklist covering the
  known failure modes. Also swapped the `⊛` glyph for ASCII `*` so the
  prompt is plain ASCII throughout. Schema unchanged; parser untouched.
- **Prompt examples must be fictional items** (2026-07-11). The rewrite
  above initially reused a real item (Bonebreaker of Channeling) as its
  worked example — and when the user then scanned that exact item, the
  local model regurgitated the example's (edited, wrong) affix list and
  GA flags instead of reading the screenshot: example-anchoring is a real
  failure mode for weaker vision models. The example is now an obviously
  made-up item ("Example Sword of Illustration") with placeholder-looking
  numbers, framed with an explicit "format illustration only — never
  reuse its values" warning, and the pre-output checklist gained a
  "nothing carried over from the example" item. Same pass also sharpened
  the two weak-model failure modes from live testing: the GA bullet is
  described as the exact same orange sunburst glyph that repeats after
  the item name (not a generic "star vs dot"), and socket lines are
  distinguished from affixes by position (only after the special-effect
  paragraphs) and icon size (large gem/skull picture vs. small diamond
  bullet), with an explicit "never add socket lines to affixes" rule —
  Mistral had been lumping the two gem lines into the affix list.
- **Per-affix `bullet` scratch field added to the prompt's output schema**
  (2026-07-11) after the local model, now reading all affix lines, still
  misassigned GA flags — it flagged a tempered line (blue icon) as a GA,
  most likely because tempered rolls render their numbers orange just
  like GA lines do. Each affix object in the model's JSON now requires a
  `"bullet"` field (`"grey-diamond" | "blue-square" | "orange-sunburst"`)
  that must be identified BEFORE setting `greaterAffix` (true iff
  orange-sunburst), plus an explicit "number color is NOT a signal" rule.
  The app ignores the field entirely — `System.Text.Json` skips unknown
  properties by default, so `ItemAffix` needed no change; it exists purely
  as forced structured inspection inside the JSON output (a
  chain-of-thought the strict-JSON-only format otherwise forbids). A
  regression test pins the tolerated-unknown-property behavior. Same
  pass: socket hunting got a positional landmark ("socket lines sit in
  the gap between the last special-effect paragraph and 'Requires
  Level'"), and the "strip a leading `Imprinted:` prefix" instruction —
  which weaker models ignore — is now enforced deterministically in
  `ExtractionJsonParser` instead of trusted to the prompt.
- **Ollama requests now set explicit `options` (`num_ctx: 8192`,
  `temperature: 0`)** (2026-07-11). Root cause of the local model
  "ignoring" prompt instructions (missed sockets, schema fields never
  emitted, run-to-run inconsistency): the extraction prompt alone
  measures 2,214 tokens (verified via `prompt_eval_count`), plus ~650
  vision tokens per tooltip screenshot plus the JSON output — at or past
  Ollama's default context window (2048–4096 depending on version), and
  Ollama truncates silently on overflow. No `options` were being sent at
  all, so the default always applied. Temperature 0 additionally makes
  extraction deterministic. Same investigation found the local config was
  still pointing at `qwen2.5vl:3b` (older generation) even though
  `qwen3-vl:8b` — the family this project planned for — was already
  pulled; config switched to `qwen3-vl:8b` for testing.
- **Runtime and vision provider refresh** (2026-12-10), after the project
  sat idle since July 2026:
  - **Retargeted both projects from `net8.0-windows` to
    `net10.0-windows`** — .NET 8 left support 2026-11-10. `.NET 10` SDKs
    were already installed (10.0.303, 10.0.404). Bumped NuGet packages to
    current versions tested against the new target:
    `Microsoft.NET.Test.Sdk` 17.14.1→18.13.0, `xunit.runner.visualstudio`
    3.1.4→4.0.2 (still runs `xunit` v2 tests fine per its own docs, so
    `xunit` stayed at 2.9.3 rather than migrating to v3), `coverlet.collector`
    6.0.4→10.1.1. Dropped the explicit `System.Drawing.Common`
    `PackageReference` entirely — NuGet's pruning feature now flags it
    (`NU1510`) as automatically supplied by the Windows Desktop shared
    framework on `net10.0-windows`, so an explicit reference is redundant
    (it still built fine either way; removed to clear the warning).
    `dotnet publish` with the exact flags in this doc's Deployment section
    still produces a ~1.5MB framework-dependent single-file exe —
    unchanged. Full test suite (45 tests) passes on the new target.
  - **Verified the Ollama path end to end against a live Ollama 0.40.21
    instance** with `qwen3-vl:8b` — sent the app's exact `/api/generate`
    request shape (`options.num_ctx: 8192`, `options.temperature: 0`,
    base64 image), got back a clean `response` field with the model's
    `thinking` content in its own separate field, confirming
    `OllamaVisionService` (which only reads `response`) is unaffected by
    thinking-capable models. `Ollama.Model` was already fully
    config-driven (no code change needed) — confirmed by testing
    `qwen3-vl:8b` (pulled) and inspecting `qwen3-vl:4b` (also pulled)
    without touching `OllamaVisionService`. `qwen3.5:9b` was not pulled
    locally to test directly, but research surfaced a real compatibility
    risk worth flagging rather than coding around: a known Ollama issue
    reports Qwen3.5's vision responses can land in the `thinking` field
    instead of `response` when an image is attached, which would make
    `OllamaVisionService` see an empty response and fail with its
    existing "contained no text content" error — a clean failure, not
    silent corruption, so nothing was special-cased for it. If `J` A/Bs
    `qwen3.5:9b` and hits this, the fix is model-specific (e.g. requesting
    `/api/chat` instead of `/api/generate`, or a `think: false` request
    flag), not a default-path change. Separately, small Qwen3.5 variants
    (0.8B–9B) reportedly ship with thinking off by default, so no
    `think`-suppression option was added to `OllamaGenerateOptions`.
  - **Added `Gemini.Model` to `GeminiSettings`** (`appsettings.local.json`),
    matching how `Grok`/`Mistral`/`Ollama` already expose their model as
    config. `GeminiVisionService` now takes `model` as a constructor
    parameter instead of a hardcoded `const string Model =
    "gemini-2.5-flash"` — that tag is deprecated and (per Google's Gemini
    API docs/changelog as of this date) auto-routes to
    `gemini-3.5-flash-lite` as of 2026-12-01 at that model's rates, so
    pinning it directly avoids an unannounced-to-us rate/model swap.
    Default changed to `gemini-3.5-flash-lite` (current cost-effective
    Flash-tier model, vision-capable, the same tier `gemini-2.5-flash`
    occupied). An existing `appsettings.local.json` missing `Gemini.Model`
    still works — `GeminiSettings.Model`'s property initializer supplies
    the default on deserialization, same pattern as the other providers'
    settings classes.
  - **Bumped `Grok.Model`'s default** from `grok-2-vision-1212` (no longer
    in xAI's model list) to `grok-4.3` — per xAI's docs, several older/
    cheaper model families (`grok-4`, `grok-4.1-fast`, `grok-4-fast`,
    `grok-3`) were retired 2026-05-15 and now redirect to `grok-4.3`,
    which remains vision-capable and is the natural "stable, not the
    bleeding-edge newest" default compared to e.g. `grok-4.7`.
  - **Sanity-checked `Mistral.Model`'s default
    (`mistral-small-latest`)** — confirmed via Mistral's docs that the
    alias now points to Mistral Small 4 (released 2026-03), which folded
    Pixtral's vision capability into the base model and still accepts the
    same `image_url` content-part shape `MistralVisionService` already
    sends. No change needed.
  - `appsettings.example.json` updated to match: `Gemini.Model` added,
    `Grok.Model` bumped. `Mistral.Model` and `Ollama.Model` unchanged.

- **Season 16 refresh (2026-12-10).** The repo sat idle from Season 14
  (July 2026) to Season 16 ("Tyrael's Gambit", patch 3.3.0, Dec 1 2026).
  Changes decided in the design chat:
  - **`horadric: bool` and `talismanSet: string` added to
    `EquipmentItem`/`ParsedItemExtraction`** (J's call over a prompt-only
    option). Season 16 Horadric items carry one Horadric line (gold star
    bullet, green set-name text) tied to a Talisman set, and Charms belong to Talisman sets; making both
    explicit lets an AI assistant reason about set counts without
    re-parsing free text. Both default to empty/false so older character
    files deserialize unchanged. Horadric items are seasonal for now; if
    Blizzard removes them, the field simply stays `false`.
  - **Ollama is the primary provider** (J, 2026-12-10); cloud providers
    are secondary. Prompt changes are verified against Ollama first.
  - **Ollama default model resolved: `qwen3-vl:8b`** (the tag the example
    file already ships). Nov 2026 local benchmarks still put it first
    for OCR-style text reading at ~5.5 GB VRAM. `qwen3.5:9b` is a
    candidate worth A/B testing (similar VRAM, roughly 2-3x faster, a
    bit less accurate on text), and `qwen3-vl:4b` is the low-VRAM
    fallback if D4 and the model don't fit on the GPU together.
  - **Gemini model is configurable** (`Gemini.Model`), like Grok/Mistral/
    Ollama, instead of hardcoded `gemini-2.5-flash` — Gemini 2.5 Flash
    returns 404 for new API keys since July 2026, and Google's current
    recommendation is the 3.x Flash line. Default to a current Flash tag.
  - **Grok default model bumped** off `grok-2-vision-1212` (no longer in
    xAI's model list) to a current vision-capable Grok model.
  - **Retarget from .NET 8 to .NET 10 (LTS)** — .NET 8 left support on
    2026-11-10. Deployment now needs the .NET 10 Desktop Runtime.
  - The Season 15 "Crafted" tag on Cube-upgraded Mythics is already on the
    prompt's ignore list — no change. No new slots, rarities, or Item
    Power changes found in Seasons 15–16.
- **Horadric items and Talisman set tracking implemented** (S16-2,
  2026-12-10). `EquipmentItem`/`ParsedItemExtraction` gained
  `horadric: bool` and `talismanSet: string` per the field notes above
  (both default `false`/`""`, so a pre-Season-16 character file loads
  unchanged). The extraction prompt gained a dedicated HORADRIC ITEMS AND
  TALISMAN SETS section plus two new worked examples (a Horadric ring, a
  set Charm), matching the GREATER AFFIXES/SOCKETS section style from the
  July 2026 "weak-model-friendly structure" rewrite. The per-affix
  `"bullet"` scratch field (extraction-only, never stored — see that same
  rewrite's follow-up entries) gained a fourth value, `"green-horadric"`,
  so the model's forced bullet-classification step stays accurate for a
  Horadric line without it ever touching the stored schema. Seal handling
  follows the field notes literally: `talismanSet` stays `""` whenever a
  Seal lists "Charm Set Bonus" affixes for multiple sets instead of
  naming one set of its own. `ReviewEditDialog` and `ItemDetailsDialog`
  gained a Talisman Set field and a Horadric checkbox/flag; Quick Copy,
  export, and `SerializeItem` needed no code change since all three
  serialize `EquipmentItem` generically. Verified structurally against
  the live Ollama `qwen3-vl:8b`: the updated prompt (~14.2k chars) sends
  4,815 prompt tokens, comfortably inside `num_ctx: 8192`, and the model
  returns schema-valid JSON including both new fields with sane defaults
  when there's nothing to read. No real Season 16 screenshot was
  available, so this confirms the prompt's structure/token budget, NOT
  the Horadric/Talisman guidance's real-world accuracy — see Open
  Decisions.

- **Capture is per-monitor DPI aware** (2026-12-10), after the drag-select
  box stopped lining up with the captured crop on a 5120x2160 ultrawide.
  The app had no DPI declaration, so WPF ran system-DPI aware: one scale
  fixed at sign-in, applied to the whole virtual screen. That's wrong
  whenever a monitor's scale differs from it (mixed-DPI setups, or a scale
  changed without signing out), since Windows then stretches the app and
  virtualizes its coordinates while GDI `CopyFromScreen` reads physical
  pixels. Fix:
  - `app.manifest` declares **Per-Monitor V2** (`PerMonitorV2, PerMonitor`
    plus the legacy `true/pm`), next to `requireAdministrator`.
  - **One `SelectionOverlayWindow` per monitor** instead of one window over
    `SystemParameters.VirtualScreen*`. A WPF window spanning monitors of
    different DPI is unreliable under PMv2, while one that sits on a single
    monitor always has that monitor's DPI. `DisplayMonitors` enumerates
    monitor bounds in physical pixels. Each overlay pins itself to its
    monitor with `SetWindowPos`, and re-applies that after `OnDpiChanged`
    because WPF resizes a window that lands on a different-DPI monitor.
  - The selection becomes physical pixels via `ToPhysicalRect`: monitor
    origin + local DIPs × that window's own DPI scale, clamped to the
    monitor. Selections spanning monitors aren't supported.
  - Overlays no longer close themselves. `OverlayCaptureSession` closes all
    of them on the first completion or cancel, before capturing (so none is
    in the shot), and fires the Idle transition once, so the reentrancy
    guard still releases as before. WS_EX_NOACTIVATE and right-click cancel
    are unchanged.
  - Exclusive fullscreen D4 stays out of scope; borderless windowed is
    assumed, as before. Unit tests cover the math (per-monitor scale,
    mixed DPI, negative origin, clamping); the on-screen alignment still
    needs a manual check on the ultrawide.
  - Handoff: `handoffs/capture-dpi-per-monitor.md`.

- **Ollama requests send `think: false`, captures are downscaled, and an
  empty Ollama answer explains itself** (2026-12-10), after extraction on
  5120x2160 captures came back empty and slow.
  - **Downscale before any provider:** `ScreenRegionCapture` shrinks a
    capture whose long edge exceeds 1280px (`MaxLongEdge`), keeping the
    aspect ratio, with high-quality bicubic resampling. It never upscales.
    A 150% tooltip crop on the ultrawide (~700x1800) becomes ~498x1280, and
    the text stays readable. Done in the shared capture helper, so Gemini,
    Grok and Mistral get the smaller image too.
  - **`think: false`** is a top-level field on every `/api/generate`
    request (`OllamaGenerateRequest.Think`).
  - **Empty-response diagnostics:** `OllamaGenerateResponse` now reads
    `thinking` and `done_reason`. When `response` is empty, the error in
    the status list names `done_reason` (calling out `length` as "hit the
    token/context limit") and quotes up to 500 chars of the thinking text.
  - **Root cause found while verifying, which `think: false` can't fix:**
    on Ollama 0.40.21, Ollama's `qwen3-vl:8b` tag is the same model as
    `qwen3-vl:8b-thinking` (identical layer digests in the registry). Qwen3-VL
    ships separate Instruct and Thinking models, and the Thinking one
    ignores `think: false` (checked on both `/api/generate` and `/api/chat`).
    With the real prompt (~4.8k tokens) it wrote ~3.4k tokens of reasoning,
    used up `num_ctx: 8192`, and stopped with `done_reason: length` and an
    empty `response`. That was the failure seen on the ultrawide.
  - **Default Ollama model is now `qwen3-vl:8b-instruct`** (same size
    class; example config, README and J's configs switched). On the same
    prompt and synthetic tooltip it answered in ~4.7s with no thinking,
    `done_reason: stop`, ~315 output tokens and schema-valid JSON at both
    full size and downscaled, versus 16-24s or an empty answer from the
    Thinking tag. `think: false`
    stays, since it's correct for hybrid models such as `qwen3.5`. This
    corrects the earlier "Ollama default model resolved: `qwen3-vl:8b`"
    and "thinking content in its own field is harmless" notes: thinking is
    harmless only while the answer still fits in the context window.
  - Downscaling saved only ~200 prompt tokens on a synthetic 700x1800
    tooltip with this model (Ollama appears to cap image tokens itself),
    so most of the slowness was the thinking, not the image size. It
    still trims upload size and cloud-provider token cost.

- **Read-only MCP server, hosted in-app** (J, 2026-12-12). Lets the AI
  assistant read the character database live instead of the user
  exporting/pasting JSON; modelled on GrimWatch's MCP server but scoped
  to equipment. Decided:
  - **Three tools only:** `list_characters`, `get_equipment(character)`,
    `get_slot(character, slot)`. Seal and Charms come along as ordinary
    categories, same as everywhere else in the schema.
  - **Not included:** `search_items` (J: the frontier assistant can
    filter the full equipment itself), LLM-backed search, write tools,
    and MCP resources/prompts. Writes stay exclusively in the
    capture → review → save flow, so the "LLM output isn't blindly
    trusted" review step can't be bypassed through MCP.
  - **In-app, not a separate exe** (J: Diabolical is always running when
    the assistant is used). That rules out stdio, which is client-
    launched, so the transport is **Streamable HTTP on `127.0.0.1`**.
  - **Dependencies:** the official MCP C# SDK's ASP.NET Core package and
    the ASP.NET Core shared framework, hosted as a background Kestrel
    server in the WPF process. Consequence: deployment needs the ASP.NET
    Core 10 Runtime next to the Desktop Runtime. Hand-rolling Streamable
    HTTP over `HttpListener` to avoid that was rejected: the protocol is
    exactly the "genuinely complex logic" the dependency policy reserves
    SDKs for.
  - **Tool output reuses the existing serializers** (`Serialize` for a
    whole character, `SerializeItem` for slot items), so the AI-facing
    JSON is identical whether it arrives by Export, Quick Copy or MCP.
  - **No auth token, loopback-only bind, opt-in `Mcp.Enabled`.** The app
    runs elevated, so any local process could reach the port; accepted
    because the server is read-only and exposes only gear data.
  - **Claude Desktop connects through `mcp-remote`**, since its config
    file is stdio-only and Custom Connectors can't reach localhost.
    Claude Code connects to the HTTP URL directly.

- **Read-only MCP server, hosted in-app** (MCP-1, 2026-12-12). Lets an
  AI assistant read saved equipment while Diabolical runs, replacing the
  export-and-paste step for assistants that speak MCP. Details in the MCP
  Server section. Implementation notes:
  - `ModelContextProtocol.AspNetCore` 2.4.1 + `FrameworkReference
    Microsoft.AspNetCore.App`. `WebApplication.CreateSlimBuilder`, logging
    providers cleared, started via `Task.Run` from `MainWindow` and
    stopped (bounded, 2-3 s) in `OnClosed`.
  - Stateless is set explicitly even though SDK 2.4 already defaults to
    it (the 2026-07-28 protocol revision dropped sessions).
  - Tool errors throw `McpException`; the SDK prefixes the message with
    "An error occurred invoking '<tool>':" and sets `isError`.
  - `ItemDatabaseService` gained `LoadExistingAsync` (null when missing,
    throws on corruption — the opposite of `LoadAsync`'s on-purpose
    create-fresh behaviour), `SerializeItems`, and `DefaultDataDirectory`.
    The MCP host uses its own `ItemDatabaseService` instance, so the UI's
    `Warning` event is never raised from a Kestrel thread.
  - Added beyond the handoff: Host-header filtering against DNS
    rebinding; `list_characters` reports a corrupted file per entry
    instead of failing the whole list; tool annotations
    `readOnly/idempotent/openWorld=false`.
  - Verified with a non-elevated harness hosting the real
    `McpServerHost` against the real `data/characters`: JSON-RPC
    `initialize`, `tools/list`, all three tools, both error paths, a
    400 for a foreign Host header, connection refused on both LAN
    addresses, and a clean "address already in use" status line. Not yet
    verified then: the elevated app itself and `claude mcp add` / Claude
    Desktop against it (needs a UAC prompt while another instance was
    running). Since confirmed in real use, see the MCP-3 entry.

- **Writable Gear Targets over MCP** (J, 2026-12-13; handoff MCP-2).
  Per-slot upgrade goals the assistant writes and Diabolical stores and
  shows, so "what am I chasing in this slot" lives next to the scanned
  item instead of in one assistant's chat memory (lossy, tied to one
  client, can't be compared against real gear). Decided:
  - **Separate store** (`data/targets/`), never mixed into the equipment
    file, so a write tool can't corrupt scan data. This is the first MCP
    write path; it reverses "no write tools" from MCP-1 only for targets.
  - **Fixed frame, freeform values.** `base` (rarity/uniqueName/itemType/
    ancestral) is the only typed part; J asked for the item type to be
    separate from affixes and other effects, uniques distinguished, and
    tempers given their own place. A typed D4 stat catalog (affix IDs,
    min rolls, drop tables) was rejected: seasonal upkeep, and no code in
    Diabolical acts on it. The frontier assistant reads text fine.
  - **`affixes` mirror the scanned item's shape** for line-by-line
    comparison.
  - **Tools:** `get_targets`, `set_slot_target`, `clear_slot_target`;
    `get_equipment` returns targets inline. `get_slot` is unchanged.
  - **Export includes targets too** (J: "the targets are fairly useless
    if they're not known"), so Export and `get_equipment` stay the
    identical JSON and an assistant without MCP still sees the goals.
    The equipment file itself never holds targets; they're merged in at
    export/serialize time.
  - **Guidance lives in the server**, not in user setup: MCP server
    instructions, detailed tool/parameter descriptions, and an example
    returned when a character has no targets yet. It guides, it doesn't
    enforce.
  - **App UI:** read-only Target panel in item details. Editing in the
    app is a possible later step.
  - Small calls made in the spec (J can overturn): rarity value `Mythic`
    instead of the draft's `MythicUnique`, to match scanned `rarity`;
    multi-item categories hold up to the gear capacity of targets,
    addressed by optional `index`; no `sockets` field.

- **Gear Targets implemented** (MCP-2, 2026-12-13). What the spec left
  open, as built:
  - **One code path for Export and `get_equipment`:**
    `GearTargetService.SerializeWithTargetsAsync` →
    `ItemDatabaseService.Serialize(character, targets)`. A corrupted
    targets file therefore fails both, with a message pointing at
    `data/targets`, rather than quietly returning gear without goals.
    `get_slot` still works in that case.
  - **Replacing is complete, not a merge:** fields left out of
    `set_slot_target` end up empty. The tool description says so.
  - **No gaps:** targets are positional, so an `index` past the end of the
    list is rejected, and clearing one moves later ones down. Both write
    tools return the category's targets after the change.
  - **Strict frame:** unknown field names are rejected by name at every
    level. `updatedAt` is the one exception: accepted and ignored, so a
    target read with `get_targets` can be edited and sent back.
  - **Wrong argument types** fail inside the SDK before the tool runs, and
    it only answers "An error occurred invoking ...". A call-tool filter in
    `McpServerHost` turns that into a message naming the bad field.
  - **Concurrency:** one process-wide lock covers reads and
    read-modify-writes, since the UI and the MCP host have separate
    service instances. Writes go to a temp file, then swap.
  - Caps: 4000 characters per text, 50 affixes/tempers.
  - The Target panel sits beside the item (the dialog is wider, 760), so
    current and wanted can be compared.
  - Verified over real HTTP with the non-elevated harness (copy of real
    data): instructions on connect, schema descriptions, all target tools,
    error paths, and the rendered dialog. Not yet verified then: the
    elevated app itself with Claude Code or Claude Desktop connected. Since
    confirmed in real use, see the MCP-3 entry.

- **Upgrade priority on Gear Targets** (J, 2026-12-13; handoff MCP-3).
  J: "we need an upgrade priority both on the plan and in the UI".
  - **Rank, not High/Medium/Low:** each target gets `priority` (1 = chase
    next) plus optional `priorityReason`. A rank answers "what's my next
    upgrade?" directly. Ranks span the whole character, not one slot.
  - **The app keeps the ranking consistent** (unique, contiguous, shift
    on insert, close gaps on clear) instead of trusting the assistant to
    rewrite every target when one moves. Design-chat call: the server
    instructions alone would leave duplicate or gapped ranks.
  - **`set_target_priority`** added so re-ranking doesn't need the whole
    target resent; `priority` is the one field a `set_slot_target`
    replace keeps when omitted (an exception to "replacing is complete").
  - **`get_targets`/`get_equipment`/Export order categories by best
    rank.** Within a category, targets stay positional so `index` keeps
    meaning the same thing for the write tools. No separate ranked list.
  - **UI (J):** no separate upgrade-plan view. The main window's gear
    list gets a sortable **Priority** column (the best rank among that
    row's category's targets; blank when none) and the item details
    Target panel shows each target's rank and reason. The gear list
    picks up MCP target writes without a restart.
  - **Collapsible status log** (J, same pass): with the Talisman slots
    the gear list ran out of room next to a status log that took half the
    window. The log now collapses to its newest line by default; see UX
    Feedback.

- **Upgrade priority implemented** (MCP-3, 2026-12-13). What the spec
  left open, as built:
  - `GearTargetService` normalizes ranks on every read (in memory) and
    write, so unranked, duplicate or gapped ranks in a file (old or
    hand-edited) always come out as `1..n`.
  - A `set_slot_target` replace keeps the old rank when `priority` is
    omitted but NOT the old `priorityReason`; that empties like any other
    field. `set_target_priority` keeps the reason when omitted.
  - `set_target_priority` without `index` also works in a multi-item
    category that holds just one target; otherwise it asks for one.
  - Live refresh: `GearTargetService.Changed` (character name) → a
    `targetsChanged` callback on `McpServerHost` → dispatcher. The gear
    list's rows live in one collection that is refilled, so a refresh
    keeps the chosen sort.
  - Priority sort keeps blank rows last in both directions. The column
    has a tooltip with the target and its reason.
  - The Target panel lists a category's targets by rank, not by `index`.
  - Log lines for failures tint the collapsed line. The log is ~8 lines
    tall when expanded.
  - Verified with a harness running the real `MainWindow` and MCP server
    on a copy of real data (including a targets file from before ranks).
    **Confirmed in real use** (J, 2026-12-13): with the elevated app and
    Claude connected, reading equipment and writing targets both work.

- **Gear list grouping and sorting** (J, 2026-12-13; handoff UI-1, a
  trial: "worth at least trying out in practice"). Rows sorted
  alphabetically by slot scattered weapons/pants and split the seal from
  the charms. A first proposal (a "By slot" / "By priority" View switch)
  was replaced before approval by independent Group by and Sort
  controls, so grouping never blocks a priority sort: Group by None or
  Target + sort by Priority answers "what's next". One grouping level
  only (~17 rows), session-only state, WPF's built-in collection-view
  grouping. Same pass: sort arrows on headers, and Export buttons no
  longer get pushed out by a long Vision Provider status message.
  As built:
  - `Views/GearListLayout.cs` holds game order, the slot categories and
    every Group by option. An option is a WPF `GroupDescription`; its
    `GearGroup` objects are reused across refills and carry the collapsed
    state, remembered separately per option.
  - The Slot column sorts in game order, not alphabetically (J can
    overturn): otherwise there'd be no way back to the default order.
  - Ties in any sort fall back to the default order.
  - An "Other" group comes last for values outside the known ones (a
    hand-typed slot, rarity `Unknown`); normally never shown.
  - A grouped DataGrid needs `GroupStyle.Panel` =
    `DataGridRowsPresenter`, or all columns collapse to slivers.
  - Export keeps its width; the provider status wraps to two lines, then
    trims, with the full text in a tooltip.
  - Verified with the harness running the real `MainWindow` on a copy of
    real data.

- **Greater Affix false positives fixed** (S16-3, 2026-12-13; prompt and
  parser change in commit `62cde48`, verified afterwards). A real Horadric
  amulet capture had its enchanted line and its Horadric line flagged as
  Greater Affixes next to the one real one.
  - **Bullet list matches the real tooltip:** `enchant-swirl` added, and
    `green-horadric` (from S16-2) replaced by `gold-star`. Only
    `orange-sunburst` is ever a Greater Affix; the others are ruled out by
    name.
  - **Cross-check is now a field:** the model writes `nameSunbursts` (the
    glyph count after the item name) before the affixes, and the checklist
    requires exactly that many GA lines. Extraction-only, ignored by the
    app, like `bullet`.
  - **Parser backstop:** `ExtractionJsonParser` clears `greaterAffix` on
    any "Set count to" line.
  - **Verified on `qwen3-vl:8b-instruct`** with the reference capture
    through the real `OllamaVisionService` at the app's 1280px size: 6
    affixes in order, GA only on "x35% Vulnerable Damage Multiplier", and
    the raw model output was already right without the backstop. ~5.2k
    prompt + ~0.4k output tokens, inside `num_ctx` 8192.
  - **Not airtight:** over 25 crop/size variants of that capture, 23 were
    right (the old prompt: 3). Both misses flagged the enchanted line while
    `nameSunbursts` correctly said 1, so the model doesn't reliably obey
    its own count. It also never answers `enchant-swirl`; it calls that
    icon a grey diamond, which gives the right flag anyway. Describing the
    icons' size and brightness in more detail changed nothing, so it was
    not kept. Only this one tooltip was tested in that run. Two later
    live captures (J, 2026-12-13) were both right: a Horadric Seal with no
    Greater Affix, and an Ancestral Horadric ring with exactly one (the
    sunburst line flagged, the Horadric line and a swirl-bullet line not).
    Items with several Greater Affixes are still unchecked.
- **Quality column shows Greater Affix count** (UI-2, 2026-12-14) — the
  gear list's Quality column reads `Ancestral (2)` for an Ancestral item
  with two Greater Affixes, plain `Ancestral` when it has none, `Normal`
  unchanged. Display only: JSON, MCP output and the Group by/sort Quality
  axis still use the `quality` value. Handoff: `handoffs/ui-2-quality-greater-affix-count.md`.

## Open Decisions (not yet finalized)
- **Targets for a slot with no scanned item** (MCP-3). The gear list
  has rows only for scanned items, so a ranked target for, say, an empty
  seal slot has no row to sort. `get_targets` still shows it to the
  assistant. Add placeholder rows only if this turns out to matter.
- **`sockets` wish field on Gear Targets?** (MCP-2) Currently a wanted
  gem/runeword goes in `notes`; add a field only if socket goals turn out
  to matter.
- **First-run `appsettings.local.json` setup** — manual copy-and-edit of
  `appsettings.example.json` vs. a first-run settings UI. Currently
  manual; revisit if onboarding friction becomes annoying.
- **Set Charm and Seal extraction is unverified against real Season 16
  screenshots** (S16-2). Still open: the exact wording/position of a set
  name on a Charm tooltip, and whether any Seal ever names one set of its
  own (vs. always listing several). A real Seal capture (2026-12-13,
  `handoffs/assets/horadric-seal-tooltip.png`) extracted correctly on a
  fresh scan: four affixes verbatim, no Greater Affixes (the tooltip has
  no sunburst, and the round medallion bullets on its two `<Name>:` lines
  were not flagged), `horadric` true, and `talismanSet` `""`, which is
  what the rule gives a Seal with lines from more than one group
  ("Applied Alchemy", grey, and "Spellbound Steel", green). J (2026-12-13, with the
  Horadric Reroll recipe, whose "does not affect" list shows the round
  medallion as the Seal affix icon): a Seal always has two base affixes
  and two Seal affixes; each Seal affix targets a set, both may target the
  same one, and a "6-slot" Seal's second Seal affix is `+1 Charm Slot`,
  leaving a single set. So a Seal can name one set; the prompt's Seal rule
  ("one set of its own") may need to say so. A real Set Charm capture
  (2026-12-13, Linta of Spellbound Steel) came out right where it
  matters: name, `Set Charm` type, `talismanSet` and both affixes. Two
  rough edges: that tooltip was taller than the screen, so the game cut it
  at a "Scroll Down" prompt, the 5-piece text is incomplete and the
  prompt's own words ended up in the last `specialEffects` entry; and
  `specialEffects` also holds the set roster, the "(5/5)" progress line
  and the "(2) Set:" headers, not only the bonus paragraphs. The
  progress line is live state the schema otherwise leaves out. No change
  decided. The Horadric item part is answered by a real amulet
  capture (`handoffs/assets/s16-3-horadric-amulet-tooltip.png`): the
  Horadric line's bullet is the same gold star as the Imprinted line
  below it, only the set name is green, and extraction of `horadric`,
  `talismanSet` and the set-count line works (see the S16-3 Decisions Log
  entry). A Horadric boots capture (2026-12-13) shows the
  weapon/armor Horadric line is a dimmed gold-star `Applied Alchemy:
  <effect>` line. Confirmed by J (2026-12-13): "Applied Alchemy" is a set name,
  dimmed because J's Talisman doesn't have that set active. So these boots'
  `talismanSet` should be "Applied Alchemy"; it came out `""` in the
  boots scans. The
  prompt describes only the jewelry form (green set name); the boots also
  carry an `Imprinted:` line with the same gold star right below it.
  The model sometimes leaves that Imprinted line in `affixes` (2 of 3
  scans of one pair of boots). J chose not to add a parser backstop
  (2026-12-13): ordinary run-to-run inconsistency of the local model,
  not worth code. Revisit if it keeps happening.
- **Flag a Greater Affix count mismatch in the app?** (S16-3) The parser
  could compare `nameSunbursts` with the number of GA lines and have the
  Review dialog warn when they differ. That would have caught both
  remaining misses. Not built; worth it if wrong flags keep showing up.
  Caveat: J runs YOLO Mode, which skips the Review dialog, so a warning
  there would never be seen; it would also have to go in the status log.

## Notes for Claude Code
- This doc reflects design decisions made in a separate planning chat.
  Implementation happens here in VS Code via Claude Code.
- Favor small, incremental commits per component rather than one large
  initial commit.
- **Handoffs from the design chat arrive as design-intent, not code.** They
  describe the goal, the component, and any hard constraints (e.g. "must
  use System.Text.Json") — implementation approach, file layout details,
  and function signatures are Claude Code's call to make.
- If a handoff seems ambiguous or underspecified in a way that affects
  architecture (not just implementation detail), it's fine to make a
  reasonable call and note the assumption — but flag anything that
  contradicts or extends this spec so it can be reconciled back into
  CLAUDE.md.
- Keep this file in sync: if implementation surfaces a decision that
  should update CLAUDE.md (e.g. resolving something in "Open Decisions"),
  update it as part of that work rather than letting the two drift apart.