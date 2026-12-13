# Handoff UI-1: Group and sort the gear list

Read CLAUDE.md first: UX Feedback ("Gear list grouping and sorting") and
the "Gear list grouping and sorting" Decisions Log entry. MCP-3
(`handoffs/mcp-3-target-priority.md`, implemented) added the Priority
column and the collapsible status log this builds on. Don't change MCP-3
behaviour.

J calls this a trial ("worth at least trying out in practice"), so keep
it simple and easy to rework.

## Goal
Make a slot, or the next upgrade, easy to find in the main window's gear
list. Today rows sort alphabetically by slot, so weapons and pants are
"somewhere" in the list and the seal sits apart from the charms. Grouping
and sorting become two independent controls, the way BI tools do it.

## Scope
1. **Group by** — a small dropdown above the list. Options:
   - **None** — a flat list.
   - **Slot category** (default) — **Armor** (helm, chest, gloves, pants,
     boots), **Weapons** (weapon), **Jewelry** (amulet, ring),
     **Talisman** (seal, charm).
   - **Rarity** — Mythic, Unique, Legendary, Rare, Magic, Common.
   - **Quality** — Ancestral, Normal.
   - **Target** — **Ranked** (the row's category has at least one target,
     i.e. Priority isn't blank), then **No target**.

   One level only, no nested groups. Each group gets a collapsible header
   with the group name and its row count. Groups always appear in the
   fixed order listed above, whatever the sort; empty groups aren't
   shown.
2. **Sort** — clicking a column header sorts rows *within* each group
   (or the whole list when Group by is None). It does not reorder the
   groups. The default sort, before any header click, is game order:
   helm, chest, gloves, pants, boots, weapon, amulet, ring, seal, charm;
   items inside a category keep their stored order. The Priority
   column's existing behaviour stays (blank rows last in both
   directions).
3. **Sort arrows** — the sorted column's header shows an up/down arrow
   for its direction, and it's readable on the dark theme.
4. **Export buttons always visible** — a long Vision Provider status
   message (e.g. an error) must not push the Export buttons out of the
   window or shrink them away. The status text should trim or wrap
   instead, with the full text still reachable (a tooltip is enough).

Persistence: the Group by choice, the sort and which groups are
collapsed last for the session only (no setting), and survive list
reloads within it: a save, a removal, an MCP target write, switching
character.

Suggested usage J was given: "pick Group by None and sort by Priority,
or group by Target and sort by Priority" for the "what's my next
upgrade" view.

## Out of scope
A persisted setting, nested grouping, custom/drag ordering, a separate
upgrade-plan view, placeholder rows for targets with no scanned item
(still an Open Decision).

## Constraints
- No new dependencies. WPF's built-in grouping/sorting on the list's
  collection view is expected to cover it.
- Keep the slot → category mapping, game order and group orders in one
  place (not scattered through XAML and code-behind), testable outside
  WPF like `EquipmentRow`.
- Tests: the slot → category mapping and game order, group order for
  every Group by option (including Target: Ranked before No target), and
  default within-group order.

## Verification
- `dotnet test` passes.
- With J's character (weapons, seal, charms, some targets): the default
  shows Armor, Weapons, Jewelry, Talisman in game order with counts;
  each Group by option shows its groups in the fixed order; a header
  click sorts inside groups and shows an arrow; groups collapse and stay
  collapsed across an MCP target write; Group by None + sort by Priority
  puts #1 at the top.
- Force a long provider status (e.g. stop Ollama, Recheck): the Export
  buttons stay fully visible at the default window size.

Update CLAUDE.md (UX Feedback, Decisions Log) with anything the
implementation changes or surfaces, and flag back anything that
contradicts the spec.
