# Film studio MCP server (#3571 part 2)

`tools/studio.sh` (`--studio [port]`, default 7802): a window with only the studio panel (no world) and an MCP server
on `127.0.0.1/mcp` for an outside AI to write film scripts (`film-scripts`). User doc `docs/trailer/studio.md`; the
`guide` tool returns `docs/trailer/studio-guide.md` (change the format: change that file too).

- **Build:** `STUDIO` define, trailer feature and `Debug` only (`src/Trailer/Studio/`, csproj): never in an export.
- `StudioTools.cs` (tools), `StudioRules.cs` (script folder, approval, outline, argument check), `StudioJobs.cs`
  (one job, `tools/trailer.sh` as an argument list, tree kill, Git Bash lookup): pure, `bash tools/unit.sh --filter StudioTests`.
  `StudioDirector.cs` (node, contact sheet), `StudioPanel.cs`.
- **Approval:** the panel's button is the only caller of `Approvals.Approve`. It stores the shown bytes; `render` needs
  the saved file's SHA-256 to be one of them and films a copy of the stored bytes. One request waits at a time. **Never
  add a tool, argument or flag that approves**, for a test either: the click is in `tests/TO-TEST-BY-HUMAN.md`.
- **Safety:** `LoopbackHttp(strict: true)` refuses a non-local Host, any non-local or `null` Origin, and a POST that is
  not `application/json`; body cap 512 KB. The playtest server keeps its lax Origin `null`. Client text reaches no
  command line and shows as plain `Label`s (`ScriptOutline.Plain` drops direction overrides).
- **Jobs:** `SCRIPT`, `CHUNKS`, `ARGS=--leaves`, `GODOT`, `TRAILERS` from the studio's own start options. Outdoor
  scripts are refused without cube leaves.
- **Input:** keyboard, mouse, gamepad (`PlayerInput.Install`). VR not applicable: a desktop tool. Bots: none.
