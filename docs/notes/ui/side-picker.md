# Side picker (`Ui/SidePicker`, #2342)

A short list picked with the pointer captured, at the right edge of the view so the player's own figure and what they talk to stay in sight.

- `Open(title, says, rows, selected, verb)`: `says` is the line of whoever serves, `verb` what E does with the pick (the hint line). `Says`, `Status` change a line;
  `Moved`, `Accepted` (the picked row clicked), `Left` (Esc / B). E is the owner's: its prompt and its `TryUse` read `IsOpen` and `Selected`.
- While open it takes the wheel, the arrows, D-pad up / down and Esc / B in `_Input`, before the hotbar, the zoom, the emote wheel, the mode key and the pause menu.
  The phone's Up and the VR stick (`XrPad`: down is D-pad down then, not the next item) ask `SidePicker.AnyOpen`. Use steps round: the owner
  steps a `HandsTaken` every frame (`FootPlayer.GameBusy`), so the held item does not act too, and gets Use back once the key is let go.
- `Refresh(rows, selected)` tells the rows anew; the owner says where the picked thing stands now (the DJ keeps the song, not the row number).
- **The prompt names the pick, so refresh it on `Moved`** (`InteriorManager.RefreshPrompt`): the floating line looks only every 0.15 s and read "Order: Mountain mule" over a picked
  Rose spritz. Checks read `InteriorManager.PromptShown`, the line on the screen, not `Interacting`, the rule.
- It shows 7 rows, scrolling, the count at the top right when there are more. The owner shuts it when the player walks off.
- Checks: `--furconbar` and `--furconsongs` press all of it by real input events.
