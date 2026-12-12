# Handoff MCP-1: Read-only MCP server, hosted in-app

Read CLAUDE.md first: the new **MCP Server** section, Core Flow step 8,
the `Mcp` config bullet under Config & Secrets, the Deployment note on the
ASP.NET Core runtime, and the "Read-only MCP server, hosted in-app"
Decisions Log entry.

## Goal
Let an AI assistant (Claude Code, Claude Desktop) read the saved
character equipment directly while Diabolical is running, instead of the
user exporting and pasting JSON. Read-only, equipment only, three tools.

## Scope
1. **Host an MCP server inside the running app** using the official MCP
   C# SDK's ASP.NET Core package, Streamable HTTP transport, stateless
   mode. It runs on a background Kestrel host alongside WPF: never on or
   blocking the UI thread, never touching WPF objects. Start it on app
   startup when `Mcp.Enabled` is true, shut it down cleanly on exit.
2. **Bind to `127.0.0.1` only**, on `Mcp.Port` (default `47474`), endpoint
   path `/mcp`. No bind-address setting and no auth.
3. **Expose exactly three tools**, with descriptions written for an AI
   caller (say what each returns and that it's Diablo 4 gear data):
   - `list_characters`: name, class and `lastUpdated` for every saved
     character.
   - `get_equipment(character)`: the whole character, every category
     including `seal` and `charm`, in the same JSON as Export.
   - `get_slot(character, slot)`: one category in full, items in the
     same slot-inlined shape as Quick Copy / the item details "Copy
     JSON". Multi-item categories (`ring`, `weapon`, `charm`) return all
     their items.
   Reuse `ItemDatabaseService` for reading and its existing serializers
   for output, so the AI-facing contract can't drift between Export,
   Quick Copy and MCP.
4. **Errors are useful to the assistant:** an unknown character lists the
   known ones; an unknown or empty slot lists the slots that have items; a
   corrupted file is an error. Never create or return an empty character
   for a name that doesn't exist (the capture flow's `LoadAsync` does
   that on purpose, the MCP path must not).
5. **Config:** add the `Mcp` block (`Enabled` default `false`, `Port`
   default `47474`) to `AppSettings` and `appsettings.example.json`. An
   older `appsettings.local.json` without the block must still load. Also
   turn it on in J's own local configs (dev checkout and the deployed run
   folder), as was done for the Ollama model switch.
6. **Visibility:** a status-list line when the server starts (with its
   URL), when it fails to start (e.g. port in use; the rest of the app
   keeps working), and one line per tool call. No new UI controls.

## Out of scope
Write tools, `search_items`, LLM-backed search, MCP resources/prompts, a
settings UI for the toggle, and any change to the capture/save flow.

## Constraints
- Dependencies allowed: `ModelContextProtocol.AspNetCore` (current stable
  is 2.4.x as of 2026-12) and the ASP.NET Core shared framework. Nothing
  else new.
- Keep the deployment flags in CLAUDE.md working; if single-file publish
  has trouble with the ASP.NET Core framework reference, flag it.
- Tool logic should be testable without starting Kestrel (unit tests for
  the three tools against a temp data directory: happy paths, unknown
  character, unknown slot, multi-item slot, old file without Season 16
  fields).

## Verification
- `dotnet test` passes.
- With the app running and `Mcp.Enabled` true, connect Claude Code with
  `claude mcp add --transport http diabolical http://127.0.0.1:47474/mcp`
  and call all three tools against a real character file.
- Confirm the port isn't reachable on the machine's LAN address.
- Claude Desktop via `mcp-remote` (see CLAUDE.md) is a nice-to-have
  check, not a blocker.

Update CLAUDE.md (Decisions Log, Project Structure, README connection
steps) with anything implementation changes or surfaces, and flag back
anything that contradicts the spec.
