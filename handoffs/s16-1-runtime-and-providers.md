# Handoff S16-1: Runtime and vision provider refresh

Read CLAUDE.md first, especially the "Season 16 refresh" entry in the
Decisions Log. This handoff covers the non-game half of that entry.

## Goal
Get the app building and talking to its vision providers again after
sitting idle since July 2026. No behaviour or schema changes.

## Tasks
1. **Retarget to .NET 10 (LTS).** .NET 8 left support on 2026-11-10.
   Move the app and test project to the .NET 10 Windows target, and bump
   the NuGet packages (System.Drawing.Common, xUnit, test SDK, coverlet)
   to current versions that support it. Make sure the publish command in
   CLAUDE.md's Deployment section still works as written.
2. **Make the Gemini model configurable.** It's currently hardcoded to
   `gemini-2.5-flash`, which returns 404 for new API keys. Add a `Model`
   setting to the Gemini config block, matching how Grok/Mistral/Ollama
   already do it, and default it to a current Gemini Flash model. Check
   Google's Gemini API models/deprecations page for the current
   recommended Flash tag rather than guessing.
3. **Bump Grok's default model.** `grok-2-vision-1212` is no longer in
   xAI's model list. Pick a current Grok model that accepts image input
   (check xAI's docs or `GET /v1/models`), and confirm the request shape
   still works.
4. **Sanity-check Mistral and Ollama defaults.** `mistral-small-latest`
   should still accept images; confirm. Leave the Ollama model tag alone
   unless J says otherwise (it's an open decision in CLAUDE.md).
5. Update `appsettings.example.json` to match all of the above.

## Constraints
- Direct REST via HttpClient, no SDKs (unchanged).
- Existing users' `appsettings.local.json` files must keep working: a
  missing `Gemini.Model` falls back to the default.
- Keep CLAUDE.md in sync if anything here turns out differently.
