# Handoff MCP-3: Upgrade priority on Gear Targets

Read CLAUDE.md first: the Gear Targets section (new `priority` and
`priorityReason` field notes and the updated example), the MCP Server
section (seven tools now, `get_targets` ordering, server instructions),
the "Upgrade priority on Gear Targets" Decisions Log entry, and the new
Open Decision about targets for empty slots. MCP-2
(`handoffs/mcp-2-gear-targets.md`) is the base this extends.

## Goal
Gear Targets say what to chase per slot, but not in which order. Add an
upgrade rank so both the assistant and J can answer "what's my next
upgrade?" at a glance: over MCP, and in the app's main gear list.

## Scope
1. **Schema.** Each target gets `priority` (int, 1 = chase next, ranked
   across all of the character's targets) and `priorityReason` (free
   text, `""` when unused). Older targets files without the fields still
   load: unranked targets get ranks after the ranked ones, in file order,
   and are saved that way on the next write. Reading never rewrites the
   file.
2. **The app owns ranking consistency.** After every write the ranks are
   unique and contiguous `1..n`:
   - `set_slot_target` with a `priority`: the target takes that rank and
     the ones at or below it move down one. A rank past the end lands
     last. Without one: a replaced target keeps its rank, a new one goes
     last. (`priority` is the only field a replace keeps when omitted;
     update the tool description that says replacing is complete.)
   - `clear_slot_target` closes the gap(s).
   - New tool **`set_target_priority(character, slot, priority, index?,
     priorityReason?)`**: move one existing target to a rank without
     resending it. `index` works like `clear_slot_target`'s (optional for
     single-item slots). Omitted `priorityReason` keeps the current one.
     Status line like the other write tools.
   - Bad `priority` (< 1, wrong type) is a tool error that says what's
     allowed.
3. **Read order.** `get_targets`, `get_equipment` and Export order the
   `targets` categories by their best rank (category holding #1 first).
   Inside a category keep positional order, so `index` means the same
   thing to every tool. Export and `get_equipment` stay one code path and
   identical. The write tools' "targets after the change" answer should
   make the new ranks visible.
4. **Guidance for the assistant.** Extend the server instructions with
   one or two sentences, roughly: "Each target has a priority rank across
   the whole character; 1 is the user's next upgrade. When you add a
   target or one is met, place it in the ranking deliberately and give a
   short priorityReason. Use set_target_priority to re-rank." Document
   both fields in the tool/parameter descriptions, and give the
   `get_targets` `example` a priority and reason.
5. **UI.**
   - **Main window gear list:** a **Priority** column, sortable by clicking
     its header like a normal DataGrid column. Value per row: the best
     (lowest) rank among the targets in that row's category, blank when
     the category has none. Targets aren't paired to items, so every row
     of a multi-item category shows the same value. Sorting ascending
     puts #1 at the top; blank rows go after ranked ones in both
     directions if that's cheap, otherwise at least ascending. A cell
     tooltip with the target's reason (and `uniqueName`/`itemType`) is a
     nice extra.
   - The column has to stay current: reload targets with the gear list,
     and refresh it when an MCP target write lands for the character
     being shown (the MCP host already marshals status lines to the UI;
     the same route works).
   - **Item details Target panel:** show each target's rank as a small
     badge ("#1") with the reason under it.
   - J explicitly does NOT want a separate upgrade-plan view.

## Out of scope
Editing priority in the app, priority for scanned items themselves,
placeholder rows for slots that have a target but no scanned item (see
Open Decisions), per-slot rankings, High/Medium/Low labels.

## Constraints
- No new dependencies. Same store, lock and atomic write as MCP-2.
- Unit tests (temp data dir): insert at rank shifts others, rank past
  the end lands last, replace keeps rank when omitted, clear closes
  gaps, `set_target_priority` up/down/same rank, multi-item category
  ranks, legacy file without priorities loads ranked and isn't rewritten
  by a read, category ordering in `get_targets` and Export (still
  identical to `get_equipment`), bad priority errors, and still no write
  touching `data/characters/`. The grid's "best rank per category" value
  should be testable outside WPF.

## Verification
- `dotnet test` passes.
- With the app running and Claude Code connected: ask the assistant to
  rank the existing targets and add one more at #1. Check the ranks shift,
  the Priority column updates without a restart and sorts both ways, and
  the Target panel shows rank and reason.

Update CLAUDE.md (Decisions Log, MCP Server, README's upgrade-targets
notes) with anything implementation changes or surfaces, and flag back
anything that contradicts the spec.
