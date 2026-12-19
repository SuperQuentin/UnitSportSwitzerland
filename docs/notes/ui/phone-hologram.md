# The phone's hologram: the Map app's relief over the phone (#1827)

- **What**: the Map app can show Switzerland as a small hologram relief standing over the phone, in place of the
  flat map (desktop, pad, touch: the bar's **3D** button or `map_hologram`, H / pad Y; VR: it is the default map,
  20 cm over the held phone, and the glass's **Hologram** button turns it off). Code: `src/Phone/PhoneHologram*.cs`,
  `PhoneController.Hologram.cs`, `Player/FootPlayer.PhoneHolo.cs`, `phone_hologram.gdshader`. Replaces the VR
  hand-held map (`XR/XrMap`, #439, deleted): the wrist ring's *3D map* and the wrist menu's *3D map over your phone*
  open the phone on the Map with the hologram.
- **Heights are real, times one uniform factor**: `HologramRelief.DefaultVerticalFactor` = 3, everywhere and at every
  zoom, no per-place exaggeration and no zoom-dependent factor (the owner's choice, confirmed after the first pictures).
  The strip says "heights ×3". At the closest band in the high Alps that makes the relief stand taller than the disc is
  wide (Grindelwald's valley walls): that is the rule, not a bug.
  Factor pictures (1, 3, 6): `--holoshots --holofactors`; the model viewer has the Alps at the three (`Phone › Hologram`).
- **Where the heights come from** (`PhoneHologramRelief.cs`, kept a class of its own for #535's globe and table map):
  the country's 500 m lattice (`ProceduralWorld.Relief`, Catmull-Rom, lakes flat at their level) everywhere; in the two
  closest bands (about 11 and 4 km across) the terrain tiles' own heights over the disc's round (`IWorldGround.Content`'s
  coarse companions, a node every 20 m; `HologramRelief.TilesOf` / `TileHeights`, `PhoneHologram.Tiles.cs`). **Lattice
  first, then refined**: the lattice's relief is built and shown at once (0.1 s); the tiles are asked on the main thread at
  most 4 in flight (`TilesInFlight`: the network source has 6 slots, two stay the terrain's), and once all have come the
  relief is built again from them off the main thread and replaces it; zooming out or a new build cancels the rest. The
  lattice stays where a tile is missing, its lakes kept flat. **Why**: at a few km across the 500 m lattice is a smooth bowl, and the
  client's own ground (`TryGetHeight`) exists only on the near leaves, about 1.3 km round the player (`EarthWorld.NearM`);
  the shipped globe pyramid is coarser still. The client's ground is still blended in near the player (an 81 × 81 grid of
  40 m, sampled 9 rows a frame on the main thread, between 1.1 and 1.55 km), from the fourth band in. 192 × 192 nodes over 1.5 times the disc's span, on the hologram's own oblique
  stereographic projection (`MapProjection`, as the flat map): no flat LV95 arithmetic.
- **Built only on change**: a build (a `Task.Run`, then `ToMesh` on the main thread, `Builds` counts them) runs when the
  zoom band changes (5 bands, 210 km shown at band 0, each 3 times closer), when the disc reaches past the built square,
  when the local ground changed (checked every 1.5 s), or on Earth's lattice only when shown. Turning is the `Turn` node's
  yaw, zooming the `Zoom` node's scale within a band (eased), panning the `Pan` node; the shader clips to the disc. The
  lowest ground on the disc sits on it. Off the Earth there is no hologram (the toggle says "The hologram shows the
  Earth only.").
- **Markers** (`PhoneHologram.Marker.cs`, small nodes on stems, their size kept at any zoom, labels bottom-aligned above
  the head): you (amber arrow, your facing), friends (`PhoneMap.FindPeers`, as the flat map), and what `IMapOverlay.Markers` gives (`AdventureMap.CollectMarkers`):
  pins (`/locate`, party and own nav pins), quests (`WorldEvents`), unlocked travel points. Refreshed every 0.2 s,
  placed again only when the view changes.
- **Look**: Cartoon first: a cyan light, the relief read by a north-west sun in toon steps, contour lines (500, 250,
  200, 100, 50 m by band, from the vertex height: vertex colours are 8 bits), a rim on the ridges, scan lines, a glowing
  disc edge, lakes in blue, snow paler. PS1 snaps the vertices and steps the light; Realistic shades smoothly. The
  scan line builds it up in 0.22 s (`UiMotion.HologramSeconds`); Reduce motion (and VR) fades instead.
  **The shader writes `POSITION` for every vertex**: written in one branch only, Godot used it for all and drew nothing.
- **Desktop**: the phone lies flat in the hands, the camera comes to the owner's shoulder angle (main's offsets, ahead
  0.2, at 1.35 times the distance, `PhoneFov` 32°) onto the relief in 0.3 s (0.1 s reduced), borrowing third person in
  first. In a suit (#2178) the relief stands 0.18 m ahead of the glass instead of 0.05, and the lens rises and moves out
  (`HoloLensClearOfHead`, the hologram's own cousin of `PhoneLensClearOfHead`: the whole relief and 70 % of the picture's
  half width clear a 0.32 m sphere round the head) with the view narrowed by the same ratio, so the relief keeps its size;
  checked in fox, bear, dog and bunny. The body walks (WASD); the HUD's corner list steps aside. Drag turns (a window's
  width is 1.5 turns), the wheel zooms half a band a notch about the ground under the pointer, a click picks (snaps to a
  marker or place within 1.2 cm on the disc, else "A spot" and its height), arrows pan, `=` `-` zoom, Home centres on
  you, right button held looks, Esc: the card, then the flat map, then Home. The card (title, detail, Travel, ✕) follows
  its place on the screen.
- **Pad**: the right stick turns (x) and zooms (y) and no longer turns the view (`PlayerInput.StickLookTaken`), the
  D-pad pans, LB RB zoom, A picks at the disc's middle and on the card travels, X centres on you, Y back to the flat
  map, B back.
- **Touch**: the glass's Hologram button; one finger dragged turns, two pinch, a tap picks; the card's Travel.
- **VR**: the free hand's grip in the hologram's space (within 1.25 times its radius) holds it: going round its middle
  turns it, the two hands parting or closing zoom it (twice as far apart: 1.5 bands); that grip is the hologram's,
  not the hinge's. The free fingertip touching the relief (within 1 cm) picks; the glass shows "Travel to …".
- **Travel** goes through `PhoneController.Travel`, the Map's own path: the curtain, the trip through the eye, the
  phone put away there (`Permissions.CanTeleport` greys it). The hologram hides at once; the camera keeps its view
  for the trip as the shoulder view does.
- **Bots**: none: a bot travels by the server's teleport, it has no phone view.
- **Over the network** (`tools/hologramnetcheck.sh`, net tier; `CHUNKS=<real tiles> WIN_A=1` for the numbers: the server
  holds the tiles, the clients an empty folder, so every tile comes over loopback, cache cold). Grindelwald's spawn area,
  Dec 2026, the PC shared with other sessions: the 11 km band asks 245 tiles, the lattice's relief shows 0.12-0.16 s after
  the zoom, the tiles arrive in 3.9-4.6 s and the refined relief is in 4.1-4.8 s; the closest band 33 tiles, 0.1 s and
  0.3 s. A's (windowed) worst frame while they come 21-25 ms; B's frames and the round trip (5-12 ms) unchanged. Before
  the lattice-first change the 11 km band showed nothing new for 3.3 s (289 tiles, the square). The check fails on a first
  relief over 2 s, a refine over 10 s, an A frame over 30 ms, or B past 100 ms (frame or round trip); on a loaded PC
  (other Godots busy) every frame of every peer spikes, the band without tiles too: read B's "quiet" line first.
- **Checks**: `--phonecheck --holochecks --world fixture` (and the full `--phonecheck`): H swaps the maps, 0.3 s to the
  view, the camera's angle, drag and stick turn, the wheel zooms with no build, the markers against the flat map's
  projection (tolerance 0.5 % of the half span), click, card, Esc, Travel. `--phonevrcheck --xrsim`: default in VR,
  20 cm over the glass, grab turn, two-hand zoom, fingertip pick, the glass's button. Pictures: `--holoshots [--holofactors]
  [--holotag t] [--style s] [--fursuit fox]` into `test_output/hologram/` (open, turned, `_band3`, `_local` the closest band,
  picked), on real tiles with `--chunks <tiles> --goto Grindelwald`; the build log line gives the band, the nodes from the
  client's ground and from the tiles, and the ms. `--holofilm` plays the clip (`tools/record-clip.sh`), `--holoperf` times it.
  A full `--phonecheck` run by hand needs the runner's user data folder (`APPDATA` of `tools/test.sh`): with the real one the
  mouse-capture checks fail.
- **Not in v1**: the globe (later, #535 reuses the relief class), a Pin button on the card.
