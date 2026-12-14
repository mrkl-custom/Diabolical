# Handoff UI-2: Show Greater Affix count in the Quality column

Read CLAUDE.md first: UX Feedback ("Gear list grouping and sorting") and
the UI-1 handoff (`handoffs/ui-1-gear-list-grouping.md`, implemented).
Don't change UI-1 behaviour beyond what is below.

## Goal
In the main window's gear list, the Quality column shows the number of
Greater Affixes on an Ancestral item in parentheses after the quality,
e.g. `Ancestral (2)`. An Ancestral item with no Greater Affixes shows
plain `Ancestral`, with no parentheses and no `(0)`. `Normal` is
unchanged.

## Constraints
- Display only. The stored JSON, the `quality` enum, the MCP tool output
  and the extraction prompt/parser are untouched. The count is derived
  from the item's affixes where `greaterAffix` is true (every affix list
  the item carries: implicit, rolled, tempered, as the existing
  Greater Affix handling counts them).
- Group by Quality and sorting the Quality column keep working off the
  `quality` value, not the display text: group headers stay
  `Ancestral` / `Normal`, and the sort doesn't become alphabetical on
  "Ancestral (2)". Within the Quality sort, a higher Greater Affix count
  ordering is optional; use judgment, keep it simple.
- Talisman items and any other row that shows Quality follow the same
  rule if they carry `greaterAffix` data.
- Add a test for the three cases: Ancestral with count, Ancestral
  without, Normal.
