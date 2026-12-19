# Touch UI: finger-sized menus on a phone (#2173)

- **One scale, in millimetres:** on `Platform.IsTouch` (a phone, or desktop `--mobile`) `GameShell` turns the
  stretch off (`ContentScaleMode.Disabled`) and sets `ContentScaleFactor` = pixels per canvas unit from the screen's
  density (`TouchScaleFor`: `ScreenGetDpi`, or the window as a 68 mm tall phone, as `TouchControls`), so one unit is
  `TouchUnitMm` = 0.15 mm on every phone: 15-unit body text 2.25 mm, a 48-unit button 7.2 mm. It follows window
  resizes. The old fixed 1.15 stretch made 38-unit buttons about 4.6 mm.
- **Finger-sized controls:** `UiTheme.Touchify(theme)`, last step of the HUD theme and of every skin theme:
  default font 17, button / option / menu entry / tab / field / toggle styleboxes at least 10 units of vertical margin,
  bigger slider grabbers, wider scrollbars, roomier popup rows. `UiKit.Touch(desktop, touch)` gives `Button` 48,
  `MenuButton` 56, `IconButton` at least 48, setting rows 48, slider 40. `UiTheme.Px(size)` lifts the small text
  sizes by 2 in `UiKit.Text`. Desktop and the Quest (no touch) are unchanged.
- **Safe area:** the menus' root (`GameShell._menuRoot`) is inset by `DisplayServer.GetDisplaySafeArea()` on a real phone.
- **Rows that overflowed:** the Multiplayer server rows hide the admin console button on touch and trim their detail line.
- **Not done:** in-game HUDs that hard-code pixel sizes (hotbar labels, chat) and the phone hub (`src/Phone`, #1843, #1923) keep their own sizes.
- **Check:** `--mobile --resolution 2248x1080 -- --settings --uishot out.png 8` (also `--multiplayer`, `--solo`, `--character`).
