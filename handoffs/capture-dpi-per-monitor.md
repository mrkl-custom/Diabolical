# Handoff: Per-monitor DPI-correct capture overlay

Read CLAUDE.md first: Core Flow step 1 (drag-select capture) and the
"Capture is per-monitor DPI aware" Decisions Log entry. Independent of the
S16 handoffs; can be done in any order.

## Problem
On J's new 5120x2160 ultrawide the drag-select capture area doesn't line up
with what was selected (the overlay and/or the captured crop is mis-scaled).

## Diagnosis (from the code)
- `app.manifest` declares no DPI awareness, so WPF runs the process as
  **system-DPI aware**: one DPI for the whole process, fixed at the DPI
  Windows had when J signed in.
- `SelectionOverlayWindow` sizes itself from `SystemParameters.VirtualScreen*`
  (DIPs at that single system DPI) and converts the selection to pixels with
  the one `TransformToDevice` scale, then hands the result to GDI
  `CopyFromScreen`, which works in physical pixels.
- That holds only when every monitor uses the same scale as the system DPI.
  It breaks when (a) a high-res monitor at e.g. 150% sits beside one at a
  different scale, or (b) the new display's scale differs from the scale at
  sign-in (Windows then bitmap-stretches the app and virtualizes its
  coordinates). Either way the DIP-to-pixel math uses the wrong factor, so
  the overlay misses part of the screen and the crop drifts in size and
  offset, worse toward the bottom-right.
- The existing `ToDeviceRect` unit tests pass because they test the math
  with a single, known scale; the bug is in which scale gets applied.

## Goal
Selecting a region captures exactly those physical pixels, on any monitor,
at any Windows scaling %, in mixed-DPI multi-monitor setups, and after a
scale change without signing out.

## Tasks
1. Make the app **Per-Monitor V2 DPI aware** (declared in the manifest,
   alongside the existing `requireAdministrator`).
2. Make the overlay cover every monitor's full physical area. A single WPF
   window spanning monitors of different DPI is unreliable under PMv2; one
   overlay per monitor (or another approach that holds up) is Claude Code's
   call.
3. Derive the selection rectangle in **physical screen pixels** directly,
   rather than converting DIPs with one process-wide scale. A selection is
   within one monitor in practice; spanning monitors needn't be supported.
4. Keep the existing behaviors: no focus stealing (WS_EX_NOACTIVATE),
   right-click cancels, both capture flows share the overlay, the
   reentrancy guard still releases correctly when one of several overlays
   completes or cancels (the others must close too).
5. Update or replace the `ToDeviceRect` tests to cover per-monitor scale
   and a monitor at a non-zero / negative virtual-screen origin.

## Verification
Manual on J's machine: capture a tooltip on the 5120x2160 display at its
current scaling, and (if a second monitor is attached) on that one too.
The saved/sent PNG should match the dragged box exactly. Quick Copy uses
the same overlay, so one check covers both.

## Out of scope
D4 exclusive fullscreen capture (borderless windowed is assumed, as today).
