# S16-3 — Fix Horadric / Talisman set detection on real scans

## Goal
S16-2 shipped, but the first real Horadric item J scanned still comes back
as a plain Legendary. Make Horadric items and their Talisman set land in
the stored JSON reliably with the primary provider (local Ollama,
`qwen3-vl:8b-instruct`), using the real tooltip below as the test case.

Reference capture: `handoffs/assets/s16-3-horadric-amulet-tooltip.png`
(Unbending Choker of Channeling, character Huisuli, slot amulet).

## What the tooltip shows vs. what was stored

| Tooltip | Stored |
|---|---|
| Type line "Ancestral Horadric Legendary Amulet" (wraps onto two lines: "...Legendary" / "Amulet") | `itemType` "Ancestral Legendary Amulet", `horadric: false` |
| `+1 Set count to Spellbound Steel.` (gold star bullet, set name in green text) | line missing from `affixes`, `talismanSet` "" |
| `x16% All Damage Multiplier [12 - 20]%` (circular-arrow enchant icon) | missing; a `x27% Critical Strike Damage Multiplier [26 - 50]%` line in its place |
| `Imprinted: While channeling...` | stored without the prefix (expected, parser strips it) |

The Item Details view is fine: S16-2 task 3 was done. Horadric shows on
the combined flags line ("Modifiable · Horadric"), so a non-Horadric item
just shows "Modifiable", which reads like an empty row. See task 5.

## Root causes
1. **The prompt describes the Horadric line wrongly.** S16-2 was written
   before a real capture existed and tells the model to look for a
   distinct *green icon*. On the real tooltip the bullet is the **same
   gold star the Imprinted legendary-power line uses**; only the set name
   text is green. The line sits directly above the Imprinted line. So the
   model sees two gold-star lines, treats them as the special-effect
   block, and drops the one that isn't a paragraph. The `green-horadric`
   bullet value can never match.
2. **The type line was normalized, not read verbatim.** Every example in
   the prompt has an unwrapped "Ancestral Legendary X" type line, and the
   real one wraps across two lines with "Horadric" in the middle. The
   model fell back to the familiar pattern. With `horadric` keyed only off
   that word, one misread kills the whole feature.
3. **The enchant (reroll) icon isn't in the bullet list.** The prompt
   knows grey diamond, blue square, orange sunburst and green. The
   circular-arrow enchant icon has no category, which plausibly explains
   the `x16%` line going missing. The `x27% Critical Strike` line may be a
   hallucination or a stale record from before J enchanted that affix; a
   rescan settles it (J has been asked to rescan).

Not the cause: the running app is a post-S16-2 build (it serves the
newer MCP tools), so this isn't just an old record from before the prompt
change. The 1280px downscale only shrinks this tooltip by about 10%, and
the text stays readable, so it's a secondary suspect at most (task 4).

## Tasks
1. **Correct the Horadric guidance in the extraction prompt** from the
   real capture: gold star bullet shared with the Imprinted line, green
   set-name text, position right above the legendary power, jewelry text
   "+1 Set count to <Set>." Identify it by text and position, not by
   icon color. Replace the `green-horadric` bullet value with whatever
   fits (e.g. a gold-star value plus "a gold-star line that is a short
   stat line, not a paragraph, stays in affixes"). Rework the Horadric
   example to match the real layout, including a type line wrapped over
   two lines. Keep it fictional (example-anchoring rule in CLAUDE.md).
2. **Type line read verbatim:** say explicitly that the type line can
   wrap onto a second line and must be read word by word, and add a
   pre-output checklist item for "does the type line contain Horadric".
3. **Deterministic safety net in `ExtractionJsonParser`**, same spirit as
   the Imprinted-prefix fix: weaker models ignore prompt rules, so don't
   trust them for this.
   - `itemType` contains "Horadric" -> `horadric = true`.
   - A line matching "Set count to <Name>" (case-insensitive, trailing
     period trimmed) found in `affixes` or `specialEffects` -> make sure
     it's in `affixes` (move it if the model put it in specialEffects),
     fill `talismanSet` from it if empty, and set `horadric = true`.
     Assumption to note in CLAUDE.md: only Horadric jewelry carries a
     "Set count to" line, so it's a safe Horadric signal even when the
     type line was misread.
   - Unit tests for both, plus one with the line dumped in specialEffects.
4. **Bullet list gains the enchant icon** (circular arrows = an affix
   rerolled at the Occultist; a normal affix, never a Greater Affix).
   Optional, only if task 1–3 still leave misses: A/B the Ollama path
   with a larger `MaxLongEdge` (e.g. 1600–1920) on the reference capture.
   J's GPU has plenty of VRAM, so cost is only latency.
5. **Item Details flags line**: give it a label (e.g. "Flags") or split
   it into labeled rows, so "Modifiable" alone doesn't look like an empty
   field. Small polish, Claude Code's call on the shape.

## Verify
Run the reference capture through the real Ollama request (as in the
earlier S16 verification). Expected: `itemType` "Ancestral Horadric
Legendary Amulet", `horadric: true`, `talismanSet` "Spellbound Steel",
6 affixes in tooltip order with the set line 6th and only `x35%
Vulnerable Damage Multiplier` as a Greater Affix, one special effect.
Report the actual output in the commit/CLAUDE.md entry, and update the
Open Decisions Horadric entry (the icon question is now answered).
