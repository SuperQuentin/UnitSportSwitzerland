# Likes on gadgets left in the world (#3291, the strand)

Rules: `src/Items/Likes.cs` (plain C#, `LikesTests`); server and label: `src/Items/PlacedObjects.Likes.cs`;
progress: `src/Adventure/StrandProgress.cs` (section `strand`); Journal tab "Likes": `src/Ui/StrandPage.cs`.

- **Which objects**: zipline, rope ladder, trampoline, launch pad, camo net, hay hideout, campfire (`GadgetName`).
  Never a match's (`MatchOwner`), a bot's, or one still keyed by a name (not yet claimed).
- **A use** (one per user, object and Swiss day): the client reports it (`ReportUse`): boarding a ride, a bounce
  (`GadgetTool`), 3 s under a camo net or in a hay hideout, 5 s within 3 m of a burning campfire (`GadgetTool.Dwell`).
- **A thumbs-up** (up to 5 more per user, object, day): the emote "Thumbs up" (the "Show" page of the emote wheel,
  `HandGrip.ThumbsUp` fist, drawn with an empty hand only). The wheel turns the body to the view and `ThumbsUp` picks
  the nearest gadget in front within 6 m; told to the server 0.4 s later, so the turn is published first.
- **The server decides** (`ServeLike`): the user's proven id (`PlayerIds`) differs from the owner's *person*
  (`KEY:2`, a second window, is the same one), on foot, the published body at the object (`IsAt`, per kind), facing it
  for a thumbs-up, the fire burning, under the day's limit. Bots give none.
- **Saved** with the object in `placed/server.json`: `Likes`, `LikeDay`, `LikedBy` (today's counts), so limits hold
  across reconnects and restarts. Absent owners' likes: `Away` in the same file, told once, 2 s after the owner is
  identified. A file from before reads as 0. An object taken back drops its count; the owner's totals stay.
- **Told**: online, gathered for 3 s into one toast ("Lea used your zipline: +1"); away, "While you were away: 14
  likes, most for your zipline at Zermatt" (nearest town within 5 km, none without `places.json`).
- **The sign** (`FootPlayer.ShowThumbSign`): while the thumbs-up emote is on (whatever the hand holds), a pixel thumbs-up
  over the head, above the name tag, the same size on screen at any distance, hidden within 6 m (the hand is read there)
  and past 60 m. A `Sprite3D` built once per figure; nothing per frame.
- **Toasts and the chat**: `InventoryUi` keeps every toast right of `ChatUi.ColumnRight`, centred when it fits there,
  else shifted and wrapped (`ToastClearOfChat`, checked at 4:3, 16:9 and 21:9 by `strandnetcheck`).
- **Seen**: a `Label3D` "Lea's zipline / 3 likes" on each (both posts of a zipline), `VisibilityRangeEnd` 12 m,
  changed only by `LikesAt`: nothing per frame. Offline nothing is counted or shown. Clients get names, never ids.
- **Wire** (protocol 140): `World/Placed` `AskUse`, `AskThumb`, `LikesAt`, `LikeTold`, and `Snapshot`'s likes.
- **Checks**: `tools/test.sh unit` (`LikesTests`), `tools/strandnetcheck.sh` (tier net, `--strandnet A|B|back|again`,
  server restart included; `WINDOWED=1` writes `test_output/strand_*.png`; `STYLE=ps1` for the PS1 look).
