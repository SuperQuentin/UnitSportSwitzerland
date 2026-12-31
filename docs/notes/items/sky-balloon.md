# Sky balloon (#3293)

- **Item** `SkyBalloon` (681, `ItemUse.Balloon`, bench: 3 rubber + 2 rope + duct tape). Use ties it to the person
  within 2.5 m in front (player or bot, `Balloons.Target`), else to yourself. Spent on success only.
- **Server decides** (`Balloons` at `World/Balloons`, offline the client): `ServeTie(requester, target)`, callable for
  and on bots; rules and cooldown (60 s per target) in the pure `BalloonRules` (`BalloonRulesTests`). A player's own
  machine is then ordered (`Order` -> `Took`): only it knows the roof overhead, the lift, the climb.
- **Reach on the server** (`BalloonRules.ServerReach`): 4 m plus 0.6 s of the target's speed (at most 4 m more). The one
  using it sees the other late (their link both ways plus the drawing delay), the server measures the newest state: a
  target running at 5.8 m/s, seen 2.2 m off over 150 ms each way, stood 5.5 m off there and was refused `TooFar`. A
  refusal is logged with distance and speed.
- **Consent**: `GameSettings.BalloonOk` -> replicated `FootPlayer.BalloonConsent`, checked by the server, and again by
  the target's machine. Tying yourself always works.
- **Flight** (`FootPlayer.Balloon.cs`): `Carrier` + `PoseHang`; 2 s filling, a yank, up to 40 m/s, 1000 m above the
  start, drifting with `AirLiftField.WindNow`; pop (`ItemEventKind.BalloonPop` 14). Jump cuts. After a cut or a pop
  `SoftLanding` holds until the feet touch something: no fall or wingsuit-crash damage. Teleport, respawn or death
  end it (the body moved more than 25 m, or is down); a disconnect puts the sleeper on the ground (`Sleepers`).
- **Seen by all**: `BalloonRig`, a child of each peer's copy of the body, drawn from the replicated `BalloonState`
  (late joiners included); meshes built once, filling is a scale.
- **Checks**: `--ballooncheck [shots]` (offline fixture), `--ballooncheck lake` (the fall into shallow water), `--ballooncheck held` (close-ups of the hand), `tools/balloonnetcheck.sh`. `--balloontop m` sets the height
  on the tied one's machine (long flights in checks).
- **In the hand**: a flat packet pinched like the car key (`InHand`), so `--gripcheck` passes.
- **Pose**: `PoseHang` is 13. It was 4, which is also `PoseSwim`: a hanger (zipline too) was drawn swimming.
