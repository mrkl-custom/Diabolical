# Handoff S16-2: Horadric items and Talisman set tracking

Read CLAUDE.md first: the `horadric` and `talismanSet` field notes in the
JSON Schema section, and the "Season 16 refresh" Decisions Log entry.
Do S16-1 first so the app builds and can reach a provider.

## Goal
Capture two pieces of Season 16 item data explicitly so the exported
JSON tells an AI assistant which items are Horadric and which Talisman
set each item belongs to or feeds.

## Background (what the tooltips look like)
- **Horadric items** (new in Season 16, seasonal for now): the type line
  includes the word "Horadric", e.g. "Ancestral Horadric Legendary Helm".
  Each has exactly one green Horadric line, positioned just above the
  Legendary power. On jewelry it reads like "+1 Set count to <Set Name>".
  On weapons/armor it's a set-specific bonus that shows dimmed until that
  set's 2-piece bonus is active.
- **Charms** belong to a named Talisman set and show set-bonus text
  (2-/4-/5-piece effects). Seals can carry "Charm Set Bonus" affixes.
- Rarity is still the literal rarity word ("Legendary"); "Horadric" must
  not confuse rarity or quality parsing.

## Tasks
1. Add `horadric` (bool, default false) and `talismanSet` (string, default
   empty) to the stored item model and to the vision extraction model,
   following the field notes in CLAUDE.md. Older character files without
   these fields must still load.
2. Update the extraction prompt so the vision model:
   - sets `horadric` only when "Horadric" literally appears in the type
     line, and keeps the green Horadric line in `affixes` in tooltip order
     (never in `specialEffects`, never dropped, even when dimmed);
   - fills `talismanSet` with the set name verbatim (from a Charm's own
     set, or from the set a Horadric line names), else empty string;
   - puts a Charm's set-bonus paragraphs in `specialEffects`.
   Add a worked example for a Horadric item and one for a set Charm.
3. Show and allow editing of both fields in the Review/Edit dialog, and
   show them in the item details view.
4. Make sure Quick Copy's clipboard JSON and the export include the new
   fields (they should, if they serialize the model).
5. Tests: deserialization of an old character file without the fields,
   round-trip with the fields set, and parser handling of the new
   extraction fields.

## Verification
Verify prompt changes against the local Ollama model first (the primary
provider, `qwen3-vl:8b` by default). Cloud providers are optional checks.

## Open points to verify with real screenshots
- Exact wording/position of the set name on a Charm tooltip, and whether
  a Seal ever names a single set of its own (if a Seal only lists bonuses
  for several sets, leave `talismanSet` empty for Seals).
- Flag back anything that contradicts CLAUDE.md so it can be reconciled.
