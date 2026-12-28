# Fursuits (#2178): a costume worn over the figure

What: a **fursuit** is a costume over the chosen figure (clothes still go on top; human hair and face are replaced), free in the
Character menu's **Fursuit** tab, no items. Plan and decisions: `docs/plans/fursuits.md`. Geometry, regions, paint shader and presets:
`fursuit-paint-and-parts`. Skeleton and skinning: `skinned-figures`.

## Data model
- `Fursuit` (`src/Avatar/FursuitCode.cs`, plain C#, unit tested): immutable, equality by its bytes, one versioned byte code (`Encode`
  = URL-safe base64, about 112 characters; `Decode` never throws, empty/version 0/too long/not base64 = null). Parts, four free RGB
  base colours, 12 tunes (128 neutral), up to 8 paint layers. `new Fursuit(suit) { Head = ... }` copies to edit.
- `Fursuit.MaxCodeLength` = 256: `Decode` refuses a longer string (a peer's code is never trusted to be short or well formed).
- Saved designs: `user://fursuits.json`, `{"version":1,"designs":[{"name","code"}]}`. `FursuitDesigns` (plain C#, tested) parses
  defensively (bad rows dropped, names cleaned and unique case-insensitively, at most 64); `FursuitDesignStore` reads/writes it
  (atomic write) and keeps a file that does not parse aside (`fursuits.json.unreadable`, `core/unreadable-stores`), then starts empty.

## Replication
- `FootPlayer.FursuitCode` (string, `[Export]`, `OnChangeProperties` + `replication.AddProperty`), relayed unchanged like
  `AppearanceBits`; empty = no suit = exactly the old figure. `ClientWorld.PublishAppearance` puts `GameSettings.FursuitCode` on the
  local player (a code that does not decode is published as empty).
- `FursuitRegistry.Register(rider, code)` / `For(rider)` (like `Appearance.Register`): `FootPlayer.RefreshVisual` registers on every
  peer, `HumanPalette.ForRider` adds `Fursuit`, so walker, `FigurePalette` (decks, cockpit), seated passengers, lift seats and rides all
  draw the suit. `RefreshVisual`'s early-out, the passenger, lift and deck caches key on the code (`FursuitKey`).
  A mesh that cannot take a material variant (a driver baked into a vehicle mesh) shows the base colours without the paint layers.
- Not wired: sleepers (an offline player's sleeping figure), `Movie/ActorIo` and trailer actors keep the plain figure.
- `--fursuit <preset|code>` (`Fursuits.Named`: a preset's full name or last word, or a share code) sets this run's suit, never saved.
  `AvatarBadge` (profile portrait) stays bare.

## Builder (`Ui/FursuitPage`, tab beside Look in `CharacterScreen`)
- Rows: Wear suit, Preset (10 + Custom), Randomise (`Fursuits.Roll`), parts, 12 tune sliders, four colour chips + one HSV
  editor (hue, saturation, value sliders, hex, 12 swatches), Paint (layer list, add up to 8, per layer region, pattern, colour, size, offset,
  both sides, move up/down, remove), Saved designs (Load, Save as via `Modal.Prompt`, Delete via `Modal.Confirm`), Share (code field,
  Copy, Paste, Use code; invalid = a plain "That is not a suit code" line).
- All plain focusable controls: keyboard Tab/arrows, pad D-pad (sliders left/right), VR through the menu panel like the Look tab.
  No hover-only action. It is a menu: no new input action, so no row in the VR action map or hints.
- No mesh rebuild per tick: `FigurePreview.ShowSuit(suit, rebuild)`; colours, paint and a slider being dragged only
  `FursuitPaint.Update` the preview's own material; a part change or the release of a tune slider rebuilds once. The preview's
  `FigurePreview` sets `Fursuit` explicitly (null = bare) so the rider registry never leaks into the Look tab.
- Commit like the Look page: `GameSettings.FursuitCode`, `NotifyChanged`, `SaveOnly(nameof(FursuitCode))`; during a drag only the
  preview moves, the world and the file follow on release (or at once for a key/pad step).
- Screenshots: `--character fursuit [--fursuit tiger] [--fursuitscroll <px>] --uishot <png> 8`.

## Bots
`Fursuits.IsFursuitBot(n)`: `n % 10 == 3` and not an alien (`n % 13 == 7`), one bot in ten, `ForSeed(n)`, set by `BotDirector.Add`
on the server. A row in `bots/bot-capability-map` (a look, nothing new they do).

## Checks
`FursuitCodeTests`, `FursuitDesignsTests` (unit); `--skincheck` (suit looks); `tools/fursuitcheck.sh` (net tier, headless, two
clients: B decodes A's code, its walker has the suit's palette and fur material, follows a change, a refused bad code, off).

## Phone in the eyes
Open phone in a suit (not VR, not the Camera or Map app): `FootPlayer.PhoneEyes.cs`: the face shader mirrors the phone, the hands and the landscape in ONE eye (the shoulder side's) as a real reflection (owner's schematic: radius 108 cm, k 16, lens 10 cm, phone 26 cm and ~28 degrees below the horizon; world and near camera layers, see `ui/phone`); the arm pose `PhoneOpenDown` holds the phone with both hands from outside and below, the head bows; the mouse maps through the same steps (`IdealReflect`); others see a glint only. The eyes keep blinking. The selfie arm reaches straight out (`PhoneSelfieFar`).

## Paws off for the phone, and the selfie stick
- A suit look draws the wearer's own hand (`BodyLook.HandSkin`, `Hand(..., snug)`) inside each paw on the hand bone, and the paw plus a two-band wrist strap on one extra bone per hand (`SkinBody.Gloves`, `GloveAt`, parts 14-17, `GloveFrame`); bones sit on the hand's own frame by default, so `--skincheck` is unchanged and `--skincheck paws` checks that no finger pokes out of a closed paw and an open one hangs. While the phone is out `FootPlayer.StepGloves` eases `SkinnedFigure.SetGloves` over 0.25 s on every peer from the replicated phone state: the item hand's paw always, the other's too except in a selfie (bones only, no mesh, nothing when settled). Pointing and fist looks have no paw.
- A suit's selfie is taken on a telescoping stick (`Phone/SelfieStick`, `FootPlayer.SelfieStick.cs`): grip, four tubes sliding by node transforms, an accent clamp holding the open phone; it appears in the item hand, extends over 0.6 s while the phone travels to the clamp, and the lens is the phone (framed for `StickFov` 68 deg, head and ears fit). Suits only, derived from `PhoneState` on every peer (nothing on the wire). Pictures: `--phonecheck --world fixture --fursuit dog --gloveshots|--stickshots` (windowed, `test_output/fursuit_glove/`).
- Other held items that would clip a paw (the sword's grip, the camera, bottles) keep the fat paw for now: follow-ups.

