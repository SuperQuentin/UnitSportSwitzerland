# The film studio: let an AI write a short

An AI app on your PC writes a short explainer film for the game as a script, looks at stills, and has it filmed. You
read and approve each script in the studio window first. A developer tool: it needs a checkout of the project, not a
released game.

## Start it

From Git Bash, in the checkout, after `dotnet build UnitSportSwitzerland.csproj`:

```bash
tools/studio.sh
# outdoor scenes need the map data and the Earth's cube leaves:
CHUNKS=X:/path/terrain_chunks LEAVES=X:/path/terrain_chunks_cube tools/studio.sh
```

Also: `GODOT` (the engine, default `godot`), `TRAILERS` (where films go), and a port as the argument (default 7802).
Filming needs `ffmpeg` on PATH and, for the voice, Supertonic 3 (`tools/trailer-voice.py`).

## Connect a client

The server speaks MCP over HTTP at `http://127.0.0.1:7802/mcp`, on this PC only.

- **Claude Code**: the repository's `.mcp.json` already has it as `unitsport-studio`. Start the studio, then Claude Code
  in the checkout, and allow the server. Elsewhere: `claude mcp add --transport http unitsport-studio http://127.0.0.1:7802/mcp`.
- **Any other MCP client** with HTTP ("Streamable HTTP") servers: add that address. No key.

Then ask, for example: "Use the film studio to make a short about why Swiss tap water is so good." The AI reads the
studio's guide itself.

## What the AI can and cannot do

It **can**: read the guide and the lists of props and gestures, search places, save, check and read scripts (only in
`test_output/studio/scripts/`), record the voice, make and see stills, ask you to approve, film an approved script,
follow and cancel jobs, list the finished films with their paths.

It **cannot**: approve (only your click in the window does), film a script you have not approved or one changed since,
add props or code, run commands, or read or write other files through the studio.

Approval covers this route only. An AI that also has a shell on your PC (as a coding agent does) can run the project's
film tools directly, or could operate your mouse if you allowed that: what such an app may do is set in that app.

## In the window

The address and who called; the running job with **Cancel job**; the script waiting for you (every line, places, sources
with their addresses, length, stills) with **Reject** (a reason if you like, the AI reads it) and **Approve and allow
filming**; finished films with **show in folder**. Mouse, keyboard or gamepad. Closing the window stops the running job.
Approvals last until you close it.

Open each source you care about yourself: nothing checks that a source says what the script says. A posted film needs an
"AI voice" note.
