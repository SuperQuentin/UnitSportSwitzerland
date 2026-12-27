# Frame cap without the focus (#3115)

A game left open behind another with vsync off rendered as fast as it could and held the GPU at 99 %. A played game
without the focus runs at 30 fps (`--bgfps N`, 0 = no cap; no setting, so no key, pad or VR way; nothing for bots).

- `Core/FrameCap` (a node `GameShell` adds) looks at the focus every frame: something that needs every frame can start or
  stop while the window is behind.
- **Not** capped: headless and servers, a test's window (`GameSettings.TestRun`), a command line with a probe's or tool's
  flag (only the title, `--at`/`--enter` and `--connect` launches count), XR, `GameClock.Fixed`, a concert recording or NDI
  output, a movie export, a `/clip`.
- **One owner of `Engine.MaxFps` caps**: the loading screen's 30 goes through `FrameCap.Loading` too. The lowest of the
  own limit and the caps holds, and the own limit comes back when the last cap lifts. A new cap goes there, never a
  second save and restore of `MaxFps`.
- The far band's governor (`Globe.StepFarBand`, its target is `Engine.MaxFps`) holds while `FrameCap.Held`: the capped
  frames would read as room to grow.
- The sums are in `Core/FrameCapPlan` (unit tested).
