# S16-3 — Stop false Greater Affix flags on enchanted and Horadric lines

## Goal
Horadric detection works (J's rescan of a real Horadric amulet got
`horadric`, `talismanSet`, the set-count line and every affix right; the
first failure was a stale pre-S16-2 record). One bug is left: Greater
Affix flags. Make `greaterAffix` come only from the real Greater Affix
glyph, verified first against local Ollama (`qwen3-vl:8b-instruct`).

Reference capture: `handoffs/assets/s16-3-horadric-amulet-tooltip.png`
(Unbending Choker of Channeling).

## What went wrong
The rescan flagged three lines as Greater Affixes; only one is:

| Line | Bullet on the tooltip | Stored GA | Correct |
|---|---|---|---|
| x16% All Damage Multiplier [12 - 20]% | circular-arrow enchant (reroll) icon | true | false |
| x35% Vulnerable Damage Multiplier | orange sunburst | true | true |
| +1 Set count to Spellbound Steel. | gold star (same as the Imprinted line below it) | true | false |

The item name shows one sunburst, so the prompt's cross-check rule
(glyph count after the name = number of GA lines) should have caught
this, and the model ignored it.

Likely causes, both in the extraction prompt:
1. **The enchant icon has no bullet category.** The prompt only knows
   grey diamond, blue square, orange sunburst and "green-horadric", so
   the model files the unfamiliar swirl under the nearest special-looking
   one, the sunburst.
2. **The S16-2 Horadric guidance describes the wrong icon.** It says the
   Horadric line has a distinct green icon. The real bullet is the gold
   star the Imprinted legendary-power line uses; only the set name text
   is green. A gold star next to orange-ish text reads as "sunburst" to a
   weak model.

## Tasks
1. **Tighten the GA rule in the prompt:** `greaterAffix` is true only for
   the orange sunburst glyph, the same one repeated after the item name.
   Every other bullet is never a GA, and say so by name: the enchant /
   reroll swirl, the tempered icon, the gold star, a Horadric line.
2. **Fix the bullet list** to match the real tooltip: add the enchant
   swirl (a normal affix rerolled at the Occultist), and replace
   "green-horadric" with the real description (gold star bullet, green
   set-name text, sits right above the legendary power). The `bullet`
   field stays extraction-only, as before.
3. **Make the cross-check harder to skip:** e.g. move it into the
   pre-output checklist with the count written out ("count the sunbursts
   after the name: N; GA lines must be exactly N"). Claude Code's call on
   wording.
4. Optional, cheap and certain: in `ExtractionJsonParser`, force
   `greaterAffix = false` on a "Set count to" line, next to the existing
   Imprinted-prefix fix. A Horadric line can't be a Greater Affix.
5. Keep the prompt's examples fictional (example-anchoring rule in
   CLAUDE.md) and the token budget well under `num_ctx` 8192.

## Verify
Run the reference capture through the real Ollama request. Expected: 6
affixes in tooltip order, `greaterAffix: true` only on "x35% Vulnerable
Damage Multiplier"; everything else unchanged from J's rescan. Add a
short Decisions Log entry to CLAUDE.md with the result, and update the
Horadric Open Decisions entry (the icon question is answered by this
capture).
