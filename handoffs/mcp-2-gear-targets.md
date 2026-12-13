# Handoff MCP-2: Writable Gear Targets over MCP

Read CLAUDE.md first: the new **Gear Targets** section (schema + field
notes), the updated **MCP Server** section, Core Flow step 8, the
`.gitignore` list, the "Writable Gear Targets over MCP" Decisions Log
entry, and the new Open Decision. MCP-1 (`handoffs/mcp-1-read-only-server.md`)
is the base this extends.

## Goal
Let the AI assistant keep a per-slot "next upgrade target" for each
character (base item, wanted affixes/GAs, tempers, masterwork, power,
likely source, notes) inside Diabolical, so any assistant can see
current gear and the goal side by side in one call instead of relying
on its own chat memory. The assistant writes targets; the app stores and
shows them. Scanned gear stays read-only over MCP.

## Scope
1. **Targets store.** One JSON file per character under
   `data/targets/`, schema exactly as in CLAUDE.md. Separate from
   `data/characters/` on purpose (scan data can't be corrupted by a
   write; `ListCharacterNames()` must not pick target files up). Add
   `data/targets/.gitkeep` and `data/targets/*.json` to `.gitignore`.
   - Only for characters that already have an equipment file; resolve
     names the same way the read tools do (case-insensitive, against
     `ListCharacterNames()`, no path from raw input).
   - Writes must be safe: atomic replace (write temp, then swap) and
     serialized, since stateless MCP calls can arrive concurrently.
   - A missing targets file means "no targets"; a corrupted one is an
     error, never silently reset.
   - The app sets `updatedAt` / `lastUpdated`; the caller never does.
   - Per-category cap = the gear capacity from
     `ItemDatabaseService.CategoryCapacities`.
   - A sanity cap on string lengths/list sizes is fine (generous; this is
     a guard against runaway writes, not validation).
2. **Three new MCP tools**, in the existing tools class:
   - `get_targets(character)` — the character's targets. When there are
     none, include a short `example` target in the answer (use a
     generic, obviously-illustrative item, not one of J's) so the first
     write comes out right.
   - `set_slot_target(character, slot, target, index?)` — create or
     replace one target. `index` is 0-based within the category. Omitted:
     single-item categories replace their one target; multi-item ones
     append if there's room, otherwise error asking for an `index`.
     Strict on the frame (known slot, `rarity` from the enum, known field
     names), lenient on values (free text, empty strings fine).
   - `clear_slot_target(character, slot, index?)` — remove one target, or
     the whole category when `index` is omitted.
   Annotate the write tools honestly (not read-only, destructive since
   they overwrite/delete, closed-world). Status line per call naming
   character and slot.
3. **`get_equipment` and Export both include targets** as a top-level
   `targets` object next to `equipment` (`{}` when none), and stay the
   identical JSON as each other (one code path builds it). Targets are
   merged in at serialize time; the equipment file never holds them.
   `get_slot` stays exactly as it is.
4. **Guidance for the assistant, built into the server** (this is the
   part that makes the feature work without J setting anything up):
   - **MCP server instructions** sent on connect. Intent, roughly: "Diabolical
     holds Diablo 4 gear scanned from the user's game (read-only) and
     per-slot upgrade targets that you maintain. Targets are your own
     planning notes for this user. Read a slot's target before suggesting
     upgrades for it; when you and the user settle on a new goal for a
     slot, save it with set_slot_target; clear it when the goal is met or
     dropped. Compare targets against get_equipment's scanned items line
     by line." Keep it short.
   - **Tool and parameter descriptions** that document every field as in
     CLAUDE.md's field notes: what each rarity value means; `itemType`
     generic except weapon types; affix text as the tooltip words it,
     without roll numbers unless a minimum roll matters; `greaterAffix`
     means "want as GA"; tempers in their own list; `power` empty for
     Unique/Mythic; `source`/`notes` free text; sockets wishes go in
     `notes`; for multi-item slots, say which piece in `itemType`/`notes`.
   - The `example` from item 2.
5. **App UI:** a read-only **Target** panel in `ItemDetailsDialog`,
   showing the target(s) for that item's category (all of them for
   multi-item categories), or a quiet "No target set" line. Read the file
   when the dialog opens. No editing, no new main-window controls.

## Out of scope
Writing scanned gear over MCP, editing targets in the app, a `sockets`
field on targets, validation against
D4 game data, target history/versioning, search.

## Constraints
- No new dependencies. Same SDK, same host, same loopback-only binding.
- Tool logic stays testable without Kestrel. Unit tests against a temp
  data directory: set/get/clear round trip, replace vs. append vs. full
  multi-item category, bad slot, bad rarity, bad index, unknown
  character, corrupted targets file, `get_equipment` and Export with and
  without targets (and identical to each other), the empty-character `example`, and that no write ever changes
  a file in `data/characters/`.

## Verification
- `dotnet test` passes.
- With the app running, from Claude Code (`claude mcp add` per CLAUDE.md):
  confirm the server instructions arrive, ask the assistant to plan an
  amulet upgrade and save it as a target, then check `get_equipment`
  shows it inline, Export (clipboard and file) carries it, and the item
  details Target panel shows it.
- Sanity-check the shape against the worked example in CLAUDE.md's
  Gear Targets section (J's BiS amulet: Blood-Mad Idol, Ancestral Mythic,
  GA on all four affixes, Damage Over Time temper, max masterwork). Don't
  reuse it as the `example` returned by `get_targets`.

Update CLAUDE.md (Decisions Log, Project Structure, MCP Server, README
connection notes) with anything implementation changes or surfaces, and
flag back anything that contradicts the spec.
