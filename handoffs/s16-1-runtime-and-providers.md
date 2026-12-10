# Handoff S16-1: Runtime and vision provider refresh

Read CLAUDE.md first, especially the "Season 16 refresh" entry in the
Decisions Log. This handoff covers the non-game half of that entry.

## Goal
Get the app building and talking to its vision providers again after
sitting idle since July 2026. No behaviour or schema changes.

Ollama (local) is the primary provider; Gemini/Grok/Mistral are
secondary. Verify everything end to end through Ollama first.

## Tasks
1. **Retarget to .NET 10 (LTS).** .NET 8 left support on 2026-11-10.
   Move the app and test project to the .NET 10 Windows target, and bump
   the NuGet packages (System.Drawing.Common, xUnit, test SDK, coverlet)
   to current versions that support it. Make sure the publish command in
   CLAUDE.md's Deployment section still works as written.
2. **Verify the Ollama path end to end** (primary). Default stays
   `qwen3-vl:8b` (see CLAUDE.md). Make sure the app works against a
   current Ollama release and that the model tag is fully config-driven,
   so J can A/B `qwen3.5:9b` or drop to `qwen3-vl:4b` with no code change.
   If `qwen3.5:9b` needs anything different on the request side (e.g.
   thinking output to suppress), note it rather than special-casing.
3. **Make the Gemini model configurable** (secondary provider). It's currently hardcoded to
   `gemini-2.5-flash`, which returns 404 for new API keys. Add a `Model`
   setting to the Gemini config block, matching how Grok/Mistral/Ollama
   already do it, and default it to a current Gemini Flash model. Check
   Google's Gemini API models/deprecations page for the current
   recommended Flash tag rather than guessing.
4. **Bump Grok's default model** (secondary provider). `grok-2-vision-1212` is no longer in
   xAI's model list. Pick a current Grok model that accepts image input
   (check xAI's docs or `GET /v1/models`), and confirm the request shape
   still works.
5. **Sanity-check Mistral's default.** `mistral-small-latest` should
   still accept images; confirm. Low priority.
6. Update `appsettings.example.json` to match all of the above.

## Constraints
- Direct REST via HttpClient, no SDKs (unchanged).
- Existing users' `appsettings.local.json` files must keep working: a
  missing `Gemini.Model` falls back to the default.
- Keep CLAUDE.md in sync if anything here turns out differently.
