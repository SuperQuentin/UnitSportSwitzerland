# The one start flow of every activity (#2562)

Every activity starts through `Core/ActivityFlow` (client side). Before it, an activity moved the player while a menu or the
phone still held the input.

## The five steps

1. **Choose**: quick menu, phone (Activities > "Host…"), invite or chat command. The menu stays while the player is in a lobby and
   may be closed; `Ui/ActivityHud` then keeps a small panel in the top right corner (name and joined, starts in, how to reopen: hold
   F2 / pad Back > Activities, VR wrist menu > Activities), clear of the compass, speech bubbles, chat and item card (lower on touch,
   under the top keys).
2. **Starting**: when the *server's state* says the countdown runs (never on the button press, so a refused start leaves the menu
   open with the reason), `ActivityFlow.Starting(key)` closes what is open, for the opener and everyone who joined. The HUD line says
   "<name> starts in N" and how to see the controls (not over an activity that draws its own countdown: the paint arena's HUD).
3. **Takeover**: right before anything moves or takes the body, `ActivityFlow.Takeover(key)`: phone in the pocket at once (its
   pending jump dropped, never run), pages, modals, map, quick menu, emote wheel, inventory, wrist menu, panels and chat closed (a
   half-typed line comes back the next time the chat opens), mouse captured. Idempotent. Called again wherever a player could have
   opened something since (GO, a teleport).
4. **Playing**: what the activity blocks is `ActivityRule.Blocks` in `ActivityFlow.Rules`, asked through `ActivityFlow.Allows`
   (phone: `PhoneController.CanUse`; map: the map action in `ClientWorld`; both wedges of the quick menu). The pause menu, the chat
   and the Activities screen always work.
5. **End**: the activity calls `ActivityFlow.End(key)` (with a `Takeover` first when it moves the body back). Refused, cancelled,
   left, kicked, lost link and leaving the world (`WorldStatics.Reset`) all end it. No menu reopens by itself.

## The table

| Activity (key) | Started by | Server message that takes over | Closes | Blocks while playing | Ends |
|---|---|---|---|---|---|
| Battle Royale (`br`) | `/br open`, `/br join`, `/br start` | state `Countdown` (starting), board at GO (`BrManager.EnterMatch`) | all | nothing new (map is the match map, travel refused by the server) | `Release` |
| Versteckis (`versteckis`) | `/vs open`, invite, `/vs start` | state `Gather`, `VersteckisManager.Enter` and `PutAt` | all | nothing new | `Release` |
| Paint arena (`paint`) | `/paint open`, invite, `/paint start` | `PaintManager.Enter` (at the countdown) | all | phone, map | `Release`, `/paint leave`, lost link |
| Race, duel (`race`) | `/race start`, `/race duel`, `/race join` | `RaceManager.Setup` (grid), again at GO | all | nothing new | `Result` then `Dropped` (the player drives on: nothing moves at the end) |
| Fist fight (`fight`) | `/fight`, invite | `FightManager.Begin`, again when the intro ends | all | nothing new (the fight holds the body) | `FightManager` end |
| Aura battle (`aura`) | `/aura`, invite | `AuraManager.Begin`, again when the intro ends | all | nothing new | its end |
| Schwingen (`schwing`) | invite, ring queue, festival | `SchwingManager.Begin`, again when the intro ends | all | nothing new | its end |
| `/tpa`, `/tphere`, admin move (`tp`) | accept | `ChatManager.ForceTeleport` | all | none (ends at once) | at once |

**Not through the flow, on purpose** (nobody else starts them and the server moves nobody):
map travel and adventure travel (the player's own pick; the phone or the travel curtain is the transition), training
(`TrainingSession.Start`, same: it travels behind the phone's screen and folds it on arrival), cinema, concert, watching an aura
battle (the player keeps control). Races have no lobby line: the client only knows the open races while the Race tab asks for them.

## Add a new activity (checklist)

- [ ] A row in `ActivityFlow.Rules` (key = its `Rounds.Mode` name if it has one) and in the table above.
- [ ] `ActivityFlow.Takeover(key)` on the client right before the server's message moves or takes the body; again at GO if a
      countdown lets the player open things.
- [ ] `ActivityFlow.End(key)` on every way out (result, leave, cancel, kick, lost link); `Takeover` first if it moves the body back.
- [ ] A lobby or countdown the client knows: a line in `ActivityHud.Now()` (that also calls `Starting`).
- [ ] A new panel that holds `UiFocus` implements `IYieldsToActivity`.
- [ ] A part in `tools/activitycheck.sh` / `ActivityNetProbe`.

## Tests

- `ActivityFlowTests` (unit): soft then instant yields, idempotence, doors; a `new Rounds.Mode(...)` with no row fails; a panel
  holding `UiFocus` without `IYieldsToActivity` fails.
- `tools/activitycheck.sh [paint br versteckis race]` (net, tier 2): per activity a server and three clients, opened from the
  phone, the others with chat, map or phone open; `PICS=1 ... paint` writes `test_output/activity_flow/` and the entry frame time.
