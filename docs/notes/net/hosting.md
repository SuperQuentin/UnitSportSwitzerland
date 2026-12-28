# Hosting from the menu

- **What** (`Net/HostedServer`, `GameShell.Host`): Multiplayer -> Host... (name, port, LAN visible)
  starts this same executable headless as a dedicated server, waits until it answers the status
  query (`net/server-query`; up to 90 s, a full world takes ~30 s to listen), then joins
  `127.0.0.1:<port>` like any other server. Leaving the world, quitting or closing the window stops
  it (below); leaving asks first, since it stops the game for everyone on it.
- **Stopping saves** (#2679): `HostedServer.Stop` creates the file the server was given as `--stop-file`; the server looks for it
  every 0.1 s and quits as any server does (`GetTree().Quit`), so progress, containers and the queued writes reach the disk. The
  call returns at once; `HostedServer.Ending` completes when the process is gone, killed (`OS.Kill`, an error in the log) if it takes
  over 10 s. A leave keeps the "Leaving" screen up until then ("Saving your server's world"), so the next world never reads a
  store the server is still writing, and hosting again finds the port free. Closing the window asks at once and waits in
  `GameShell._ExitTree`, the only wait that blocks. A start that is cancelled or fails is killed (`Abandon`): nobody has joined, and a
  server loading its map hears nothing. A file and not a signal: Windows has no SIGTERM for a windowless child.
- **Command line**: `--headless --log-file user://logs/hosted-server.log [--path <project>] -- --server
  --port P --server-name N --parent-pid <client pid> --host-token <random> --stop-file <file> --chunks <the client's chunk dir>`, plus
  `--test-world <id>` for a test world picked in the dialog (`core/test-worlds`, else `--generated-world` when there is
  no manifest) and `--query-bind 127.0.0.1` when not LAN visible.
  `--path` only outside an export (`OS.HasFeature("template")`); the editor's own binary works too.
- **Start point and teleporting** (#799): the Host dialog names where players start ("Choose on the
  map…" opens `MapScreen.CreateServerSpawn`, closing the dialog and reopening it with its fields kept)
  and has "Players can teleport anywhere"; both are remembered (`GameSettings.HostSpawnE/N`,
  `HostTeleport`) and become `--spawn E,N` / `--no-teleport` (`net/arrival`).
  The Settings' Start time and Day length become `--time H --daylength M` (#2962, `Net/HostedClock`): one clock for all who join.
- **Orphans**: the server checks `--parent-pid` once a second and quits when the client is gone
  (crash, task manager).
- **Shared `user://`**: the hosted server and offline play use the same folder, so placed objects,
  interiors, loot and bank accounts of a hosted world sit next to the offline ones.
- **Errors**: if the process dies, the last useful log line is shown ("Port 7777 is already in use").
- **Check**: `--leavecheck host <port>` hosts, joins, asserts the host is an admin, leaves and asserts the process is gone
  and that it wrote the player's progress after the leave (`tools/hostsavecheck.sh`, generated world, no terrain data);
  `only` skips the offline sessions around it; `--leavecheck host <port> close` closes the window instead, and the script judges what is left.
