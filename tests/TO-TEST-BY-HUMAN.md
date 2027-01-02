# To be tested by a human

What the headless checks could not verify: hands-on clicks, a real pad, a headset, a real-size region, a look or feel to judge.
Each PR that leaves something here adds it in the same change (`docs/notes/general/human-test-list.md`).
Once tested, delete the line, or note what was found (an issue link) and delete it once fixed.
Something to retest over and over belongs in the playtest suite instead (`tools/playtest.sh`, `general/playtest`).

Format: `- [ ] what to do → what should happen` under the feature's heading, with its PR.

## Coots dance when you look at them ([#3307](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3307))

On a real lake with coots (or `--world fixture --chunks fixture:lake`), on foot near the shore:
- [ ] Walk up and look at a raft of 3+ coots, third and first person → they gather and dance within a second; is it easy to find out by chance, and is the dance cute and readable from the shore (20-45 m)?
- [ ] Listen → the tune is cheerful, in time with the hops, comes from the raft, gone past about 60 m, and fades when they stop; not tiring the third time
- [ ] Realistic and PS1 styles: the dance still reads
- [ ] Gamepad: looking with the right stick sets it off the same way
- [ ] VR headset: looking at them with your head sets it off; no nausea or odd scale
- [ ] A real-size region (Léman, Zurichsee): natural flocks are tight enough to count as a raft, and the ring stays off piers, boats and the shore
- [ ] Two players on a real server: both see the same moves at the same moment
- [ ] Watch from the shore to the end → about 30 s in one coot dances alone in the middle (shuffle, double spin, a run on the water, a bow), facing you: readable at 20 m? The tune brightens with it
- [ ] With your own mouse, third person, watch a raft from about 10 m and from 20 m, looking at it as you normally would → when one dances alone the view closes in (about 3.6 times) and stays while your hand just rests on the mouse; it opens again after
- [ ] Does it feel kind, or does it take the view from you? Right strength and speed, in first and third person? With something in your hand (first person) it goes and comes back without looking odd
- [ ] Turn away on purpose (a little more than a nudge) → it lets go without a jump and the turn is yours; look back and stay still → it comes back after a second or so. Not sticky?
- [ ] Walk, jump, press a key or click → it lets go at once; Alt (free cursor), Shift alone or alt-tabbing and back do not lose it for the rest of the solo
- [ ] A pad: right stick nudges leave it, a real turn ends it
- [ ] VR: watch a solo → nothing about the view changes

## Music on arrival ([#3295](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3295))

- [ ] Listen to the three pieces (`--sounds`, category "Arrival music", or `test_output/arrivalmusic/*.wav` after `--arrivalmusiccheck`): warm, slow, no click, harsh note or muddy bass; do they sound like music you want to arrive to?
- [ ] On real terrain walk or ride up to a real pass or summit: it starts near the top, not halfway and not at a bump on the flat; try a long walk in the valley too
- [ ] The level beside the game's sounds, and the title's place, size and time (also on a phone and in the headset)

## Cardboard box ([#3294](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3294))

- [ ] With two people: hide and creep past each other; is 15 m / 4 s for the "!" fun, and is the sting right by ear?
- [ ] From inside (first person): can you see enough through the slot, also looking up and down?
- [ ] Pad and VR: use (pad button, VR trigger) gets in and out, jump comes out; in VR the box does not clip the head
- [ ] Parcel post on a real region: the board at a station while boxed shows half fares and you arrive still boxed
- [ ] Two under one box: E beside a standing box, walk around, leave with E or Jump

## Swiss restaurants, cafés and bars on the new map ([#3236](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3236))

On the leaves (`--frame earth`), at Pâquis in Geneva (`--at 2500205,1118560`) and at Carouge (`--at 2499830,1115690`):
- [ ] Walk in at five restaurants or bars by their street door → the room behind the sign is theirs, furnished, kitchen and toilets reachable
- [ ] The building at Rue Grenus (`--at 2500090,1118061`, seven venues in one house) → each sign's door leads to its own room
- [ ] Sit on a terrace by day, then in the evening → chairs and tables stand on the pavement, not in walls, cars or the road; lights and signs read well
- [ ] A second player sees you go in, sit and play at the bar's table

## Your own drawn house on the new map ([#3269](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3269))

- [ ] Walk into your own drawn house on the Earth map (its approved drawing, or `assets/custom_interiors/<egid>.json`) → your rooms, the right way round, and the street door where you expect it

## A big collapse does not freeze ([#3110](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3110))

With sound on, hammer out, build something tall on one grounded piece (50 pieces or more), then take that piece back:
- [ ] No freeze, also on a second and third big collapse, and also in your playtest setup (`--playtest-record`); if one happens, keep the `[stall]` line of the log
- [ ] 12 bursts of debris and 4 crashes a moment apart: does it still read and sound like a collapse, or too thin?
- [ ] Break one wall (shoot or cut it): debris and crash as before
- [ ] A second player sees and hears the same collapse

## Hammer: playtest fixes ([#3092](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3092))

In a window, hammer in hand with planks and stone (`--world fixture`), third and first person, then on real terrain with slopes:
- [ ] Walk, strafe and look around with nothing built near: the ghost stays put and steps cleanly from spot to spot, no sliding, shimmering or flipping; is the half-cell step (1.2 m) and the 15 degree turn too coarse or too fine?
- [ ] Quick flick of the view: the ghost does not lag behind; slow small moves at a border never flicker
- [ ] On slopes and uneven ground the new floor sits sensibly (its height is the ground's at the snapped spot)
- [ ] Stairs and roofs face away from you, a wall aimed at the middle of a cell faces you, aimed near an edge takes that edge; walk round a cell: nothing seems to spin by itself. Is it what you expect?
- [ ] Mouse wheel turns the piece one step a notch (also with your mouse's free-spin and a trackpad); = and - zoom; Aim + wheel picks the piece; Alt + wheel the hotbar
- [ ] Stand still, sprint, jump for minutes: the hammer stays in your hand
- [ ] Hold the middle button: the build wheel; scroll while holding; let go picks. A quick click does nothing outside a match and pings in a Battle Royale match; H still swaps the shoulder
- [ ] Rebind `build_wheel` in the controls screen if offered: the hint follows
- [ ] Placing: the piece drops into place with a small overshoot and a puff of dust, never a gap where you stand; many quickly in a row stay readable; Cartoon, PS1, Realistic; with "Reduce motion" on there is none; a second player sees it too, and nothing animates when joining or walking back to a base
- [ ] Wheel: floor at the bottom, roof on top; E holds it open with nothing to use, and doors, vehicles, loot still come first (indoors too)
- [ ] In a match with the hammer out: holding E over a downed team-mate revives, no wheel
- [ ] On a raised floor, stairs and walls are offered at that floor's height past its edge; looking steeply down still offers below; first and third person, no flicker at the edge
- [ ] Is the lost "grows over its build time" look missed (a metal wall is still weak for its first seconds)?
- [ ] First person: the hammer's jolt goes with the placement. In third person and on other players there is no swing (none exists): is one wanted?

## Hammer: the ghost explains itself ([#2429](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2429))

In a window (`--world fixture`), hammer in hand with 60+ planks, some stone and metal, third person and first person:
- [ ] Mouse: look at the ground → a faint grid of cells round the ghost, fading out, the aimed cell's border a little stronger; it is calm, the ghost stays the main thing, on grass and on snow (`--date 2027-01-20`), by day and at night (`--time 23`)
- [ ] Stairs: turn with R → the white arrow on the cell's floor turns with the climb direction and points up the stairs; roof: a double-headed arrow along the ridge; wall, window wall, door wall, half wall, floor, pillar: no arrow, and R still does what it did
- [ ] On a raised platform chain floors out (as the entry below): the ghost is green "Solid" with a nearly full bar for the first three, yellow "Weak" for the next two, orange "Last one" with a sliver of bar, then red hatched with a cross and "Nothing holds it up" at the ghost; the centre line does not repeat the reason
- [ ] Stone (span 4) and sandbags (span 2) walls and metal (span 10) floors: Last one comes after about their own span, not wood's
- [ ] Refused for another reason (too far away, into the ground, too few planks) → the reason is at the ghost with the cross, the ghost hatched; look at the sky → no ghost, the reason is on the centre line as before
- [ ] Hold Aim over a piece you built (take back) → grid, arrow and ghost vanish, the take-back outline and tag take their place (see the take-back entry below)
- [ ] Read it without colour in mind (a colour-blind person, or the screen in greyscale): the word, the bar length and the hatching say the same thing
- [ ] Cartoon, PS1 and Realistic: the grid, arrow and tag read and look right in each
- [ ] Phone (portrait, `--mobile` layout): the tag is legible and does not cover the ghost or the buttons
- [ ] Pad: the same with the right stick; VR: the tag and grid are in the world, readable at 2 m and 6 m with the head moving, the grid does not flicker, the centre line is on the VR panel as before

## Hammer: R, travel and the pad's material key ([#2448](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2448))

- [ ] Keyboard, hammer in hand: the bottom-right key list has no "Travel R" row; R turns the piece; put the hammer away (or holster it) → "Travel R" is back and R opens the picker
- [ ] Hammer in hand: quick menu › Vehicles, and on a phone More › Travel, open the travel picker; R in the open picker closes it
- [ ] Pad, hammer in hand: Aim (LT) + D-pad left changes the material (no quick wheel opens); Aim + D-pad up taps to turn and holds to open the build wheel; D-pad left alone is still the quick wheel; the centre line with Aim held names D-pad left for the material
- [ ] VR: hammer in hand, grip-aim + R stick left changes the material, the hip-grip quick wheel still opens without the hammer Aim; the wrist menu's Travel opens the picker
- [ ] Phone: the key list shows no Travel pill with the hammer in hand, and More › Travel still works

## Hammer: take back mode ([#2434](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2434))

In a window (`--world fixture`), hammer in hand with planks, a few pieces built (a wall with floors on it), third person and first person:
- [ ] Mouse: hold B, wheel or Q / E to the fifth choice "Take back" (set apart from the four materials, with its turning-back arrow) → the 8 sectors dim and the middle says what it does; let go → the ghost goes, the piece you look at gets a red frame and tint with "Take back" and "+5 Wood planks" over it; the centre line says TAKE BACK MODE and how to build again
- [ ] Look at a wall that carries floors → the floors get thin orange frames and the tag says "2 pieces will fall, lost"; in a Battle Royale match it says what share is left as rubble
- [ ] Use → the piece is gone, the planks come back (the fallen floors give nothing); look at nothing → Use does nothing, builds nothing; R does nothing
- [ ] Look at someone else's piece (two players) or from too far → a thin grey, hatched frame with a cross and "That is not yours." / "Too far away."; Use takes nothing
- [ ] Open the wheel in the mode → it opens on "Take back"; choose a material and let go → the ghost is back, same piece; Esc in the wheel leaves the mode as it was
- [ ] Put the hammer away (another slot, holster) and take it out again → building as normal, no mode; leave it idle in the mode for 10 s → the hammer stays out
- [ ] Aim + Use still takes back your own piece, now with the same outline and tag while Aim is held; Aim + wheel and Aim + R still pick the piece and material
- [ ] Pad: hold D-pad up, D-pad right to "Take back", let go, A / Use → as above; VR: hold R stick up, L stick right to Take back, the outline and tag in the world are readable at 2 m and 6 m
- [ ] Phone (portrait, `--mobile`): the wheel fits (five choices), the tag is readable; the Aim + Use shortcut is the phone's way if the material row cannot be stepped by touch (not verified)
- [ ] Cartoon, PS1, Realistic, day and night: the red frame reads on grass, snow and against walls, the orange frames and grey hatched one look different from it; in third person the tag does not hide the character's head

## Hammer: floors chain out in the air ([#2398](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2398))

In a window (`--world fixture`), hammer in hand with 60+ planks, a raised platform (two pillars on the ground, two floors on them), standing on it:
- [ ] Mouse: at the platform's edge look level, then down past the edge, then at the last floor near its edge; press Use each time and walk forward → the green ghost sits on the next cell each time and Use builds it; after 6 floors it turns red ("Nothing holds it up") and the ghost stays on the next cell, not somewhere odd; the ghost does not flicker between cells while you turn your head slowly
- [ ] Mouse: look steeply down past the edge → the cell beside the platform on its storey, not a floor on the ground far below; look at the ground well away from any structure → a new grounded floor as before
- [ ] Mouse: with a wall, stairs, roof or pillar in hand look at the sky from the platform → nothing odd (a wall on the edge of the last floor, or red); aim at a wall you built → unchanged
- [ ] Pad: the same with the right stick and the D-pad (right: piece, up: turn) → the same cells, no jitter from the stick's small drift
- [ ] VR: the same by head or controller aim → the ghost follows without jumping between storeys
## Concerts: the lead as in a video (branch feat/motion-play)

At a concert with a real CD playing, Python and the models of `tools/video-track.py` installed (`concert/tracked-performance`):
- [ ] The desk's Songs tab, New song, on a real server you joined: Paste a YouTube link, turn "Track dance and lips" on, Add, then add a second song at once → both burn in turn, the bar and the chat say how far, the songs join the set, and Setup, Singer's moves has the first one's dance and lips (#3000)
- [ ] The same with a pad (New song, Paste, the toggles, Add), in VR with the ray, and with File… for an mp3 of yours → every control is reached and the song arrives for everyone
- [ ] On the Linux server, once it runs a release with #3155: add a song with "Track dance and lips" → the tracking starts right after "Burnt", or the desk says what it waits for; it runs once, and the song gets its dance and lips
- [ ] Dance a duet with the singer (#3155) → while you two walk the stage their free arm swings low and sweeps up, natural beside your own
- [ ] `/concert track <link>` of that song's live video, then `/concert cue dance tracked`, `lips tracked`, `stage tracked` one by one → each part looks like the singer in the video and in time with the music; every gap goes over to the game's own with no snap
- [ ] The same with two or three short clips → only those moments are the video's; the feet do not skate, the lead puts the hand microphone away at the hip and sings into a headset, both hands free; with the dance back to default they take it out again
- [ ] The same with a video whose hands are seen, tracked after `--get-models` → the lead closes fists and opens hands with the singer, the hand microphone still sits in a closed fist in a song without a track; in the desk a hand is a disc (fist) or a ring (open)
- [ ] `/concert cue extend on` with the dance tracked → the gaps play more of the singer's own moves: believable, on the beat, no snap where they join, no stretch that is seen to repeat; compare with `extend off`
- [ ] Stage tracked with backing dancers beside the lead → they step aside and nobody walks through anybody; the cameras keep the lead in the picture

## Northern lights ([#2945](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2945), PR [#2947](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2947))

`/time set 23:45`, `/weather clear`, `/weather aurora strong` (or `weak`), then `/weather auto`:
- [ ] Stand by a lake for a few minutes, strong then weak → the curtains move slowly and never jump; strong is green and overhead, weak a red glow to the north
- [ ] In a town with walkers → now and then somebody stops off the road, looks up for a while and walks on; ask one of them about the sky
- [ ] In the headset → they stand far away behind the mountains, the same in both eyes, and the frame rate holds
- [ ] From the shuttle on a winter night → a glowing ring round each pole, no seam while climbing through 20 km

## Realistic lakes mirror the shore out of the picture (PR [#2959](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2959))

Realistic+ with Reflections on:
- [ ] Drive a boat fast along a shore with houses, looking down at the water, then turn on the spot → the mirrored shore glides along with the real one, no jump or pop, no stutter every 15 m
- [ ] Travel to a lake under a steep slope (Bettmersee) and look down at the water at once → its reflection is right within a few seconds of the land being there
- [ ] Switch Reflections off and on in the settings → only the sky is mirrored, then the shore again

## Realistic people ([#309](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/309))

With the style on Realistic+, then Realistic−:
- [ ] Third person: walk, run, crouch, sit in a car, ride a bike, dance, hold a few items → no skin through the clothes, hands closed round what they hold, no jump between the distance levels
- [ ] Change the style in the settings while people are around, both ways → everybody changes figure at once, nobody is left grey or broken
- [ ] Talk, smile, blink (emotes, voice) → the lids, the mouth and the brows move; look at faces from 1 m in evening light

## On foot: starting, stopping and sharp turns (PR [#2873](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2873))

Speeding up is the same in every compass direction now; at a slant to the world's axes, and in a 90° turn from one axis to the other, it was up to 41 % quicker:
- [ ] Run, stop dead, start again and turn sharply (90° and back), facing north, then north-east, by keys, by pad and in the headset → it feels the same facing either way, answers at once, and is not sluggish or slippery
- [ ] Press at a slant along house walls that stand at any angle, walking and running → you slide along them and never stand still

## Realistic light, sky and effects (PR [#2735](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2735), [#2731](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2731))

- [ ] Settings › Video › Realistic graphics in Realistic+, each row from its lowest to its highest with the mouse, then a pad → the picture changes at once, no flicker or black frame, and the preset says Custom; a preset moves every row; restarted, all is as it was; in Cartoon the page's button is greyed out ([#2800](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2800))
- [ ] The same page in VR with the laser → rows readable and easy to hit
- [ ] On another graphics card (AMD, Intel, an old one), pick Realistic+ and restart → "Keep Realistic+?" counts down from 15; left alone, the game comes back in the former style by itself and says so, also with a black picture. If it was black: the card, the driver version and `logs/godot.log` go into `docs/notes/styles/realistic-plus.md` ([#2940](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2940))
- [ ] The same question with a real pad: left and right choose, A answers, B goes back; in fullscreen the game returns to fullscreen both times
- [ ] Realistic+ with Upscaling on Quality, FSR 1 then FSR 2, walk and drive through grass and trees → which one smears or shimmers less; that one should be the default
- [ ] A game with no settings.json on another graphics card → the page names the card, and its suggested preset holds a good frame rate in Realistic+
- [ ] Realistic−, walk and look around for ten minutes in fast time → the sky, clouds and shade change smoothly, no jump in brightness at sunrise, sunset or moonrise
- [ ] Realistic− in a headset → the sky and clouds sit still and agree in both eyes, with the frame rate held
- [ ] Realistic+, a sunny day near noon: look at the sky on foot, then take off with a paraglider near a south slope and circle → no pale dots or white balls from the ground; within 5 seconds of flying the rising specks show where the air lifts, and they go again after landing
- [ ] Realistic+, clear noon: walk into a forest, along its edge and out again, then drive a road through it → inside the shade opens up slowly and unnoticed, at the edge and outside nothing brightens or pumps (PR [#2918](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2918))

## Concerts: recording the camera on air ([#2833](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2833))

At a concert with a real CD playing (`--concert 11 --time 22` on the real tiles):
- [ ] Record two or three minutes from the desk's Live tab, stop, play the MP4 → picture smooth, colours as in the program view, the music clean (no crackle or gaps) and in time with the beat and the singer's mouth
- [ ] While recording, talk in voice chat, walk about and far from the stage, turn your own concert volume down → the file has the music alone, clean and at one level: no crowd, echo or voices (#2886); the game itself sounds as before
- [ ] Press Record and Stop with a pad and with the VR laser; in VR, the REC mark is readable and not in the way

## No saved data lost silently (PR [#2681](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2681), [#2679](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2679))

In a window, on real tiles, Multiplayer › Host...:
- [ ] Drop an item, leave to the title → "Saving your server's world" for a moment at most, then the title; host again on the same port at once → it starts, the item is still there
- [ ] Drop an item, close the window with its X while hosting → the window goes without the system calling it frozen, no Godot process is left after a few seconds; host again → the item is there

## Village dressing and vineyards on the Earth world ([#2676](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2676))

On the default Earth world, real leaves, Cartoon:
- [ ] Walk, then drive, into hedges, garden walls and fences in Chéserex (`--at 2502840,1140197`) → you stop where the piece is drawn, nothing invisible in the way, gates let you through
- [ ] Walk along and jump off the terrace walls on the Corniche (`--at 2546522,1149226`), then walk a vine row from end to end → walls hold you, vines appear without a visible pop and stand on the ground
- [ ] The same walls online with bots about → a bot goes round or stops at them, never through

## Realistic vines, hedges and terrace walls ([#2885](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2885))

On the default Earth world, Realistic+ (`--style real+`, July):
- [ ] Walk a row at Lavaux (`--at 2546522,1149226`), then fly low over the slope → no pop and no edge where the rows change detail (about 22, 62 and 120-220 m), the posts and leaves do not shimmer
- [ ] The same in the headset (Realistic−'s lighter rows) → leaves do not double between the eyes, the frame rate holds

## Realistic water (PR [#2797](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2797), [#2792](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2792))

- [ ] Realistic+ at Cully or Lavaux, swim out from the shore and dive → clear over the stones, blue-green further out, no jump in colour as the camera goes under
- [ ] The Aare at Bern or a stream in the mountains → ripples run downstream; white water only where it is steep
- [ ] Fly from Thun to Brienz → Brienz more turquoise than Thun, no line where near water meets far water
- [ ] Realistic− in a headset, standing at a shore and with the head at the surface → both eyes agree, no swimming reflections, frame rate held

## Town paving graded between street and facade ([#2673](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2673))

- [ ] Walk the pavement in Renens (`--at 2535365,1154878`), Servette (`--at 2499506,1118630`) and Cully (`--at 2545561,1148901`) from the street to the shop doors → an even slope, no hump to climb, no grey bank at the street's edge, doors and steps where they were
- [ ] Drive slowly onto a paved forecourt there, then online with a second player watching → the car rolls on the ground both see, no bump at a leaf's edge
- [ ] The same walk with `--nopavinggrade` → the old humps come back (the switch works)
- [ ] A parked car on a forecourt or yard there → stands on the paving, wheels neither in the air nor in the ground
- [ ] A structure and a planted flag saved before this PR on town paving, loaded under the earth frame → they stand on the ground, and they do not move again on the next load

## Concerts: camera work, Steadicams, the singer's footwork, screen effects ([#2597](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2597))

At a pop or rock concert with a CD that has a vocal analysis (`--concert 5 --time 22` on the real tiles):
- [ ] On the desk's Live tab, pick a screen effect with the mouse, then with a pad (D-pad to the button, A), then in VR with the laser; `/concert cue fx <name>` too → every stage screen shows it for everyone (a lone centre wall too), "Auto" hands it back to the show
- [ ] "Concert screen effects" Off / Gentle / Full in the settings → Off leaves the camera picture clean, Gentle never flashes or distorts a face
- [ ] `/concert camera take 6` (a Steadicam), walk it round the singer with keys, then a pad, then in VR → it moves like a carried camera and the black-clad operator walks behind it; leave it mid-walk → the operator carries on from there with no jump
- [ ] Watch the singer through a whole song from the crowd → the walk reads as a person's (no sliding, no hurrying, no stop-start), stage moves come at sensible moments and the microphone stays at the mouth while the voice is heard
- [ ] Watch the program feed (`/concert camera view`) for a few minutes → no cut is jarring, the lead turning to a Steadicam's lens reads as playing to the camera
- [ ] Walk onto the deck of a running show (`--concert 5`), stand in a Steadicam operator's way, then walk straight at one, then crowd one against a corner with two or three players → the operator steps aside early and walks round, never through anybody, no twitching left and right; squeezed, they stand and another camera takes the shot
- [ ] The same online, with the player on one client and watched from another → the operator keeps off the player on both (their places may differ a little between peers)
- [ ] Watch the flames, gerbs and jets at the deck's front from the crowd (`--concert 18`, and the thrust `--concert 16`) → the show's people play from behind them, the catwalk's mouth is open, nothing looks empty or odd
- [ ] Watch the singer on a fast CD (150 bpm up, a hardstyle too) and on a slow one → a bounce on every beat, more in choruses and drops, little in verses and breaks, none in a ballad; it reads as a person moving to the music, the face stays framed in close shots, no jerk at a section change, a seek or a new song
- [ ] Watch close shots of the singer while a musician plays upstage, a Steadicam operator stands at the side, then two artists stand level (`--concert 5 --time 22`) → the picture widens only for the two level ones, without the zoom pumping; join as guest, take a camera (`/concert camera take 2`) and sing → never widened for you

## Realistic car bodies ([#310](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/310), PR [#2806](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2806))

In Realistic+, then Realistic−:
- [ ] Get in and out of an RX-7, an Evo VII and a Yaris and drive each in the cockpit view, by keys, pad and wheel → the doors swing clear of the body, the view over the bonnet and the mirrors is free, nothing of the body shows inside
- [ ] Lights on in a car with pop-up lamps, roof down in a Roadster → the lids come up, the lamps glow, the roof folds with no piece left behind
- [ ] Crash one until it burns → the wreck is black all over
- [ ] Sit in one in VR → the roof, pillars and dash read as a real car's at arm's length
- [ ] Walk a street full of parked cars on the real map → no two cars look broken, no stutter when new models come in

## Concerts: dance with the artist on the stage ([#2888](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2888))

At a pop or rock concert (`--concert 5 --time 22` on the real tiles) with a CD that has drops:
- [ ] Walk onto the deck and press E near the singer ("Dance with ...") → you dance their moves, they walk over, and it reads as two people dancing together, not two copies side by side
- [ ] Watch the glances and a drop from the front rows → the eye contact, the face-to-face wind-up and the jump land with the music
- [ ] The same with a pad (Y) and in VR (the pad's interact, and the wheel's Duet): the prompt shows, walking off ends it; in VR the lead looks at you and nothing moves your view
- [ ] Watch the big screens (or `/concert camera program`) through a glance and a drop → the pictures cut with the duet, never crop one of you, and the changes feel like a director's
- [ ] (#3058) In third person start a duet and stand still through a song → the two of you walk the stage together, sometimes going round each other; being walked is comfortable, never a surprise at the deck's edge, and one of you now and then dances behind or ahead in a way that reads as meant
- [ ] (#3058) While being walked, push the stick (pad, then keys) → yours at once; let go and walk back to the lead → after a couple of seconds you are taken along again
- [ ] (#3058) In first person and in VR → your view is never moved; the lead steps round you, in front and near, without crowding the headset view
- [ ] With two or three players dancing, and one of them watching another from a second client → everybody in unison, the singer with one of them

## Bags on the sidewalk people (issue [#2693](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2693))

In a city on real tiles, Cartoon (walkers on):
- [ ] Walk among the people → packs sit on backs with their straps over the shoulders, side bags on the hip under their strap, handbags and shopping bags held by the handles in the right hand; nothing floats, sinks in or sits on a chest
- [ ] Follow somebody for a while → a carried bag swings a little with the step and does not cut into the leg or a skirt; a child's school satchel reads as large but not absurd
- [ ] Step back past 40 m and in again → the bag does not pop, move or change at the near/far switch

## Downloading a region in the game (PR [#2688](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2688), [#2680](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2680))

On a copy without that region (`--chunks` and `--data` on an empty folder):
- [ ] Title › map, Small around a village, Download → the bar runs through "Cube heights" to "Cube region files", then the marker says real terrain is ready; start a world there without closing the game → the real village
- [ ] Start a download beside a region you are standing in and keep playing → the world around you stays whole, no holes or wrong ground
- [ ] Stop a download half way, open the map again → its tiles are not called ready; Download again → it finishes them

## The phone's hologram map (PR [#2553](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2553), [#1827](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1827))

On real tiles, Cartoon, in a window (`--goto Grindelwald`):
- [ ] Phone › Map, press H (or the bar's 3D) → the phone lies flat, the camera tips over your shoulder onto the relief in about 0.3 s, no slow dolly; H again → the flat map
- [ ] Real mouse: drag across the relief → it turns, a window's width is about 1.5 turns, the feel is neither twitchy nor sluggish; the wheel zooms about the point under the pointer, a notch is half a step; a click picks the nearest place or a spot, its card follows it; Travel → the curtain, then you are there
- [ ] Walk with WASD while it is up → the body walks, the hologram stays over the phone without shaking
- [ ] A real pad: right stick x turns, y zooms (and does not turn the view), D-pad moves, A picks then travels, X centres on you, Y back to the flat map, B back
- [ ] Zoom in to the two closest steps at Grindelwald (about 11 and 4 km across) → ridges, gullies and the valley floor show, the contour lines spread up the walls, no smooth bowl; the first step in may take half a second to sharpen (the tiles are read). Heights stay ×3 at every zoom (the owner's choice)
- [ ] PS1 and Realistic (`--style ps1`, `--style realistic`) → still reads as a relief; a fursuit (`--fursuit fox`, also bear, dog, bunny) → the relief stands a little ahead of the phone, about the size it is without a suit, the head at most at the picture's edge
- [ ] Headset: the Map app on the phone in the left hand → the hologram stands 20 cm over it; grip it with the right hand and go round → it turns with the hand; grip and move the hands apart → it zooms; touch the relief with the right index → a place is picked, the glass says "Travel to …", its tap travels; the glass's Hologram button turns it off
- [ ] Headset: the wrist ring's *3D map* and the wrist menu's *3D map over your phone* → the phone opens on the Map with the hologram
- [ ] Touch (an Android phone): the glass's Hologram button; one finger turns, two pinch, a tap picks, the card's Travel goes
## Touch UI ([#2173](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2173))

On a real phone, landscape (the PR was only checked on desktop `--mobile`).
- [ ] Title, Settings (every tab), Multiplayer, Solo, Character → every button, tab, dropdown row and toggle is hit with a thumb on the first try; text reads at arm's length.
- [ ] Slider (volume) → drag with a thumb; the grabber is easy to grab and the page still scrolls by dragging the rest of the row.
- [ ] A phone with a notch / punch-hole → no menu content under it or the gesture bar (safe area).
- [ ] Multiplayer list → server name and ping are readable, star / edit / remove are separate targets.
- [ ] Settings and Multiplayer are not cramped: note any page that needs too much scrolling or any text still too small (#2173).

## Blue Fire coaster (PR [#2586](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2586), [#2585](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2585))

Fun world, west of the avenue:
- [ ] A whole lap in first person, then third (V) → it feels like the real ride: the launch's push, smooth transitions, no jerk or stutter; the third-person camera never goes through track or supports in a way that bothers
- [ ] On a pad: board and get out with interact, look round with the stick, the rumble at the launch and in the bottoms of the drops
- [ ] In VR: a grip boards, the head sits at the rider's eye, a whole lap is bearable (loop, corkscrews, roll); say if a level-horizon option is wanted
- [ ] The sounds: wheel roar rising with speed, the launch's whine, the brakes; heard from the platform and from the seat

## Saved looks in the Character menu (PR [#2551](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2551), [#2550](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2550))

Character menu (P on foot, or Start › Character), Look tab, scroll to "Saved looks":
- [ ] On a pad: D-pad / stick down from the last option row reaches Apply, Delete and "Save current as..." in a sensible order, A presses them, B closes the name prompt and the confirms; after a delete focus lands on "Save current as..."
- [ ] In VR: the laser presses Apply, Delete and Save, the name prompt takes text (keyboard or the VR keyboard) and its buttons are big enough to hit
- [ ] Save a look, change the parts, Apply it → the option rows, the preview and your figure online all go back to it; restart → it is still listed
- [ ] Run `tools/refsheet/.venv/Scripts/python tools/refsheet/refsheet.py <name> <photo> --install` with the menu closed, then open it → the installed look is listed and Apply works; with it open on another tab, switching back re-reads the file
- [ ] A long name (24 characters) and a name that exists → the row does not overflow; saving over it asks first

## Fass 90 (draft PR [#2493](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2493), [#2489](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2489))

In a window, Cartoon then PS1, `/give` any Fass 90 (or search "Fass 90" in the catalogue):
- [ ] Aim with the olive Fass 90 in first person → the rear ring and the front sight sit on the crosshair, the picture is not hidden by the gun
- [ ] Aim with a precision one → the scope view as the hunting rifle's; fire, lie at a range lane → the muzzle flash and the shot start at the barrel's end
- [ ] Third person, walking, aiming and lying at a lane → both hands on the grip and the handguard, nothing through the body
- [ ] Aim a precision Fass 90 or the hunting rifle (mouse, pad, touch), at 16:9 and ultrawide and in a narrow window → one round scope picture, the crosshair on the spot the shot lands, readable on sky and on forest; binoculars still show two circles; in a headset nothing new appears
- [ ] On a pad and in a headset → grabbing and holding it feels the same size as the other guns; the pink, orange and white ones read well outdoors

## Lyric mood in the faces and moves ([#2552](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2552), phase F)

At a concert (and dancing by a radio) playing a real sung CD that has lyrics, Cartoon then PS1:
- [ ] Watch the singer and the dancers through a verse and a chorus -> faces suit what is sung (soft on love, sad, effort on anger, serene on calm words), and do not flip back and forth
- [ ] The moves and camera cuts on a section of calm or love words -> gentler than on a loud one
- [ ] Pick "Calm" on the wheel's "Faces: happy" page (pad and VR too) -> it blinks, reads as serene, not asleep, not smug; another player sees it

## Concerts: emoji over the crowd for the words sung ([#2552](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2552), phase D)

At a concert playing a CD that has lyrics (`/cd analysis` counts them), Cartoon then PS1:
- [ ] Stand on the floor, then in a stand → faces, hearts, stars or "!" rise from heads when the words are happy, sad, loving, angry and so on (never zzz: bored is off); they read at a glance, the stage stays visible, and nothing shows between songs or on a CD without lyrics
- [ ] The light desk (E at the console) → Lights → "Lyric emoji" down to 0 and back with mouse, pad and VR → the crowd and the screens stop and start again for everyone
- [ ] In a headset → the emoji face you in both eyes, none stuck to your face
- [ ] A real burned CD with lyrics → emoji rise on the side screens and the centre wall with the words, from the far stand too; the screens' own content and the singer's face on the camera clip stay readable
- [ ] In a headset, near and far from a screen → the screen emoji sit on the wall in both eyes, no flicker
- [ ] A set with an imported MVR video wall playing a video → the emoji rise over the video, none behind it or outside it

## Concerts: dancing in time with what is heard, moods ([#2501](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2501), part A)

At a concert with a CD that has a vocal analysis:
- [ ] Stand 100 m from the PA, dance (E) and watch another dancer and the stage's artists → the bodies land on the beat you hear, not 0.3 s before it; walk towards the stage and back: nothing jumps.
- [ ] Dance to a song whose tempo is under 70 or over 150 bpm → nobody runs a slow sway at double speed or a fast pump at half; moves do not repeat twice in a row.
- [ ] A sad (minor, slow) verse then a loud chorus → faces go from sad brows and shut eyes on long notes to a grin; the lead singer's lips still follow the voice.
- [ ] The artists on stage dance the song's own style (a rock song at an electronic night) and calm down in quiet parts.

## Concerts: the rock band plays its instruments ([#2560](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2560))

At a rock concert (`--concert 14 --time 22` on the fixture world), close to the stage:
- [ ] The guitarist's fretting hand is closed round the guitar's neck (no gap, no fingers through it) and the other hand strums over the body near the bridge; the guitar rests against the body, its face towards the audience.
- [ ] The bassist holds the bass the same way, and both sway on the beat without the instrument leaving the hand.
- [ ] The drummer sits on the throne (not on air), and the sticks strike the snare and the hi-hat on the beat, lifting between hits; no stick goes through a drum or a cymbal.
- [ ] Watch from the front, both sides and behind, near and far: no instrument floats beside a hand, no arm bends backwards, nothing clips through a body.
- [ ] A camera filming the lead widens to show a second artist who walks into the frame, and eases back when they leave.

## First person: the face mirror (PR [#2497](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2497), [#2495](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2495))

In a window, first person, a Faces page of the emote wheel (hold B):
- [ ] Pick a face → a small mirror slides up at the bottom left showing your face (and hearts, zzz... over it); it stays while the face lasts, about 2 s after, then slides down; picking another during that brings it back up smoothly
- [ ] Wave, then a dance off the wheel, then E by a playing radio → the mirror shows the gesture from the waist up, the dances head to feet, for as long as they play; pick a face while dancing → it zooms in on the face, then back out
- [ ] Settings › Gameplay › Emote window off → no window for a face, an emote or a dance; on again → it is back, and the choice survives a restart
- [ ] Walk, run, jump and turn with the mirror up → the face stays still in it, only the shoulders move
- [ ] With the chat open and the hotbar showing, the health bar low → the mirror covers none of them (a chat line may pass over its corner)
- [ ] At night and against a wall, in snow → the face still reads; switch to third person (V) with the mirror up → it is gone at once; get in a car → gone
- [ ] On a phone (or `--mobile`): the window sits above the left stick, inside the notch's safe area, and the stick still works under the thumb; try the left-handed layout (its action keys are at that corner too)
- [ ] On a big-eared or big-headed fursuit and with a hat → the head fits, nothing cut off (the effects hide inside a big suit head: known, `avatar/head-fx`)
- [ ] In VR → nothing appears and the face effects do not show over your own head

## Conversations with errand givers (PR [#2506](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2506), [#2345](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2345))

In a window, Cartoon, `--world fixture --pois fixture --givers fixture` (offline or a server with the same flags), then on a real region:
- [ ] Talk to a giver, pick Chat (3 or C) → "Hmm." only for a moment, the line written out word by word, a question about the same thing, three answers that read as a friendly, a curious and a blunt person; 1-3 answer, 0 / Esc / B go back to the errands
- [ ] On a pad: D-pad moves between the answers, A picks, B goes back to the errands and then leaves; the hints read A and B, not keys
- [ ] In VR: laser and trigger on the same panel's buttons; the text is readable at arm's length
- [ ] On a phone: touch the answers; the panel does not hide the thumbsticks
- [ ] Walk up to a giver and wait 3 s, then talk → the first line is there at once (a model, not the written line)
- [ ] Two players at one giver: the second sees the same line; both answer at once → one is told "Somebody else answered first."
- [ ] A second player, minutes later, at a giver somebody chatted to → its first line is another one and the model has been told what was said before
- [ ] With the model set to `local` and downloaded: the first talk after the game start is not stalled, and no error shows while the model loads
- [ ] Read a few talks with Gemma (the prompt and model changed after the owner's comparison) → in character, about one thing, no made-up figures, the answers sound like the visitor
- [ ] Talk in the first seconds after the start with `local` → a written line at once, not "Hmm." for 6 s; a minute later the model writes
- [ ] On a graphics card with 6 GB or 8 GB, the game in Realistic at full screen → the model loads beside the game, no stutter; on a card with less than 4.5 GB free → written lines and no error
- [ ] An hour of play with many talks → the computer's memory use by `llama-server` stays near 5 GB
- [ ] A giver of a news-following kind in a canton with news ([#2689](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2689)): on its third turn it answers you, then brings the news up in one short remark with no figures; the full line only when you ask; afterwards it goes on with something else
- [ ] A whole talk of six turns with a model, in the game: every answer you pick gets a reply, and the goodbye answers your last one
- [ ] Another player near the giver (not in the chat) sees its line over its head, and not with the player on the chat's ignore list

## Relief driver errands, trains (PR [#2449](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2449), [#2394](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2394))

In a window on a server with the train lines (or offline with `--transit-dir` T1's lines), Lausanne (`--at 2537950,1152050 --date 2027-07-15 --time 12 --occasion none`):
- [ ] Talk to the station master (E / pad Y / a VR hand) → beside the daily cards, "Relief driver: the <line> to <destination>", "The <line> to <destination> leaves in N min" (4-15, no clock time), the platform and track named, "Up to CHF ..." on the card
- [ ] Take it → stamped; the tracker points to the platform; the train no longer comes in as an AI train
- [ ] Put a train on the platform's track, stand in the cab → the HUD offers the held trip first; Z, the pad's D-pad up and the VR desk's service poke each take it
- [ ] Drive it to the card's stop (the doors at each stop) → the trip ends there, the sheet shows, "Relief driver: N / 100, CHF ..." and +3 reputation in VD
- [ ] Take another card and do not drive it → about 90 s after the departure: "a substitute drives it. The card lapsed.", no pay, the AI train runs again
- [ ] On the full-map server, a station outside the Lemanic region (Zurich HB, Bern) → its station master offers relief cards on the real lines there

## Story runtime: the next point and co-op (PR [#2453](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2453), [#2445](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2445))

In a window, Cartoon, `--date 2027-07-15 --occasion none`, the test chain (`--world fixture --chunks fixture:flat --story-test`, offline or a server with the same flags):
- [ ] At the spawn → the tracker reads "Next: Arrival · the spawn", the compass and the on-screen marker in glacier blue (not amber), a blue diamond on the map (M); track a normal quest → it turns amber and the story's marker stays on the compass in blue
- [ ] Walk 40 m east into the marker → "Mission started", the talk and the cutscene complete by themselves (stubs), CHF 20, a toast "Edith calls"
- [ ] Lost and found, then walk 150 m away → the tracker warns in the warning colour; 10 s later "Mission ended: you left its area", the marker back
- [ ] Two players in a party on a server, the second behind in its chain, helping the first's Lost and found → an invite "Count this mission for you too?": answer it on the pad (quick menu, Start) and in VR (wrist menu › Invites) → yes counts it, no or waiting 2 min does not
- [ ] Night walk before 21:00 → the line and the marker say "from 21:00", walking in tells you once and nothing starts; `/time set 21:30` → it starts

## Story cast and phasing (PR [#2484](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2484), [#2483](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2483))

In a window, Cartoon, `--date 2027-07-15 --occasion none`, the test chain (`--world fixture --chunks fixture:flat --story-test`):
- [ ] Walk to Edith at the first marker → she stands there, turns to you within a few metres, blinks; no collision when you walk into her
- [ ] Arrival's second step → the red RUPPEN helicopter circles over B high up, rotor turning, the name readable on the boom with binoculars
- [ ] Night walk at 21:30 → Sepp walks after you from the start, runs when you are far, stays beside you; no foot sliding that looks wrong
- [ ] Two players, not in a party, the second standing at B while the first plays Arrival → the second sees no helicopter; in a party and joined to Lost and found → both see Corinne and the tin at C
- [ ] Bettmeralp with the region built (step 6 builds it on E:), 15:00 (`--time 15`) → Anna on her bench on the Beiz's terrace with choughs pecking at her feet; the bench and Anna on the ground, not floating or sunk; Edith at the door

## Story systems (PR [#2663](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2663), [#2662](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2662))

The test chain (`--world fixture --chunks fixture:flat --story-test`):
- [ ] Finish Arrival with sound on → the phone rings with the invites' chime, F2 answers, Edith's voice comes from nowhere in particular
- [ ] The same call on a gamepad (Start menu › Invites) and in VR (wrist menu › Invites) → answers and declines; the caption is readable in VR
- [ ] The same call on a phone (touch) → the card can be tapped
- [ ] Night walk with Sepp, walking and running → his rope hangs from your harness to his and does not cut through either body; his lines do not get in the way of walking
- [ ] After "Hand it in", Journal › Quests → "Start the story anyway" with the pad and in VR

## The prologue (PR [#2661](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2661), [#2659](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2659))

How it feels to play is the playtest's (`tools/playtest.sh story`, five scenarios). Here what only another device shows:
- [ ] Gamepad, "Ankunft" from the platform to the title → every talk, answer and skip by the pad; the cable car boarded with it; no prompt names a key
- [ ] Gamepad, "Fundbüro" → the phone's camera, its lens and the shutter for the old photo by the pad
- [ ] VR, "Ankunft" → the cutscenes on their screen in front of you, nobody's face cut off; the lines and the answers readable; the black between two cutscenes is not a lost picture
- [ ] VR, "First errand" → after the cutscene at the ridge you stand on the way down, looking down the valley, without a lurch; Sepp's rope from your waist
- [ ] VR, "Fundbüro" → the 1957 print fills the cutscene screen; the photo taken with the phone in the hand
- [ ] Phone (touch), "Ankunft" → answers tapped, Skip tapped twice, the captions not under the on-screen buttons
- [ ] Two people, one helps in each mission → the helper is in the cutscenes, comes along to the way down after `p2-down`, and is never left waiting
- [ ] Two people, "Fundbüro" to its end (no scripted run got there with a helper) → both see the print at the film lab, the old photo, Sepp and the bench; it counts for the helper too
- [ ] Two people, "Ankunft", the helper misses the cable car → told to catch up and where the friend is going; no mission of their own starts on the platform; up there they help again
- [ ] A new profile (no settings), the start map → Betten Talstation is the first suggestion and the marker is on it when that map is built

## Vehicle paths debug drawing (PR [#2447](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2447), [#2436](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2436))

In a window, a busy town with traffic at 150 or more (Geneva, `--at 2499901,1118599`), debug menu Traffic > Vehicle paths on:
- [ ] Look at a queue at a red → its lane drawn once, as solid as a lone car's way, not darker or brighter where cars queue; every car's way still starts at its front
- [ ] Watch for a minute → no hitch five times a second as before; ways follow the cars through junctions and turns, none left behind a car

## Street dwellers (PR [#2319](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2319), [#2318](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2318))

In a window, Cartoon, summer (`--date 2027-07-15 --occasion none`), walkers at their default:
- [ ] Lausanne's centre at 12:30 (`--at 2538130,1152630 --time 12.5`) → people on some benches, waiting at stops, looking in shop windows, a pair chatting here and there; nobody pops in or out while you look
- [ ] The same at 18:15 and at 03:00 → busier stops at 18:15; nobody at 03:00
- [ ] A village (Jussy, `--at 2509685,1121198`) → a person on a bench or at the stop now and then, no crowd at the shop windows
- [ ] Sit-on-bench look: the figure sits on the slats, not in the air or through them; a stop's seated waiters on the shelter bench
- [ ] A phone (Low, walkers 20) → a few; frame rate as before

## Shop fronts on Geneva's main streets (PR [#2718](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2718), [#2715](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2715))

- [ ] Servette (`--at 2499415,1118558`) with two players: one opens a shop's door, walks in, out and shuts it, the other watches from the street → both see the door move and the player go in and come out
- [ ] Carouge's side streets on foot → they look mostly residential, with a shop window here and there, not a row of shops
- [ ] Walk 200 m along a main street you have not visited → a shop window may turn plain a few seconds after you come near (no shop behind it); say if you notice it

## Shops on all sides of city blocks (PR [#3039](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3039), [#3024](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3024))

- [ ] Rue des Eaux-Vives (`--at 2501264,1117823`), walk into a corner shop at the end of the long yellow block and out again → a shop inside, and you come out on the street you came from
- [ ] A vacant shop where the facade steps back (`--at 2501369,1117436`), in by its glazed door and out again → you get in and come out at that door, not stuck in a wall (its doorway inside is 6.7 m in front of the door)
- [ ] Inside the same block, take the main door and the stairs → the hall, stairs and flats upstairs are all reachable

## Narrow shopfronts and crooked old-town rows (PR [#2452](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2452), [#2432](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2432))

In a window, Cartoon, `--date 2027-07-15 --occasion none`, interiors on:
- [ ] Lutry's Grand-Rue (`--at 2542230,1150470`), walking its length → most ground floors are shops, one after the other, each with its fascia and name; no door floats or stands half in a wall
- [ ] A narrow house's front (Lutry #287, a door between two slim windows, or the door alone under its fascia) → the fascia, the word and the head rail show proud of the wall, nothing hidden inside it
- [ ] Walk into one of block #9's new units on the bend and out again → you come out at its own door on the street
- [ ] Lausanne's old town (`--at 2537420,1152960`, the long row facing south-west) → a run of shopfronts along it, few "à louer"; none on a courtyard or lane back

## Shop units stepped down sloped streets (PR [#2421](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2421), [#2418](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2418))

In a window, Cartoon, `--date 2027-07-15 --occasion none`, interiors on:
- [ ] Lausanne's Cité below the cathedral (`--at 2537538,1152880`), facing the long block east-north-east → four shopfronts (grocery, pharmacy, butcher, boutique) at street level along the plinth, each on its own step down the street; their fascias stay under the ground floor's windows
- [ ] Walk into one of the lower units and out again → you come out at its own door on the street, not floating or buried; the next unit's door, a step lower, works the same
- [ ] A unit stepped less than about 2 m (the same block's uphill end, or Lausanne 2537_1152 #19) → its glass reaches up over the ground floor's windows, with no half-window showing over its fascia

## Night streets: shop windows after closing, facade lamps (PR [#2309](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2309), [#2307](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2307))

In a window, Cartoon, `--date 2027-07-15 --occasion none`, interiors on:
- [ ] Lausanne's centre at 22:00 (`--at 2538130,1152630 --time 22`), walking past shop units → their glass is dim, about one in three keeps a softer lit display; bars and restaurants stay fully lit
- [ ] The same street at 18:00 (`/time set 18:00`) → every shop's glass lit as by day; at 19:00 it dims, without a flicker
- [ ] A narrow centre street with no kerb lamps (Lausanne, Rue Centrale side streets) at 22:00 → LED arms on the facades, about 6 m up, light the gaps; none inside an arcade or a passage, none hanging over a lamp that already lights the spot

## Bridge lamps and street-sized pools (PR [#2379](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2379), [#2340](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2340), [#2389](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2389))

In a window, Cartoon, `--date 2027-07-15 --occasion none --time 22`:
- [ ] Walk across Lausanne's Grand-Pont (`--at 2538445,1152523`) → candelabras every ~14 m on alternating parapets, pools on the carriageway; none hanging over the edge
- [ ] Walk the street under the Grand-Pont → the deck's underside stays dark, with no glow through it; pools on the bridge reappear once you climb onto it
- [ ] Walk a steep Lausanne street uphill (e.g. Rue du Petit-Chêne) → the pools above you up the slope stay lit
- [ ] Lutry's old-town lanes (`--at 2542174,1150446`) and Nyon station's arcade footway (`--at 2507560,1137702`) → small warm pools with dark gaps between them, not a lane flooded orange

## Held faces and their head effects ([#2168](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2168), PR [#2172](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2172))

A windowed client, Cartoon (then `/style ps1`), on foot, third person; for the last two a second client.
- [ ] Hold B, page with the mouse wheel past the four emote pages → five "Faces" pages (ring dots), each slot that expression on a big-eyed face in your skin and eye colour, blinking now and then; the names readable
- [ ] Pick a dance, then a face on a Faces page → the dance goes on, the face changes, its effect shows over the head (e.g. Proud: sparkles); opening the wheel again lands on that Faces page; after about 6 s it eases back to no face by itself (the effect fading with it), still dancing; picking it again restarts it; "No face" (top of the first) clears it at once
- [ ] Same with a pad: D-pad up held, D-pad left / right pages, right stick aims, let go → as with the mouse; from the quick menu (latched) A picks a face
- [ ] In VR: hold the right stick up, aim with the right hand, page → a face is held; in one's own eye view nothing floats over the head, a second player sees the effect
- [ ] A second client looks at you from 5, 15 and 35 m while you hold Shocked, In love, Sleepy → the face and its effect read at 5 m, are still recognisable at 15 m, and are gone past 30 m; nothing in the way of the name tag
- [ ] Get hit (a snowball) and knocked out while holding a face → the grimace for a moment, the crossed eyes and stars while down, then the held face again

## Fursuit builder ([#2179](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2179), [#2178](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2178))

Character menu (P on foot, or Character on the title), Fursuit tab; headless checks saw the replication and the page's screenshots, not the hands-on feel.
- [ ] Pad: D-pad reaches every row, tabs included, down to Share; left/right on a slider steps it; A opens a dropdown, B closes it; the focus outline is always visible and the page scrolls to follow it. Add a paint layer, move it up and down, remove it, all by pad.
- [ ] Sliders by mouse: drag a colour or tune slider → the preview recolours or stays put while dragging, and the figure in the world changes only on release; no hitch on a tune slider.
- [ ] VR menu panel: the laser reaches every control; are the HSV sliders, swatches (26 px) and layer buttons big enough to hit? A slider drag works with the ray.
- [ ] Copy → paste into a chat or file and back with Paste → the same suit; a junk clipboard says "That is not a suit code" and changes nothing. Typing a code in the field and Enter loads it.
- [ ] Save as a name, restart the game → it is in the list; Load puts it on; Delete asks first. Damage `user://fursuits.json` by hand → the menu opens, the list is empty and `fursuits.json.unreadable` is there.
- [ ] Online with two players: wear a suit, the other sees it (also on a bike or a seat); change a colour → they see it within a moment; Wear suit off → plain figure.
- [ ] Bots (`/bot add` a dozen) → about one in ten wears a suit.
- [ ] Phone out in a suit with a big head and ears (third person and first person; folded, then open) → the phone is not hidden by your own head (the paws are off the hands, see the next lines). Try the Toonie dog and a tall-eared suit.
- [ ] Phone out in a suit (folded, open, tapping the screen) → the paws come off in about a quarter of a second and hang below the wrists from a short strap, a little outside; your own bare hands hold the phone, no paw through it. Put it away → the paws swing back on, no bare finger showing out of a closed paw. Judge how the hanging paw looks and moves (it does not swing on its own), in third and first person, and on a friend's suit online (their paws come off when their phone is out). VR hands are not covered: the owner's VR phone is in the real hand.
- [ ] Camera app, Selfie in a suit → a telescoping stick comes out of your hand, slides out segment by segment (about half a second) while the phone travels to its tip, which looks back at you; the selfie shows the whole head and ears, never the phone. Leave the selfie (F, Esc, put away) → the stick slides in and vanishes, the phone returns to the hand. A friend online sees the same stick on your suit. Say whether the stick's length and the lens distance feel right with the biggest heads, and how it looks from the side. A plain (no suit) figure's selfie is unchanged.
- [ ] Stand still in a suit (and look at a friend's suit online) → the tail sways slowly all the time, each suit a little differently; sit in a car, truck, bus, bike, moto, kart, chairlift, airliner seat → the tail is tucked up and short, never through the seat, door or floor.
- [ ] A suit with big ears in a low car, a cockpit and under a bus roof → head and ears (seated they are about 20% shorter) clear the roof or canopy; none pokes out through it. Say which vehicles still poke.
- [ ] Digitigrade suit in jeans, shorts, thigh-highs, knee socks, combat boots, cargo pants → the garment follows the bent leg, with no fur through it, side-on and from behind.
- [ ] The Swiss presets (Bernese, St. Bernard, Alpine ibex, Chamois, Alpine marmot, Lynx, Golden eagle, Bern bear) in the Preset dropdown → each reads as its animal and is cute; the ibex horns are big and ridged, swept back, and do not poke through a hat.
- [ ] Open the phone (any app but Camera) in a suit, mouse and desktop only → the lens swings round and down to a low angle looking up at the face, the head and eyes look down at the phone, both eyes show its screen reflected (text reads the right way round, bright, big), and the world stays visible behind (no black). Is the swing's feel right, its speed and ease, in and out? Is the reflection readable on your real screen at 1080p and 1440p, on a laptop?
- [ ] In that view, the mouse: click Contacts, Map and a list row on the near eye's reflection (the eye on the left of the picture); scroll a list by dragging; a click outside the eye does nothing. Keyboard (arrows, Enter, Esc) and pad (D-pad, A, B) as without a suit. Does the cursor feel off against the warp near the eye's rim? Travel from the Map in a suit → the "Travelling" screen shows in the eyes, the jump runs once, the phone folds at the new place.
- [ ] Others' view online: a friend in a suit opens the phone → you see a soft glint of the default wallpaper's colours in their eyes and nothing more; it fades when they fold it.
- [ ] A selfie in a suit (Camera app, F) → the arm goes out straighter, the phone further, and the whole head with its ears (the Toonie dog, an ibex, a tall-eared suit) is in the selfie; without a suit it is as it was.

## Sidewalk clutter (PR [#2298](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2298), [#2297](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2297))

In a window, Cartoon, summer day (`--date 2027-07-15 --time 11 --occasion none`):
- [ ] Walk Lausanne's centre (`--at 2538130,1152630`) → benches, green or grey bins, bike racks with a bike or two, poster columns, cabinets and post boxes on the wider sidewalks; nothing blocks a door, a crossing or a stop
- [ ] Walk Geneva's Vieille-Ville (`--at 2500300,1117350`) → nothing on the narrow lanes; benches, bins and planters on the squares; bollards either side of each zebra
- [ ] A village (Jussy, `--at 2509685,1121198`) → a bench, a bin, a cabinet or a Robidog here and there, no city pieces
- [ ] Walk and drive a car into a bench, a bollard and a poster column → they stop you, on a server too; a Robidog and a post box let you brush past
- [ ] A Quest or a phone (Very low) → no clutter drawn, frame rate unchanged; Low → it fades out at about 140 m

## Street trees (PR [#2290](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2290), [#2289](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2289), Street life S5)

In a window, Cartoon, on the western region (`--chunks D:/UnitSportSwitzerland/terrain_chunks`), `--date 2027-07-15`, your own settings.
- [ ] Geneva's right-bank quays (`--at 2500751,1118697`) and Lausanne's centre (`--at 2538515,1152445`) → trees along the wide streets in iron grates, limes and planes, two or three between lamps; none in a doorway, on a zebra, a bus stop or a parking bay; no tree standing in the road or in a wall.
- [ ] A residential street (`/tp 2499525 1118847`) and a median between two carriageways (`/tp 2537120 1152395`) → smaller trees in soil squares with a granite edge; a row down the median's middle; no tree on a tram track.
- [ ] Walk and drive into a tree in a grate → the trunk stops you, on a server too; a tree in a park does not (as before).
- [ ] Fly over a city centre at Low and High → street trees thin and turn to billboards far off like the other trees; no pop you find ugly; frame rate as before.

## Street ground: setts, paving, covers and grates (PR [#2277](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2277), [#2276](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2276))

In a window, Cartoon, summer day: Geneva's old town (`--at 2500230,1117420 --date 2027-07-15 --time 11`).
- [ ] Walk the narrow lanes of the Vieille-Ville → small grey setts in courses on the carriageway, paving slabs on the sidewalks; no shimmer or moire when you look down the lane.
- [ ] Walk a kerbed town street → a round manhole cover in a lane every 40-50 m or so, drain grates in the gutter by the kerb; none floating, flickering or cut by the road.
- [ ] Drive a car down a lane at speed and look far ahead → covers and grates fade out in the distance without popping in late close up.
- [ ] Lausanne's centre (`/tp 2538130,1152630`) → setts on the narrow streets round the Palud, paving stones on its squares.
- [ ] A Quest or a phone in Geneva's old town → setts and covers draw, frame rate as before.

## Swiss street lights by settlement class (PR [#2260](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2260), [#2252](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2252))

In a window, Cartoon, on the western region (`--chunks D:/UnitSportSwitzerland/terrain_chunks`), `--date 2027-07-15`, your own settings.
- [ ] Walk Geneva's Vieille Ville (`--at 2500390,1117428`) by day, then `/time set 23:00` → round lanterns on cables across the lanes and on black wall arms; candelabra on the wider streets; at night the lenses glow warm and lay soft pools on the ground; nothing floats or stands in a wall.
- [ ] Servette (`/tp 2499525 1118847`), Jussy (`/tp 2509685 1121198`) and Ovronnaz (`/tp 2584151 1110455`) → grey LED poles on city streets, concrete poles in Jussy, wooden poles in Ovronnaz, none on the roads between villages; no pole in a doorway, a driveway, a zebra or a bus stop.
- [ ] Walk and drive a car into a pole → it stops you, on a server too; a bot walks round it.
- [ ] A phone (Very low) → no street lights drawn, nothing else changed; Low/High → lamps appear about 250 m / 450 m away, no pop you find ugly.
- [ ] A Quest at night in the Vieille Ville → the pools of light look right in both eyes (no doubled or swimming pools).

## Ground-floor shops (PR [#2262](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2262), [#2261](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2261))

In a window, Cartoon, summer day (`--date 2027-07-15 --time 13`), on the Swiss tiles.
- [ ] Walk Geneva's Rues Basses and old town (`/tp 2500790 1117647`) → most ground floors under the flats are shops: glazed fronts with a coloured sign band and a French word (Boulangerie, Pharmacie, Coiffure...), some striped awnings, fruit crates or flowers by a few doors; no brand names.
- [ ] Open a shop unit's door → it opens onto a shop room (not a flat's hall), and the flats' own door still leads upstairs.
- [ ] Lausanne (`/tp 2537285 1152946`) and a village (Ovronnaz, `/tp 2584306 1110321`) → fewer shops off the main streets; the village has a Dorfladen/Épicerie-style shop, a post and a souvenir or sports-rental shop.
- [ ] `/time set 20:30` on the same street → sign words and the pharmacy's green cross glow; nothing flickers or z-fights on the sign band.
- [ ] A Quest or phone in Geneva's old town → the same fronts, frame time steady (signs are one atlas and two meshes a tile).
- [ ] Balconies (S3) on a block with a shop unit → none hangs over a shop's sign or awning.
- [ ] #2271 ground floors lifted to the street: on a flat Geneva street (`--frame flat --at 2500084,1118425`), block #19's ground floor shows its shop fronts and doors at pavement level, with no band sunk under the walk; walk along it and through a door (the shop interior's floor should meet the sill). On a sloped street (Lausanne `--frame flat --at 2538862,1152561`, Ovronnaz `--at 2584320,1110317`) → note any ground floor still sunk under the pavement or doors floating over it (`terrain/floor-lift`; compare with `--no-floorlift`).

## Walkers as people (PR [#2254](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2254), [#2253](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2253))

In a window, Cartoon, summer day, your own settings (walkers now on by default): a Swiss town centre, e.g. Geneva's Rues Basses (`--at 2500200,1117750 --date 2027-07-15 --time 12`).
- [ ] Walk the sidewalks → people walking, varied clothes, heights, some in pairs or with a child, some with bags; legs in step with their pace, no sliding.
- [ ] Watch one walk away to 60-100 m → it turns into a simpler far figure without a visible pop of clothes or colour; no flicker at the switch.
- [ ] A village (e.g. `/tp 2530500,1152500`) and open country → a handful in the village, none in fields.
- [ ] `/time set 03:00` in the centre → next to nobody; `/time set 17:30` → busy.
- [ ] Settings → World → Pedestrians at 0 → none; back to 60 → they come back. An old settings file that had 0 by the old default shows 60 once.
- [ ] A Quest or a phone in a centre → a few walkers, frame rate as before.

## London's downtown towers (PR [#2329](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2329), [#2328](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2328))

In a window, Cartoon, summer day, on London's leaves as for the houses below, `--at 42.984,-81.249 --date 2027-07-15 --time 14`.
- [ ] Back in Geneva → buildings as before, their windows fading at 500-700 m.

## London's Ontario houses (PR [#2227](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2227), [#2226](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2226))

In a window, Cartoon, summer day, on London's leaves stamped Ontario (`--cube-profiles`) and built with this branch's buildings stage: `--frame earth --leaves <london_cube> --chunks <an empty folder beside a cube_global junction> --at 43.006,-81.245 --date 2027-07-15 --time 14`.
- [ ] A phone or a Quest in London → plain flat windows (no Ontario facade there), nothing broken.
- [ ] Back in Switzerland (Geneva) → houses look as before, shutters included.

## London, Ontario's bare ground (PR [#2198](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2198), [#2195](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2195))

In a window, Cartoon, summer day: the London leaves built as in `docs/notes/tools/geo-sources.md`, `--frame earth --leaves <london_cube> --chunks <an empty folder beside a cube_global junction> --at 42.9849,-81.2453 --date 2027-07-15 --time 12`.
- [ ] Walk round the start → bare rolling ground with the Thames valley's banks; no spikes, holes or steps at leaf edges.
- [ ] `/tp 43.02 -81.20`, then drive a car north-east off the region (past 43.03 N or 81.19 W) → the ground hands over to the coarse global fill within a few hundred metres with no wall, step or jolt; drive back in the same way.
- [ ] `/tp 42.9849 -81.2453` offline and on a server (`/tp <player> 42.9849 -81.2453` as admin) → you land on the ground at downtown London; `/tp 2600000 1200000` still lands in Bern.
- [ ] Look from a height (fly) → the region's square of detailed ground sits in the coarser fill without a visible frame of cliffs at its edge.
- [ ] Fly to about 800 m over the start with your own settings (High, horizon 150 km) and look round, and stay until the far band drops → the near leaves are the colour of the ground round them (no green square), and no water sheets or white lines lie round the region (the first check of PR #2198 showed both).

## London, Ontario's buildings, water and cover (PR [#2220](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2220), [#2218](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2218))

In a window, Cartoon, summer day: the London leaves with P3's stages (`docs/notes/tools/geo-buildings.md`, `geo-cover.md`), started as for the bare ground above (`--at 42.9849,-81.2453 --date 2027-07-15 --time 14`).
- [ ] Look at a French village near Geneva (Annemasse) after a rebuild with this branch → its BD TOPO buildings have roofs from above (they were roofless before).

## London, Ontario's roads from OSM (PR [#2221](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2221), [#2217](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2217))

In a window, Cartoon, summer day: the London leaves with roads (`--cube-profiles`, `--cube-roads --cube-osm ...`, then `--cube-network`, as in `docs/notes/tools/osm-roads.md`), launched as for the bare ground above, `--at 42.9849,-81.2453 --date 2027-07-15 --time 12`, with traffic on.
- [ ] Drive Highway 401 and an interchange ramp → both carriageways apart, the ramps join them; note anything a P4 profile must change (the Swiss paint and signs are expected until then).

## Toronto time in London ([#2219](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2219), [#2216](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2216))

In a window on London's stamped leaves (`--frame earth --leaves E:/UnitSportSwitzerland/scratch/ontario-p4/london_cube --chunks <an empty folder with a cube_global junction beside it> --at 42.9849,-81.2453 --date 2027-07-15 --time 18`; no `--sun`: play takes the real sun).
- [ ] In VR, look at the watch → it reads the same Toronto hour as the phone.

## London's junction control: stops, lights, PXOs ([#2232](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2232), [#2231](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2231))

London's leaves built with P5a (`--cube-profiles`, `--cube-roads --cube-osm ...`, `--cube-network`, as in `docs/notes/tools/junction-control.md`), launched as for the roads above, `--date 2027-07-15 --time 12`. The stop rows look like give-way teeth until #2223, and no traffic obeys them until P5b (#2230).
- [ ] At a residential street meeting a tertiary road (e.g. 43.0109,-81.3021), the residential arm has a row across its lane about 1.5 m short of the through road, and the through road has none.
- [ ] Next to Street View: a few junctions the build marked as inferred two-way stops (`control` with `source: inferred` in the JSON export) do have a STOP on the minor arm.

## London, Ontario's living city: shops, venues, places, traffic, buses (PR [#2233](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2233), [#2229](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2229))

The London leaves with P7a's files (`docs/notes/tools/geo-living.md`), started as above, Cartoon, `--date 2027-07-15 --time 12`.
- [ ] Watch traffic on Wellington Rd and a quiet street (Kensal Park) → the busy road clearly busier.
- [ ] The same on a server with a second client → the same buses at the same places on both.

## London, Ontario's playtest (PR [#2241](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2241), [#2239](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2239))

The London set of the playtest suite, twelve scenarios in one recorded game, the batch that gates the server deploy: `tools/playtest.sh london`, on the published terrain (`D:/UnitSportSwitzerland/terrain_chunks`, London in `terrain_chunks_cube/regions/london`; `docs/notes/general/playtest.md`, "The London set"). The London lines above that a scenario covers moved into it.
- [ ] Play the batch to the end and End session → every `london-*` scenario has a verdict in `tests/playtests/`; send Claude the session's `report.md`.
- [ ] Bots on a server in London (`tools/botlondoncheck.sh` ran headless): join one with `--frame earth --leaves E:/UnitSportSwitzerland/ontario/london`, `/bot add 5` downtown → they walk the sidewalks, one drives a parked car along the roads, one goes into a shop on Dundas St.

## London reachable from a normal launch ([#2237](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2237), [#2236](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2236))

Once the coordinator has published London (`tools/publish-region.sh <london> D:/UnitSportSwitzerland/terrain_chunks_cube london`, `docs/notes/tools/region-publish.md`), start the game as usual from the menu, with no flags.
- [ ] Pad: the quick menu's Map, then the adventure map's Town search with the D-pad and A; type with the on-screen keyboard or pick London from the list with the stick and A.
- [ ] VR: the wrist menu's Map, point at Town search, then at London in the list and pull the trigger.
- [ ] Online, on a server with London published (`deploy-linux.sh --leaves` with `REGIONS_SRC`): a player who never had London's files finds it in M and lands on streamed ground; `/city London` in chat does the same.
- [ ] Back to Switzerland the same way (M, Town search, "Bern"): the Swiss world is as before.

## Timetabled trains ([#76](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/76) T2)

In a window at Lausanne station with the train lines (T1's `transit_lines.json` through `--transit-dir` until D:'s rebuild), on foot on a platform and flying beside the line east of the station; F9 → Traffic → Train lines on.
- [ ] Wait on platform 3 or 4 → an R or RL FLIRT and an IR/RE InterCity come in on the timetable (the F9 label within a minute of time), brake smoothly to a stand with the head near the platform's end (a long train) or centred (a short one), stand at least half a minute, and leave on time; nothing pops in or out in sight.
- [ ] Read a standing train's displays → `R2  Bex`-style line and destination on the cab over the windscreen and on both sides, readable from the platform; a random goods train shows none.
- [ ] Watch the throat east of the station at speed → trains reach and leave their platform tracks through the crossovers without jumping or a bogie off the rail; on the open line each runs on the left track.
- [ ] The F9 view → each line's way in its colour along the tracks it uses, the stop boards named with stop and track at each platform, red only where no piece covers the route; it reads as a map of the lines, not clutter.

## Driving a timetabled trip ([#76](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/76) T3)

In a window at Lausanne station with the train lines (`--transit-dir`), a train taken at platform 3 or 4 (`--seat foot`, then the train from the ride picker on the platform's track).
- [ ] Standing at the platform → the HUD offers the next trip ("Z take R1 Grandson (dep. in 4:10)"); Z takes it; the line and its next stop show; no AI train of that trip turns up.
- [ ] Drive to the next stop by hand → the board's distance counts down, stopping within 2 m and opening then shutting the doors rates the stop; a hard stop reads as rough braking, an overrun as missed.
- [ ] The same on a pad (D-pad ↑) and in VR (the desk's service button) → takes and, pressed twice, ends the trip.
- [ ] At the terminus → the sheet shows each stop's grades and the score, readable and not cluttered.

## Hardstyle crowd ([#2133](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2133), [#2130](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2130))

In a window, a server with a real hardstyle CD burnt (a 150 BPM track with a break and a drop) in a concert's setlist (`--concert 11 --time 22` at Geneva, `/concert song` to skip to it), standing on the floor and from the stands.
- [ ] Watch the song start → the log says `[concert] crowd: "<title>" hard=True`; most of the floor pumps a fist on each kick, in time with what you hear.
- [ ] Wait for the break (melody, no kick) → the crowd sways slowly and about half hold a phone light up; it reads as a break, not as a stopped crowd.
- [ ] Through the build into the drop → they sink lower and lean in over the last bars, and on the drop jump together, the jump rolling back from the front rows to the stands within a few seconds; it feels like a drop, not a glitch.
- [ ] After the drop → small groups shuffle or jumpstyle here and there; nothing looks broken (arms through heads, feet sliding off).
- [ ] A pop or rock CD and a jazz night → the crowd looks as before (no arm, the usual hop and hands up; jazz seated).
- [ ] A rap and hardstyle hybrid CD (VALD "PROZACZOPIXAN RELOADED", 80 BPM grid) → the log lists drop1 and drop2 hard, drop3 and drop4 not; the fists pump on every kick (160, not every other) in the first two drops and the builds into them, and the half-time rap parts after 71 s dance as a non-hard song, with no jarring switch between the two.
- [ ] Burn a few non-hard electronic CDs (house, techno at 128, DnB) → none is called hard in the log, or note which are (DnB and hard techno are expected edges).

## Concert desk: three tabs and the music bar ([#3126](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3126))

At a concert (`--concert 11 --time 22`, real tiles), at the console and then 100 m away.

- [ ] A real show run from the desk, start to end: Run this show, choose songs (Add, Play next, up, down, remove), moods, effects, blackout, master, screen effects, cut and film cameras, record, give it back → nothing of the old desk is missed, and the set, lights and cameras do what was pressed
- [ ] Pad only: E / Y opens it; LB / RB step the tabs; the D-pad reaches every button, row, fader and the music bar with sensible neighbours; B shuts the mix, New song, an open song and "All effects" first, then the desk; the focus comes back where it was
- [ ] Phone (or `--mobile`): one column, the Library / Set switch, the safe areas clear, every target easy to hit
- [ ] VR: grip the console or press Y; the ray clicks the tabs, rows, faders and camera buttons; are they big enough?
- [ ] Play, seek, Next: the song heard is the one the bar and the amber row name; Mix on a CD with stems: Voice down for karaoke, Band down to hear the singer
- [ ] Walk 100 m from the console, `/concert desk` and then F2 › Concert desk (pad: hold Back, aim, release) → it opens on the nearest show and stays open when you walk; away from any concert the wedge says "No concert here"
- [ ] Two players online, a third joining late: the others see "<name> runs this show" and greyed cues with the reason; a camera one films says so on the other's button; the operator's changes show on the others' desk and they hear the same song at the same moment

## A phone joining a server ([#2137](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2137), PR [#2144](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2144))

On an Android phone with the release APK of this PR, against a server running this PR (or any server of the same protocol).
- [ ] Start the app and join at once from the Multiplayer screen → the loading screen says "Getting ready to join" for up to about 3 minutes, then joins; `adb logcat -s godot` shows `[jit] the local player's members compiled ahead` before `[net] connecting`
- [ ] Wait on the title screen for 3 minutes, then join → it connects straight after building the world, no "Getting ready to join"
- [ ] Once in, walk around for 5 minutes → no disconnection; no `[stall]` line over 5 s in the log
- [ ] Quit to the title and join again in the same run → no wait for the warm-up

## The server's traffic on two clients (#2062 P3)

A server with `--servertraffic` (the junction fixture, or real leaves with `--chunks D:/...`), two windowed clients, Cartoon, `--date 2027-07-15 --time 12`.
- [ ] Stand at a junction on both clients side by side → the same cars, in the same paints, at the same places; they turn, stop at the lights and pull away smoothly, never jumping or stuttering
- [ ] Walk into a car's way, then drive a car next to the traffic → the cars are solid on the client (you bump into them); note what the server's cars do about you (stopping for a client's car is P5)
- [ ] Fly 1 km away and come back → the cars there go and new ones come in without a pop at close range
- [ ] With `--busline fixture` on all three (or a region with `transit_lines.json`), wait at a stop on both clients → the same bus, its line number and destination on its signs, pulls up at the same minute, opens its doors, and leaves with them shut; a trolleybus (`--busline trolley`) has its two sections following each other through the turn and its poles up

## Rail signals and blocks ([#2163](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2163), [#2063](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2063))

On a region rewritten with this PR (an E: copy until D: is), `--frame flat`, in a window, at Lausanne station (`--at 2537870,1152045`).

- [ ] F9, Traffic → "Rail blocks" → coloured blocks along the tracks, a white or cyan arrow post beside the track at each station throat and platform end, labels like "D68 entry" / "C3 exit"; the arrows point the way the trains they stop run.
- [ ] Watch a few minutes with trains on → a train comes to a stand about 20 m before a red-labelled signal while another train is ahead on its way, and moves off once that one has gone; no two trains ever run into each other.
- [ ] Trains mostly keep to the left-hand track on the double-track lines and still use the station's platform tracks.

## Rail platforms debug view ([#2147](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2147), [#2063](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2063))

On a region rewritten with this PR (after `--rail-stations` and a fresh `--osm-overlay`), in a window, at Prilly-Malley (`--at 2535850,1153150`) and Lausanne (`--at 2537870,1152045`).

- [ ] F9, Traffic → "Rail platforms" → cyan outlines (OSM) along the platforms you see on the ground, each with a yellow edge line on the track side about 1.7 m from the track centre, and a readable "Prilly-Malley · 1" label; nothing drawn over a track.
- [ ] At Lausanne → four green island outlines (refs 1/70, 3/4, 5/6, 7/8) on the real platforms, yellow edges on both sides, no edge line on a track.

## A phone's buildings ([#2159](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2159), PR [#2162](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2162))

On an Android phone with this PR's APK, Cartoon, in a town.
- [ ] Join a server, go on foot among buildings and walk for a few minutes → no hang; `adb logcat` shows no `Failed to link shaders`
- [ ] Look at the facades → windows drawn as flat glass (lit or not), roofs and walls as on desktop otherwise
- [ ] Walk up to a door with an interior and open it → note whether the closed leaf still shows in the doorway (expected on phones: no discard) and whether the room behind is usable

## Boarding a server-run vehicle (#2105 B1, the contract)

Online, with a server-run test bus (`--transitcheck server` on the server, then walk up to the bus beside you).
- [ ] Walk in through the open door while it stands, E at a seat → you sit facing forward, drawn seated, and the bus leaves only once its doors have shut
- [ ] Ride seated, look round, and watch from a second client → you stay in your seat through acceleration and braking, the second client sees you seated in the same seat
- [ ] At the next stop E (stand up), walk out of the open door → you stand beside your seat, then on the pavement; pressing a door button while it drives does nothing
## Walking aboard driven trains ([#2152](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2152), [#2135](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2135))

Online, a server and two clients, Cartoon, `--date 2027-07-15 --time 14`: A drives a FLIRT (`--seat train:0`) and stops with the doors open (G); B walks up to it.
- [ ] B walks up a door's step into the car with the keyboard, then with a pad → the step takes you in without a jump; inside you see the seats, the poles, the windows you look out of and the gangway at the far end
- [ ] A drives off; B walks through the gangway into the next car and sits (E) in a seat, then on a pad (interact) → no stumble at the joint; you sit facing the way the seat faces; A sees you seated in that seat
- [ ] In VR, B walks aboard (locomotion) and grips a seat back or uses the pad's interact through `XrPad` → sits as on the keyboard
- [ ] B tries the cab's door → it stays shut; nobody walks into the cab
- [ ] A stops, gets out (E) with B seated, then gets back in at the cab → B stays in the same seat throughout, no blink of the figure on either client
- [ ] Drive the InterCity (`--seat train:1`): walk from coach to coach → the gangways open between coaches, the coach behind the loco shows a shut gangway door
- [ ] From outside at 200 m and more → the train looks as before (no holes, the windows dark-tinted), the seats drawn only when near
## Timetabled buses on the real line ([#2068](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2068), [#2064](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2064))

In a window, Cartoon, `--date 2027-07-15 --time 12`, the terrain with the line baked (`--chunks D:/...`), on foot or in a car along the line.

- [ ] Wait at a stop sign of the line → a bus pulls up with its front at the sign and its doors on the kerb side, stands, pulls away gently; never through a red.
- [ ] Drive behind a bus → you queue behind it at its stops and lights without overlapping its 12 m body; cars behind you do the same.
- [ ] Two players at the same stop (a server and two clients) → both see the same trip arrive within a few seconds and metres of each other.
- [ ] Watch a bus for a while from up close → it never jumps (it is put back on time only when nobody is within 400 m).
## Separate railway tracks ([#2076](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2076), [#2063](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2063))

On a region rewritten with this PR's RoadGen (`RoadGen --rewrite`), in a window, Cartoon, `--date 2027-07-15 --time 12`, at Lausanne station (`--at 2537800,1152050`).

- [ ] Fly low along the line east of the station (2538500,1151650) → two tracks, each with its own rails on a ballast bed, the beds meeting between them with no flicker; no third track.
- [ ] Watch the station throat west of the platforms (2537300,1152190) → the tracks run on through every switch, no gap in the rails and no grey patch at the split.
- [ ] Wait for an AI train on the double track → it runs on the left track for its direction, wheels on the rails (not 2 m beside them).

## RoadGen in the browser: the lights page ([#2072](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2072), [#2061](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2061))

`AOT=1 tools/traffic-web/build.sh E:/somewhere/traffic-web`, then `python -m http.server -d E:/somewhere/traffic-web/site 8765` and http://localhost:8765/ in Chrome or Edge, visible (checked headless only).

- [ ] Wait for the build (2-10 min) → the status shows the timings, J1 is drawn and its lanes cycle green, amber, red.
- [ ] Drag, wheel, click near another junction, pick one in the list, Pause/Play, the speed and the slider → the map pans and zooms smoothly, the group table follows the picked junction and its cursor the clock.
- [ ] Whole region → every junction drawn with its lanes, paint and lights; note any that looks wrong.

## Cars on the lights page ([#2091](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2091), [#2085](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2085))

Build and serve as above (or `PAGE_ONLY=1` with a native `region.json` beside `index.html` and `?prebuilt=region.json`), visible. Checked headless only: screenshots and a GIF from scripted frames.

- [ ] Play at 1x, 4x and 10x over the whole region and at a junction → cars move smoothly, the page stays responsive (10x is about half a core with ~2,800 cars); the lights' colours match the cars stopping and going.
- [ ] Watch a few cycles at J1, J7 (double left) and J13 (artery) → queues form at red and start car by car on green, cars change into pockets before the line, left turns wait for gaps where they must, nobody drives through another car.
- [ ] Change the seed, Restart, untick Traffic → the traffic starts again from empty roads (the same seed looks the same), the scrubber works again with traffic off.

## Riders, walkers and trams on the lights page ([#2104](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2104), [#2101](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2101))

As above, visible. Checked headless only (screenshots and a GIF of J15).

- [ ] At J14, J15 and J17 (trams) watch two cycles → riders keep to the bike lanes and stop at their own lines, walkers cross only on their green (a two-stage crossing waits on the island), turning cars wait for the walkers on their crosswalk, trams stop at the stop (yellow dot while the doors are open) and at their red, no one drives through anyone.
- [ ] Untick Riders, then Walkers, then Trams → that mode stops coming and disappears, the counts say so; tick them again → they come back.
- [ ] Zoomed out to the whole region → riders and walkers stay readable as small figures, the page stays responsive at 4x.

## The road editor in the browser ([#2089](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2089), [#2086](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2086))

Build and serve as above, then http://localhost:8765/editor.html in Chrome or Edge, visible. `editor-browser.mjs` drew a crossroads with lights headless, with synthetic mouse and key events: these are what it could not feel.

- [ ] Draw a few roads with the mouse (R, clicks, Enter, a double-click, a right-click), end one on another road's line and one on its point → the rubber band follows the cursor with its length, ends snap (amber ring or diamond), each ending on a road makes a junction.
- [ ] Drag a junction point, a road's middle point and a midpoint handle, with and without Alt → the preview follows the drag with no stall, snaps only without Alt, and RoadGen builds once on release.
- [ ] Traffic on a drawn junction, then on the Example and on an OSM place from Start from ([#2109](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2109)) → cars drive, stop at red and queue, the lights and cars agree; Play/Pause, P, the speeds, Cars off, a new seed and the restart do what they say; while cars run, drag a junction or an arm → only the stale tiles grey, the cars on untouched roads keep going, the rest refill, nothing jumps onto another car.
- [ ] A first visit (a private window) → the Start here hint shows and ticks its four steps off as you go; Got it hides it for good, ? brings it back; About opens the about page and its back link returns.
- [ ] On the Example (after its first build, about 30 s), move a few things in turn, then several quickly ([#2097](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2097)) → each rebuild comes back in a few seconds; meanwhile only the tiles around the edit are grey with the preview over them while the rest of the junctions keep cycling; the tiles RoadGen replaced flash amber; quick edits end in one rebuild of the last one; nothing outside the grey looks wrong or changes late.
- [ ] The cross-section panel on a road: class, direction, sidewalk, cycleway, add stretches, lanes and arrows → the diagram and the map preview change at once; the built junction after RoadGen agrees (pockets, arrows, bike lanes).
- [ ] Undo and redo through a dozen mixed edits (Ctrl+Z, Ctrl+Shift+Z, the buttons) → each step comes back exactly, the panel follows.
- [ ] Save, Open the saved file, drop a file on the page, New, Example → each loads; Example builds the whole test region in a minute or two.
- [ ] On a phone or a touch screen: tap points, Finish road, drag a point, pan with one finger, pinch → it all works; the inspector is a sheet at the bottom.

## Import from OpenStreetMap in the editor ([#2093](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2093), [#2090](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2090))

Build and serve as above (`AOT=1` for imports of a few seconds), then http://localhost:8765/editor.html, visible. `import-browser.mjs` checked the dialog, a fixture and a live 500 m box headless, with scripted clicks.

- [ ] Import OSM, paste a link from openstreetmap.org (zoomed on a junction you know), 1 km, Import → the status says Fetching, then Importing; the place opens, its roads, lights and crossings where you know them; "Map data © OpenStreetMap contributors" shows beside the inspector and its link opens the copyright page.
- [ ] The dialog by keyboard: Tab through it, Enter imports, Esc closes; a place it cannot read ("Geneva") says why and keeps it open.
- [ ] Export an area from openstreetmap.org (Export, a small box: a `.osm` file) and drop it on the page → it imports the same way, its box the file's.
- [ ] Undo after an import → the design before it comes back; Save → the saved `.json` keeps its `source` (the attribution).

## Trolleybus wires ([#2103](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2103), [#1107](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1107))

After the combined D: rewrite (overlay v6), in a window, Cartoon, `--date 2027-07-15 --time 12`, in Geneva.

- [ ] Walk along line 10 from Rive to Cornavin → two wires over each direction's right lane (over the bus lane where there is one), hung from spans to the facades every ~30 m, none through a building.
- [ ] At junctions on line 10's way (Rive, Bel-Air, Cornavin; [#2180](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2180)) → the pairs go on across the core along the moves the trolleybuses make, a curve on a turn, a dark frog where a pair splits or two join, a square crossing piece where pairs cross each other or a tram wire; no pair hangs into a building or ends in mid-air over the core, and no mast stands in the core.

## Bus stop signs of TPG line 8 ([#2067](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2067), [#2064](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2064))

After RoadGen rewrites the Geneva tiles with `transit_lines.json` in the chunks folder, in a window, Cartoon, `--date 2027-07-15 --time 12`.

- [ ] Walk line 8 from Cornavin to Rive (Mont-Blanc, Métropole stops) → the bus stop pole (the stop furniture's town bus pole) stands on the footway at each stop, on the right of the buses' way, facing them, none in the road or inside a building.
- [ ] Look at Veyrier, douane (the terminus loop) → its sign stands where the buses end, not across the road from them (the platform lies left of the route there).

## Railway platforms in game ([#2087](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2087))

On a region rewritten with #2063 phase 5 (an E: copy until D: is), `--frame flat`, Lausanne station:

- [ ] Walk from the station's underpass stairs or a ramp onto a platform: you stand on its top, walk its length, step down its sloped end; never sink into it or float over it.
- [ ] The white line runs 80 cm from the edge along the track, the coping along the edge; a train (#71 later) would not overlap the edge.
- [ ] Each platform has one SBB clock over its middle line, near its middle: hung from the canopy on a covered one, on a grey post on an open one; its hands show the game's time and the red second hand sweeps, then waits at 12. None stands inside a building or a canopy column.

[#2099](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2099), [#2087](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2087))

Model viewer, Cartoon: `--models --modelsonly Railway`.

- [ ] Orbit each turnout, the diamond and the double slip → the rails read as a Swiss switch (blades, frog, check rails); no flicker where a blade lies against its stock rail.
- [ ] Each signal head from the front at a few metres → the lit lamps match the aspect named in the header; the hoods do not hide a lamp head-on.
- [ ] The station clock → its hands show noon (the viewer has no sky); in game the sky's hour; the red second hand sweeps and pauses at the top for about 1.5 s before the minute hand jumps.

## Transit vehicle models ([#2107](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2107))

Once the traffic spawns them (bus-runtime's switch to `TransitVehicleModels.Create`), Cartoon, `--date 2027-07-15 --time 12`, on Geneva's TPG 8:

- [ ] Watch buses and trams at a stop from 20 m and from 300 m → the detailed model near, the box far, no pop you notice at 150 m; doors open while standing, shut before leaving; the destination reads on the front, side and rear.
- [ ] With 20 timetabled vehicles in view, compare the frame time with the traffic boxes (F3) → no worse past 150 m.

## Stop furniture ([#2075](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2075), [#2071](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2071))

In a window, Cartoon, `--date 2027-07-15 --time 12`.

- [ ] Adventure: walk up to a bus travel point, locked and then unlocked → the PostAuto pole (yellow plate, horn, name strip, timetable case) stands there, dim when locked; E / Y and a VR grip on it open the departure board.
- [ ] Battle royale squad match: carry a dogtag to a Postauto stop → the stop is the same PostAuto pole, its small lamp above it, and the recall works there.
- [ ] On a region with timetabled lines (TPG 8) after the next network rewrite, walk along the line → every stop has its totem by the kerb (name, line badges, paper timetable; the LED board at busy stops), shelters and benches at the back of the sidewalk with the walkway free; you can walk into a shelter from the road side, but its walls, the bench and the totem are solid.
- [ ] In VR, at a totem → the name, badges and paper timetable read at arm's length, and the LED board's minutes change once a minute.

## Rail switches debug view ([#2122](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2122), [#2063](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2063))

On a region rewritten with this PR, in a window, at Lausanne station (`--at 2537800,1152050`).

- [ ] F9, Traffic → "Rail switches" → white toe bars, yellow frog bars, orange diverging routes and readable labels (R… km/h L/R, ref) over the station throat; a double slip shows a magenta cross.
- [ ] Watch an AI train through the throat → it never leaves one diverging route for another without passing a trunk.

## Rail data source debug view ([#2114](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2114), [#2063](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2063))

On a region rebuilt with this PR (raw roads re-extracted, `--osm-overlay`, `RoadGen --rewrite`), in a window, at Lausanne station (`--at 2537800,1152050`).

- [ ] F9, Traffic → "Rail data source" → the tracks turn green (OSM-matched) or slate blue (TLM alone); none red or magenta; the menu's text explains the colours; switching it off clears them.
- [ ] Switch "Rail tracks" on with it → each track takes its own colour again with its chevrons.

## The flip to earth: an old save's stores ([#1727](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1727), [#1726](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1726))

On a copy of a real player's `user://` from before the flip (containers with parked cars, an adventure file with opened chests, the phone's recents), host a game with no `--frame`.

- [ ] Walk to where you left a car and a dropped item → they are there (`[containers] N records moved from the flat containers` in the log once, never on the next start).
- [ ] Open the adventure journal's Collection tab and walk to a chest you had opened → it stays opened; an edelweiss you took stays taken.
- [ ] Open the phone's map → the recent places are the ones you travelled to before.
- [ ] Quit, start again with `--frame flat` → the flat world comes back with the flat saves as they were.


## The far view's baked features and the far band ([#1657](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1657))

In a window, Cartoon, `--frame earth --date 2027-07-15 --time 12`, over Geneva.

- [ ] Settings → Graphics → Detail: Very low, then Low, then Medium, at 800 m looking across the town → Very low: the near leaves real, the rest the baked skin (note whether its roofs read too pink); Low: real far leaves out to about half the distance; no leaf flickers in or out while you hover.
- [ ] On a PC that struggles (or a headset), fly low over Geneva for a minute → if the frame rate drops, the furnished band shrinks (`[globe] far band at ...` in the log) and grows back when it recovers, without visible popping.

## The globe streamed from the server, a small base, no pops ([#1846](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1846))

In a window, Cartoon, `--frame earth --date 2027-07-15 --time 12`, the spectator (Shift+T).

- [ ] Offline, `--globe res://assets/bodies/earth` (the 1.5 MB base alone), climb from Lavaux to orbit and fly over Asia → the Earth from orbit looks as before; tile edges at 60-250 km as before (no worse).
- [ ] Join a server that has the pyramid (`--globe <dir>` on the server) from a copy with none and an empty cache, then climb slowly from the ground to 500 km over Switzerland → the globe sharpens as tiles arrive, no tile jumps in height when it splits or merges; note how long it takes to catch up after a fast climb (the check measured it lagging at 7 fps).
- [ ] With the pyramid on this PC (D:), climb and dive between 2 km and 300 km at full speed, watching the mountains on the horizon → no ground popping between levels (each level eases into the next).

## To the Moon and onto it (PR [#1893](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1893), [#1891](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1891), [#1850](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1850))

In a window, `--frame earth --sun real --date 2027-07-24 --time 10 --occasion none --bodies E:/UnitSportSwitzerland/planets`, Cartoon, on the spectator camera (Shift+T).

- [ ] Fly up and on toward the Moon at the wheel's top (about a minute) → the speed grows with the distance and falls again near the Moon; the picture never jumps at the handover (~66,000 km out), and the Moon's globe takes over from its sky disc in the same place.
- [ ] Come down to a few hundred metres and press T → you stand on the ground (no fall from the camera's height, no wait). Walk and sprint for a few hundred metres → the ground keeps coming under you, with craters down to a few metres, and no seam or step where the near ground meets the farther one.
- [ ] Jump → about 5.4 m up and over 5 s in the air (0.9 m on the Earth). Do the same with the pad (its jump and step-in buttons) and in VR → the same.
- [ ] From the Earth, fly toward Mars at the wheel's top (PR [#1899](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1899): about 15 min at light speed) → the speed reads in c past the Moon; nothing jumps leaving the Earth's sphere (~1 million km) or entering Mars'; Mars' globe takes over from its sky dot. Step in → you stand on Mars and a jump reaches ~2.4 m.
- [ ] In the spectator, tap ] (pad: D-pad →, VR: right stick down) a few times, then hold it → the ring steps Moon, Mars, the Sun..., an arrow at the edge when the body is off screen, and the hold turns the view onto it; fly toward the ring and it grows into the body. In VR, check the cue is readable on the HUD.
- [ ] Fly to Saturn and into its B ring, slowly (Wheel down) → over it a flat ring surface, then a haze with ice chunks round you (most small, a few house-sized), denser in the B ring than in the Cassini division; past the outer edge, level with the ring, a thin band. In a craft or on foot with gravity off, bump a chunk → it is solid. In VR, check the haze is not nauseating.
- [ ] Fly to Phobos (target cue: after Mars) and land with T → a potato-shaped moon with Stickney's big crater at one end; the walker drifts down for ~17 s; a jump climbs for minutes; walking bounces off every bump. Same on Deimos (smoother, 25 s to settle). In VR, check the slow float is not nauseating.
- [ ] In the shuttle, `/orbit 400`, tap ] (pad: D-pad →, VR: right stick →) → `TARGET Moon` on the HUD and a ring on the Moon; hold it → the nose swings calmly onto the Moon with the wings level; Z for the drive, full levers, keep holding → about 4 minutes to the Moon, slowing down by itself; Z when the HUD's height reads ~100 km → in lunar orbit. In VR, check the swing and the arrival are comfortable.
- [ ] From a lunar orbit in the shuttle, nose down and a slow drive to 8 km, then the levers: the HUD reads BELLY JETS; bring it down on its gear (G) at under 3 m/s with the stick holding the slide; step out, walk, get back in at the hatch (left side), and lift off on the jets → into Space at 10 km. On a pad and in VR too.
- [ ] In the UFO, `/orbit 400`, Z (pad D-pad ↑, VR right stick ↑): `DRIVE ON`; Space / Ctrl set its lever, it goes where you look; tap ] for the Moon and hold it: the way turns onto the Moon; slowing by itself, Z again near 100 km: a lunar orbit; then down past 8 km the hover brings it onto its legs.
- [ ] Type `/goto moon 26.13 3.63` (on foot or spectating) → the fly camera 30 km over the Apollo 15 site; fly down and T stands you there. Then `/goto earth 46.95 7.45 3` → back over Bern; `/goto pluto 0 0` → an error listing the bodies.
- [ ] On the Moon (or Mercury) on foot: boulders round the fresh craters near you, mostly small, a few a metre or two; walk into one → it stops you; jump onto a big one.
- [ ] Walk on Mars (`/goto mars ...`, T): dune fields of low waves 120 m apart in places; on Europa, double ridges and cracks; on Ganymede, long gentle grooves; on Io, low lava-flow steps; on Titan near the equator, big dunes.
- [ ] Fly the spectator down into Jupiter (and Saturn, Uranus, Neptune) → a blue-grey sky over the white cloud deck, then a bright fog inside the clouds, darker and darker below; it stops 500 km under the clouds; T there says there is no ground. In VR, check the fog reads and is not nauseating.
- [ ] On Mars (PR [#1907](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1907)), stand through a morning and an evening (`/time speed` up) → a butterscotch sky by day, a blue glow round the sun as it sets, black with stars at night; from orbit a thin tan haze on the limb. Note anything that reads wrong in VR.

## Online between bodies ([#1852](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1852))

A server and two clients, all with `--frame earth --sun real --date 2027-07-15 --time 10 --occasion none --bodies E:/UnitSportSwitzerland/planets`, the server with `--admin-password`.

- [ ] Player A flies the spectator to the Moon (or `/goto moon 26.13 3.63 4` as admin), down to the ground, T → standing on the Moon; player B on the Earth sets a telescope up, looks through it and steps through the target menu (] / D-pad →) past the planets → "A (Moon)" is listed, the lock swings to the Moon and A's label sits on its disc with the name, "Moon" and ~400,000 km. Same with the pad.
- [ ] B flies there too and steps in beside A → each sees the other walk, run and jump (six times as high) with no stutter; name tags over the heads.
- [ ] As admin on the Moon, `/bot add 3` → the bots stand and wander on the Moon's ground, never sinking or floating; they jump high.
- [ ] In VR, through the telescope: no labels yet (known); the target menu still lists A.
## One look per body from space ([#1998](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1998))

In a window, `--frame earth --sun real --date 2027-07-15 --time 10 --occasion none --bodies E:/UnitSportSwitzerland/planets`.

- [ ] Fly the spectator from the Moon to the Earth and back, looking at the Moon now and then → it stays the same grey Moon at every distance, through the handover and where it gets small; no glow taking its place, no white flash at its edge.
- [ ] Fly out to Mars (or `/goto mars`) and away → Mars looks the same as it shrinks into a dot.

## The spectator between the Moon and the Earth ([#1988](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1988))

In a window, `--frame earth --sun real --date 2027-07-15 --time 10 --occasion none --bodies E:/UnitSportSwitzerland/planets`.

- [ ] `/goto moon 26.13 3.63 5`, look at the Moon below at an angle, fly up and away at full wheel toward the Earth → at the handover (~66,000 km out) nothing jumps: the Moon stays where it was on screen, the horizon swings round slowly about the middle. Same from the Earth to the Moon, and looking ahead instead of back. Mouse, pad and VR (the headset's own turn stays yours).
- [ ] A long flat flight over the Earth (hundreds of km) with the look untouched → the view stays level with the horizon, no slow roll or pitch.

## The colonies' lights from afar ([#1946](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1946))

- [ ] In the shuttle in a 100 km lunar orbit (`/orbit 100` on the Moon), over the night side → the staffed colonies show as small clusters of warm light (Artemis Base with its runway's line), none on the day side; they fade out as you come down within ~10 km and the colony itself takes over, with no jump.
- [ ] From the Earth at night with the telescope (`--date 2027-08-06 --time 21.5`, the waxing crescent low in the west), zoom on the earthshine side → a small spark at Moon Village (Mare Tranquillitatis, near the terminator); judge whether it reads too bright or too big at the longest end.

## Moon colonists as real bots ([#1976](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1976))

In a window, `--frame earth --sun real --date 2027-07-15 --time 10 --occasion none --bodies E:/UnitSportSwitzerland/planets`.

- [ ] `--moonsites artemis:close`, step in and follow one colonist (the name tag over them) for a few windows of five minutes → they walk the tubes on the aisle's middle, never into a bunk or a counter, turn in the rooms (not in the doorways), and stand at a console or a bench facing it.
- [ ] Follow one out on an EVA (or `--colonisteva`, which sends the first EVA colonist out at once) → it walks to an airlock, the lamp turns amber and the inner door shuts behind it, the outer opens, its helmet goes on as the chamber empties, it walks down the stairs; a far EVA spot is reached in the open rover, which it drives back to its slot later.
- [ ] Walk into a moondust dome off a can's side (a greenhouse) → the can has a doorway in its side, the tube joins it, and the dome's entrance faces the tube; nothing blocks the way in. Walk back out up the outer stairs of an airlock → no step holds you.
- [ ] Walk 450 m away from the colony and back → the colonists turn into figures and back into bots without a jump anyone near would notice; none falls through the ground while you are far.
- [ ] Note the frame time with the whole crew as bots in view (8 bodies).

## Moon colonists ([#1945](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1945))

In a window, `--frame earth --sun real --date 2027-07-15 --time 10 --occasion none --bodies E:/UnitSportSwitzerland/planets`.

- [ ] `--moonsites artemis:close`, step in and walk the colony for ten minutes → colonists in their suits at the consoles and on the cans' aisles, now and then one walking through a tube to another room; nobody pops in or out where you are looking; nobody walks through a wall or into furniture.
- [ ] Outside by the solar field or the digger, wait a while → a colonist in a helmet appears there only while you are not looking that way.
- [ ] Note the frame time with a full crew in view (should stay as without them).

## The empty colonies: Marius Hills station and Plaskett station ([#1944](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1944))

In a window, `--frame earth --sun real --date 2027-07-15 --time 10 --occasion none --bodies E:/UnitSportSwitzerland/planets`.

- [ ] `--moonsites lavatube`, step in (T) at the rim, walk out onto the tower's bridge and down the stairs to the pit's floor → the flights take you down without a stumble, the rails hold you; the pit's wall looks like a wall (no gap where the ground squares meet).
- [ ] In the station, read the five terminals in order (E, pad Y, VR grip) → each page fits its screen and reads in the headset; the logs feel unsettling, not explained. Note whether the text is too small on a monitor.
- [ ] Walk the modules → dark, only the red lights stuttering; the helmet never comes off; the dust and drifts do not block the doorways.
- [ ] `--moonsites coldwar:close`, walk in through an airlock and along the spine into the biodome → the doorway lets you in, the trunks are solid, you cannot walk out through the glass; the radar turns outside.
- [ ] Judge the mood of both against the reference you gave (mood only, nothing copied).

## Moon rovers, the hangar door, landers and the runway ([#1943](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1943))

In a window, `--frame earth --sun real --date 2027-07-15 --time 10 --occasion none --bodies E:/UnitSportSwitzerland/planets`.

- [ ] `--moonsites artemis:close`, step in (T), walk to the two open rovers by the road past the hangar, E at one → you drive it; it floats over bumps on the Moon's gravity, tops out near 20 km/h, brakes long. Same with the pad and in VR (the wheel or the hand controller).
- [ ] Walk into the hangar (through the tube), get into the pressurised rover (E) → the helmet comes off in its cabin; drive at the rolling door → the inner door shuts, a hiss, the rolling door rolls up, and you drive down the ramp onto the plateau without a bump.
- [ ] On foot outside the hangar's rolling door, E (pad Y, VR grip) → "Open the hangar: out" opens it; inside, E at the inner door → "Cycle the hangar: in" shuts the rolling door and opens the inner one.
- [ ] `--moonsites runway`: the 3 km runway lies on the ground with no step at its edges (its strip eases out over 90 m); edge lights read at night.
- [ ] Land the shuttle on a free pad or the runway once the planets session's landing reads `MoonPads`.

## Moon Village, ILRS and the industry ([#1942](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1942))

In a window, `--frame earth --sun real --date 2027-07-15 --time 10 --occasion none --bodies E:/UnitSportSwitzerland/planets`.

- [ ] `--moonsites moonvillage:close`, step in (T), go through an airlock and along the glazed alleys between the stacks → no bumping, no invisible wall at either end, the helmet stays off inside an alley; the sky shows through the glass roof.
- [ ] By a solar array field (`--moonsites artemis:solararray`), speed time (`/time speed`) → the wings follow the sun smoothly, never snapping; at Artemis Base they stand near vertical.
- [ ] Watch the digger (`--moonsites moonvillage:digger`) for a minute → it crawls round its dark pit, its wheel turning; walking into it pushes you, never through it.
- [ ] `--moonsites icemine:close`: in Shackleton's dark the four floods light the mine and the ground round it; judge whether it reads (too bright, too dim, the pool's edge).
- [ ] `--moonsites massdriver:close`, wait a minute → the bucket sits on the cradle, then shoots along the rail and is gone; `--moonsites radiotelescope` for ten minutes → all dishes slew together to a new point.

## Into Artemis Base through an airlock ([#1941](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1941))

- [ ] At Artemis Base (`--moonsites artemis:close`), step in (T) outside: you wear the silver suit and the gold-visored helmet. Walk to the end of a spine, up the steps to the airlock's outer door, press E → the inner door (if open) slides shut, the lamp goes amber, a hiss, then the outer door slides open. Walk in, E again → the reverse; the helmet comes off once the outer door is shut.
- [ ] With the pad: the same with Y; the prompt reads "Cycle the airlock: in/out".
- [ ] In VR: reach out at a shut airlock door and grip → it cycles. Check the helmet does not block your view (first person draws no head).
- [ ] Walk the whole colony inside: the tubes (no bumping your head), the hub's control room, the cans' rooms (bunks, galley, lab...), a moondust dome's greenhouse, the hangar down its steps. Nothing to fall through, no invisible wall in a doorway.

## Artemis Base ([#1940](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1940))

- [ ] Go to Artemis Base (89.384° S, 150.055° W; `--moonsites artemis:close` drops the camera among its modules), step in and walk round the hub and along a spine → you bump into the cans, tubes and domes (they are solid, not yet walk-in: that is phase 3); the plateau is flat underfoot and eases into the natural ground past the pads with no step.
- [ ] Walk the road out of the hangar to the pads → three numbered pads with red edge lights, the road's dashes along its middle.
- [ ] In VR, stand under a can → its height (4.6 m across on its legs) and the tubes (2.4 m across, their axis 2.6 m up) feel right.

## The Moon's historic sites ([#1939](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1939))

- [ ] `--bodyshot`-style trip to Apollo 11 (0.674° N, 23.473° E; `--moonsites apollo11` puts you there), step in (T) and walk to the descent stage → you bump into its body and footpads, not through them; the knocked-over flag lies a few metres off; the footpaths look like faint trodden bands, not painted lines, and never flicker into the ground as you walk over them.
- [ ] At Apollo 15, 16 or 17, find the rover parked ~90-150 m east of the lander and follow its tracks out → two thin parallel bands that keep to the ground over crater rims.
- [ ] Walk up to an S-IVB crater (e.g. `--moonsites sivb14`) → a fresh bowl ~35 m across with a raised rim, bright rays fading out across the ground, twisted pieces on the rim.
- [ ] In VR, stand next to the Apollo 17 descent stage → the scale feels right (body ~3 m up, footpads ~9 m apart diagonally), nothing floats.

## Deck junction caps collide ([#1865](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1865))

`--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks --date 2027-07-15`, Cartoon.

- [ ] Walk south across Pont des Bergues through the branch to Île Rousseau (`--at 2500310,1117990`) → you stay on the deck all the way, no fall into the Rhône at N 1117986-1117972.
- [ ] Drive west on the Major across Place des Nations (`--at 2500300,1119935`) → the car crosses the bridge over the railway without dropping or stopping.

## A facade door is drawn only where it opens ([#1766](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1766), [#1767](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1767))

In a window, `--chunks D:/UnitSportSwitzerland/terrain_chunks`, Cartoon, on foot in Geneva's old town (`--at 2501414,1117284`), flat and `--frame earth`, with a fresh user:// (or `user://door_locks` deleted).

- [ ] Walk the streets for a few minutes and press E at every door you pass → every door opens; none says "This door is locked". A side door that had no way in vanishes about 2 s after you first come within ~160 m, far enough off not to catch the eye; note any that goes close by.
- [ ] Go in by a door, look at the facade walls from inside → every door seen from the street has its doorway inside.
- [ ] Quit and start again at the same spot → the doors that vanished are absent from the start.

## The earth fill's biomes outside Switzerland ([#1809](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1809))

In a window, `--frame earth --date 2027-07-15 --time 12:00` (local time), the spectator at full speed, the globe on.

- [ ] Land in the Sahara (`--at 1829400,-515818 --origin 1829400,-515818`) → sand, a few low shrubs, no farms, no green. From 350 m, note how much paler the globe draws past the loaded leaves (sRGB ~243,233,230 against the fill's ~233,220,199 on Nov 13).
- [ ] Fly to Kazakhstan, Yamal, Greenland and the Amazon (LV95 6653598,2940530; 5034504,4850762; 902899,4677347; -6055442,-697411) → dry grass with scattered shrubs; olive tundra with dwarf shrubs; ice; a broadleaf canopy with clearings.
- [ ] Fly from Geneva out of the generator's map (west of LV95 2,385,000 or south of 974,000) → the Swiss look fades into the biome over ~20 km, no straight seam; Geneva, Lavaux and the Salève look as before.

## The globe's 20 km handover ([#1803](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1803))

In a window, `--frame earth --chunks D:/UnitSportSwitzerland/terrain_chunks`, Cartoon, the spectator (Shift+T) over the coast at LV95 -5011173,8685903.

- [ ] At the spot's night, climb slowly from 14 km to 26 km and back → the ground darkens from moonlit to night over 15-20 km with no jump at 20 km; the coast and sea stay where they are, no green land over the sea below 20 km.
- [ ] The same by day → no jump in colour or relief at 20 km; the photo's sea and fields fade in over 20-25 km.
- [ ] While spectating over the ground with the body falling below → no "open WINGSUIT" prompt.
- [ ] Over Agadir (LV95 909680,-472439) and the Sahara, 2-25 km by day → sand coloured, never green or snow-white; the coast follows the ground, not kilometre steps; one sea colour across tile edges.
- [ ] Facing the horizon from 10 to 60 km, day and night → no grey band with a hard edge between the sky and the Earth's limb.
- [ ] Over Geneva's harbour at ~600 m looking up the lake → note whether the near water and the far lake still meet at a hard line (the far leaves now take their own depth).

## Doors, interiors and parked cars far from Switzerland ([#1799](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1799))

In a window, `--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks --at -4679383,7259173` (the generated village where the FARM CO-OP stood turned), or fly the spectator there.

- [ ] Walk up to a house door, open it (E / pad A), look through, walk in and back out, in first and third person → the open leaf, the doorway and the rooms seen through it line up with the facade; you step through the doorway, not the wall beside it.
- [ ] Open a garage or barn door and drive a car through it → its leaves swing on the facade, the car passes the doorway.
- [ ] Look at the parked cars along the street and wake one (get in) → they stand along their bays and road, and the one you wake keeps its heading.
- [ ] At a far building site: climb a tower crane's ladder, sit in the cab, set a pallet down with the hook, and work a self-erecting crane from its remote → you face the mast on the ladder, the jib in the cab, the mast at the remote; the pallet lands along the jib.
- [ ] Walk up to a site's skip or rebar and look at it, then at another → the prompt and outline go to the one you face, the outline square on it.
- [ ] Get into a car in a far underground car park (or a hall's forklift) → it wakes facing the way it stood.

## `/time` where you stand ([#1804](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1804))

In a window, `--frame earth --chunks D:/UnitSportSwitzerland/terrain_chunks`, spectator far from Switzerland (e.g. `/tp -4679383 7259183`).

- [ ] `/time set day`, `noon`, `sunset`, `night` there → morning daylight, the sun high, the sun on the horizon, dark; `/time` → "It is … UTC-7 (… Swiss time)".
- [ ] Back in Switzerland, `/time set noon` → 12:00, as before; `/time set 12:00 utc` → 13:00 or 14:00.
- [ ] Online on a server, as admin far away: `/time set noon` → the broadcast names your zone and "noon where they stand", and a second player at home sees the same clock.

## The debug menu on the earth world ([#1820](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1820), [#1743](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1743))

In a window, `--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks --at 2500956,1117569 --date 2027-07-15`, F9.

- [ ] Click Leaf edges and Leaf labels, fly round Geneva and out over the fill → every leaf outlined on its ground (green furnished, yellow ground only, grey loading; fill dashed), labels on the near ones, new leaves outlined as they land.
- [ ] Hover each switch → its tooltip names leaves, the globe and the anchor, not tiles; Earth curvature is greyed with its reason.
- [ ] Freeze leaf streaming, fly 3 km away and look back → the loaded leaves stand alone; unfreeze → the leaves round you come back.
- [ ] Wireframe → the leaves come back as lines within a few seconds (slow, as on flat); Normal → as before.
- [ ] Type `/debug tiles,labels` then `/debug off` in the chat → the tools switch on, then all off.

## A join from the menu reaches the ground ([#1816](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1816), PR [#1819](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1819))

The exported Windows build, joined from the title screen (saved server or address), not `--connect`.

- [ ] Delete `chunk_2583_1113.terr` (and its neighbours `2582-2584_1112-1114`) from `chunk_cache` (keep the `.terrc`), join `unitsport.infrack.ch` from the menu as a returning player → the loading screen ends, on foot at the spawn or where you fell asleep; no `[spawn] no terrain streamed under the spawn point` warning in the log.

## Shift no longer stays held after it is let go ([#1805](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1805))

On Windows, a real keyboard, in a window.

- [ ] In the spectator (Shift+T), hold Shift a second or more and let go, twenty times, some while turning the mouse, some during a load hitch, some after an Alt tap with the cursor free → the camera stops sinking every time; a `[input] Shift repeated after its key-up: released` line in the log is that case caught.
- [ ] On foot, sprint with Shift+W and let go of Shift first, then W, a dozen times → back to a walk every time.

## The spectator camera's speed and readout ([#1797](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1797))

In a window, `--frame earth --chunks D:/UnitSportSwitzerland/terrain_chunks`, Shift+T (pad: hold D-pad ↓) into the spectator.

- [ ] With a pad: tap RB / LB, then hold each → a notch a tap, a smooth ramp held (2 m/s to 100 km/s in ~4 s); the readout top right; the hints list Faster RB / Slower LB.
- [ ] In a headset: the right / left trigger while spectating → faster / slower, the readout readable on the VR panel; the triggers do nothing else there.
- [ ] Climb from Geneva to ~300 km at full speed, fly east to Asia (~1 min, ~10 s boosted), come down → the speed grows with the altitude by itself, nothing freezes or hitches on the way, the generated ground is under you when you land.

## Back into the body after a long spectator flight ([#1814](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1814))

In a window, `--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks`, Shift+T into the spectator.

- [ ] Fly to Asia through Space at full speed, come down, press T above 50 km and keep descending → the body takes over once the ground is in, standing upright on it, the world drawn round it; no `create_frustum_points` in the log. If a `[camera] ... could not be drawn` or `[player] ... a non-finite ... was put back` line shows, the view is still drawn: send that line (it names the cause).

## The earth fill's walls and ledges north of Riddes ([#1788](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1788))

In a window, the earth playtest's launch (`--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks --at 2578113,1115406 --date 2027-07-15`), the rebuilt pyramid on D: (`cube_global`, Nov 13).

- [ ] Fly from Riddes north over the generated slopes (2578980,1116051) and south over the meadow at 2579661,1108305, low and at 1.5 km → no pale wall along a straight line or a V anywhere in the generated ground.
- [ ] Climb to ~1.8 km over 2580090,1116823 and look NE while the far ground loads, then fly towards it → no wall or overhang where the finer ground takes over; a step of a few metres at most where the bare far ground meets the forested leaves.

## `/locate + parking entrance` on leaves ([#1772](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1772))

Offline, `--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks --at 2502137,1117793`.

- [ ] `/locate building + parking entrance`, then `/go` on the first answer → you land at a garage door with its access road (no longer at 2502137,1117793, whose earth building is a shop without one); a car drives down its ramp.

## GPX replay and its video export on leaves ([#1752](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1752))

In a window, `--frame earth` with a real recording on real leaves (e.g. `--leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks --gpx <a ride in the region>`), each against the same without `--frame earth`.

- [ ] Watch the replay in Chase, then press C into Absolute Cinema and Absolute Racing → the runner and the course line lie on the ground; Cinema cuts to the climbs and corners ahead (the log says `[cinema] ... N tiles, M events` with tiles > 0).
- [ ] Turn the road snap on (R) on a ride along roads → the status says on, the runner keeps to the road.
- [ ] Export the video at 30 fps → every frame has its ground and buildings (no blank or half-loaded frames at the start or along the route); the file plays. Known: no sightline cut through buildings and no tile prefetch on the leaves yet.

## Ski slopes and marina boats on leaves ([#1735](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1735))

Offline, `--frame earth --leaves D:/UnitSportSwitzerland/test_b3/row7/cube --chunks D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks --at 2583954,1109157 --date 2027-01-15` (La Tzoumaz); and `--chunks fixture:fun --frame earth`.

- [ ] Ski down a run at La Tzoumaz on skis with a pad and in VR (keyboard validated in the earth playtest, [#1775](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1775)) → the HUD names the run, the snow under you grips as corduroy or ice as on flat, the poles line both edges and none stands doubled where two leaves meet; the corduroy has no seam at a leaf's edge.
- [ ] The same in a Quest (the standalone shader path) → the slope is drawn where the ground is, not shifted by 500 m.
- [ ] On `fixture:fun`, walk to the jetty off the beach and aim at a moored boat → it wakes and you can drive it; it comes back at its berth a while after you leave it.
- [ ] On skis at La Tzoumaz on earth (row-7 leaves as above), `/race` on skis with a friend online ([#1737](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1737); the ski map was validated in [#1775](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1775)) → the race goes down the runs.

## Furnished leaves under `--frame earth` ([#1613](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1613), [#1510](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1510))

Offline, `--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks --at 2500956,1117569` (Geneva's centre).

- [ ] Walk the streets, then drive a car through them for a few km → roads, paint, signals, buildings, trees and the lake are drawn as in the flat world; you stand and drive on the roads, never sunk into them, and the ground never shows above a road. Failed in the earth playtest ([#1775](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1775)): [#1768](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1768), [#1769](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1769), [#1770](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1770), [#1771](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1771), [#1772](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1772).
- [ ] Walk to a house's door and press E (pad and VR too), go in, come out → the door opens, the interior stands behind it, the way out lands on the street. Failed in the earth playtest ([#1775](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1775)): [#1765](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1765), [#1766](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1766), [#1767](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1767).
- [ ] A garage door with an access road, a door with a stoop → drive up the access road, climb the steps (both collide).

## Sites, yards and walking in on leaves, online ([#1707](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1707), [#1704](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1704))

A server `--frame earth --generated-world` and a client `--connect 127.0.0.1 --frame earth --generated-world --at 2588796,1118441`; a second client beside it.

- [ ] Walk up to a building site's skip and press E (pad and VR too) → the panel opens; the other player sees what you take go.
- [ ] Open a site office's door and walk in; in an apartment block ride the lift with the other player in the cabin → you walk through the doorway (no wall), both ride; nobody is sent back up from inside.
- [ ] Look at the parked cars and the site machines round you → they stand on the ground, turned as the bays and the road; aiming at one wakes it.
- [ ] Walk round a building site on a hillside leaf ([#1731](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1731)) → its yard is level, its edges blend into the slope without a cliff, and the road beside it is not buried or floating.
- [ ] Join a Battle Royale squad with a bot, go down and out → the bot takes your dogtag to a Postauto stop and you come back.

## Building-site pits on leaves ([#1687](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1687), [#1653](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1653))

Offline, `--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks`, at a real site at its foundations (`--constructioncheck` lists them), in a window.

- [ ] Walk to the pit's edge, look in, climb down the ramp, walk round the floor → the ground ends on a straight line at the sheet piles, brown walls down to a gravel floor, no ground over the pit and no gap round it.
- [ ] Mount the excavator, drive down the ramp and back up → it drives on the ramp and the floor, never falls through.

## The earth ground's look (PR [#1642](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1642), [#1634](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1634), [#1632](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1632), [#1633](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1633), [#1635](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1635))

`--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks --at 2500650,1117640` (Geneva), in a window, against the same without `--frame`/`--leaves`.

- [ ] Walk the Jardin Anglais and the Rhône's banks in Realistic− and Realistic+ (`/style`; Cartoon validated in [#1775](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1775)) → grass, paving and stone banks look as in the flat world (painted grass, textures in Realistic), never pale mint or white.
- [ ] In the headset (PC VR, then the Quest at Very low): the same lawn and lake → the ground in the standalone look, no seam lines.

## The earth world's ground frame turns ([#1612](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1612), [#1512](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1512))

`--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks --at 2500956,1117569` (Geneva), in a window. Each re-anchor (every 3 km) prints `[origin] shift N ... turned: tilt 0.0269°`.

- [ ] Walk, then drive a car, NE for 4 km across a re-anchor → no jump, no hitch in the view or the steering, the body stays on the ground, the horizon stays level. Failed in the earth playtest ([#1775](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1775)): [#1763](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1763), [#1764](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1764).
- [ ] Patterns ([#1627](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1627)), in Realistic (`--style real-`): drive along a Geneva street across a re-anchor watching the asphalt and the roof tiles, then stand at the lake shore (`--at 2500700,1118300`) with `/seastate gamey` → no texture slides or jumps, the waves keep rolling the same way, a boat on them bobs with the drawn crests.
- [ ] The same in the headset (PC VR, then the Quest at Very low) → the textures hold in both eyes.

## The server on leaves under `--frame earth` ([#1610](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1610), [#1513](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1513))

A server and two windowed clients, all with `--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks`, both clients `--at 2500956,1117569` (Geneva).

- [ ] Walk, run and jump beside the other player, with the server also given `--bots 3 --botsat 2500956,1117569` → each sees the other and the bots standing on the drawn leaves (no hovering, no sinking), turning the way they walk.
- [ ] One client teleports to Riddes (`--at 2581500,1113300` on a rejoin) and back → the other sees it go and come back, on the ground both times.

## The fill and fixture courses on leaves, `--frame earth` ([#1614](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1614), [#1510](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1510))

B4's leaves: `--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks`.

- [ ] Start at `--at 2578113,1115406` (north of Riddes, the region's edge on a slope), walk and drive across into the real ground and back → no step, ledge or hole where the smooth generated ground meets the real one; a bank of at most a few metres over ~60 m is the hand-over. Failed in the earth playtest ([#1775](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1775)): [#1778](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1778), [#1779](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1779), [#1776](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1776).
- [ ] Fly 10 km out of the region over the fill → the ground keeps streaming under you (generated leaves take ~2 s each with their roads); no real relief stands up through the generated ground; from high up the far mountains are the real ones (the globe's coarser levels, a known gap).
- [ ] `--chunks fixture:straight --frame earth`, drive east 3 km with a car → the ground is there end to end and the car never drops through it (the road itself is drawn with PR 2), a re-anchor at 3 km moves nothing.

## Maps and GPX on the oblique stereographic ([#1581](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1581), [#1514](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1514))

On the real map (`--chunks D:/UnitSportSwitzerland/terrain_chunks`), at Scuol, where LV95's grid north is 2° off true north.

- [ ] The adventure map (M): drag, wheel-zoom from 2 to 128 px/km, pad stick and zoom → it pans and zooms smoothly under the pointer, the relief, fog, borders, places and pins stay on each other (no drift between them at any zoom), your arrow points along where you look.
- [ ] A Battle Royale round near Scuol: the map (M) and the minimap, turning on and off → the image, circles, towns and your arrow agree; with turning off, true north is up (the image's square a little turned); right-click waypoint and middle-click ping land where clicked.
- [ ] On skis at Scuol, the slope map → the slopes under your arrow are the ones you are on, the arrow points along your skis.
- [ ] A real GPX recording (`--gpx <file>`), run and cinema mode → the runner follows the road as before, the ribbon on the ground, the speed and distance read as the recording's.

## GlobalPos holds ECEF ([#1544](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1544))

On the real map (`--chunks D:/UnitSportSwitzerland/terrain_chunks`), at Geneva and at Scuol, where the grid turns 0.95° and −2° from true north: what was laid in metres east and north is now in true ones.

- [ ] Two clients, one at Scuol: walk, drive and fly past each other → the other is drawn where it is and faces its way (no degree's turn, no lag-free jump), a remote car's wheels line up with its road.
- [ ] At Scuol, a festival or errand site with stalls round it, a Schwingen ring, a sword dummy (`/dummy`) → set out round their centre as before, nothing half a metre into a wall; a sword hit lands where the blade is.
- [ ] The adventure compass and the VR watch's notch on a tracked target at Scuol → both point at it within a degree.

## True north ([#1533](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1533))

At Geneva (`--chunks D:/UnitSportSwitzerland/terrain_chunks`, `--tp` to the Jardin Anglais), where true north is 0.9° east of grid north.

- [ ] In an A320's cockpit at the airport, on stand, nose along runway 04 → the PFD's heading tape and the ND read about 046° (the runway's grid 46.5° less 0.9°), the track diamond on the heading when rolling straight; the AP HDG line agrees with the FCU.
- [ ] In the headset, look at the watch (left wrist) while turning on the spot → the bezel's red N stays on true north (about 1° right of the world's −Z here), the notch points at a tracked target.
- [ ] Free roam with the compass on, facing the Jet d'Eau → the strip's bearing matches the debug readout's "facing" and the GPS, all within a degree.

## The space shuttle ([#1494](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1494))

On the real map (`--chunks D:/UnitSportSwitzerland/terrain_chunks --airports <its airports.json>`), offline, at Geneva.

- [ ] Walk up to the shuttle on Geneva's cargo apron (and Zurich's) → it stands there, E gets in; the intro card names the drive's key.
- [ ] Take off at full rockets (Shift / RT), climb steep, gear up → the roar and the plumes, past 60 km the HUD reads ORBIT; Z (D-pad ↑) starts the drive, the hum; the levers set its speed; the stick flies it like a plane; Z again → a circular orbit, quiet.
- [ ] Come home: drive down over Switzerland slowly (lever low), out of the drive below 50 km, glide in on the outer glideslope with the speedbrake, flare at ~200 kt → lands on the runway; does the brick's glide feel right?
- [ ] From orbit, nose back and a short burn → re-entry: the plasma round the belly and nose, the roar, HEAT on the HUD; no damage.
- [ ] Pad: the whole flight on a pad (triggers the rockets, D-pad ↑ the drive). VR: grip the guarded switch on the centre console, right of the commander's knee, and throw it forward → the drive switches (and the R stick ↑ does too).
- [ ] Online, a second client watching → the plumes, the drive glow, the plasma and the sounds on the other's copy.

## `/movespeed` ([#1487](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1487))

On the real map (`--chunks D:/UnitSportSwitzerland/terrain_chunks`), offline, then on a server as an admin with a second client watching.

- [ ] `/movespeed 10`, run across a valley, then `/movespeed 100` → the run is that much faster, terrain keeps streaming in ahead (or says why not), no fall through the ground; `/movespeed 1` is the normal run again.
- [ ] At x5: swim across a lake, climb a crag (Adventure on), fly in creative mode (T) → each is five times as fast; footsteps and head bob still read as a run.
- [ ] Online at x10 while the other client watches → your body runs smoothly over there, no rubber-banding; a non-admin typing `/movespeed 5` is refused.
- [ ] Pad: the chat's "/" picker offers `/movespeed` and its `normal`, `2`, `5`, `10` to an admin; VR: the same through the quick menu's Chat wedge.

## Server regions ([#1456](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1456))

A server on the real map (`tools/wt.ps1 1456 net`, or `--server --chunks D:/UnitSportSwitzerland/terrain_chunks`): its manifest origin is ~45 km from Riddes, so play there now runs in a region of its own (the server log says `[regions] made region ...`).

- [ ] At Riddes, `/bot add 3`, then `/bot drive 400` → the bots walk to a parked car, get in and drive; they bump into parked cars and trunks, not through them.
- [ ] A Battle Royale on the real map with bots (`/br bots 6`) → the bots land, loot crates, fight and use the Postauto stops as before; none falls through the ground or freezes after the landing.
- [ ] Two players, one at Geneva and one at Riddes, with bots round each → each sees its bots walk smoothly; `/bot list` on both; nothing jumps when a player teleports to the other (`/city`).

## Orbits ([#1480](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1480))

In a window with the globe (`--cube-global` on D:, or the shipped levels), offline in a UFO (R, Mounts).

- [ ] `/orbit 400` heading east → the saucer is 400 km up, the HUD reads `ORBIT 7.67 km/s 400 km Pe 400 Ap 400`; the Earth turns under you, a full turn in 92 min; no shake of the saucer or the globe, nothing jumps every 2.6 s when the world re-anchors.
- [ ] `/orbit 400` heading north and stay ~15 min (or `/speed 8`) → over the pole and down the far side: the globe stays right, the saucer steady (the Space frame is built without LV95 there).
- [ ] Climb the spectator or the UFO slowly from 60 to 260 km over Switzerland, looking down → the flat tiles dissolve without a swing or a seam; at 250 km the frame starts to turn (log: `the Space frame turns`) and nothing on screen moves; coming down, nothing moves at 240 km either.
- [ ] The space drive: the stick and Space / Ctrl push gently, boost hard (three g); Pe and Ap move as expected; boost retrograde until Pe is under the ground → down through the air (it slows), the hover takes over at 50 km without a jolt, and it flies home.
- [ ] The same on a pad (L stick, RT / LT, L3 boost) and in VR (the same through the pad mapping: triggers, L stick, stick click).
- [ ] Climbing in the hover past 60 km (Space held for a while) → it keeps climbing slowly on its 12 m/s² against gravity; let go and it falls back, the hover catching it below 50 km.
- [ ] Two players online, both admins, `/orbit 400` together → each sees the other's saucer beside it; crossing the meridian 172.56° W the other may jump up to 31 km for a second or two (known, #1443 G2's wire).

## The globe and the air from above ([#1478](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1478))

With the `--cube-global` region on D: (`D:/UnitSportSwitzerland/cube_global`, or `--globe <dir>`), spectator or UFO, real sky (play, not a shot run).

- [ ] Desktop, live: the spectator from a Lausanne street (`--origin 2538300,1151200`) straight up to ~12,000 km and back, boost held → the globe fades in above 15 km with no pop; the sky darkens to black by 40 km; the generated fill dissolves at 50-80 km and every flat tile at 150-250 km without a hole; nothing jumps at 60 or 50 km; the whole Earth sits under you with the stars; coming down, the flat world comes back in the same order.
- [ ] VR, live (PC VR, then the Quest standalone with the shipped levels 0-2 only): the same climb as far as the headset's flight allows → no flicker or swimming of the globe in either eye; on the Quest the flat world sinks out of sight at its half-way heights instead of dissolving; frame rate holds.
- [ ] A clean clone with Git LFS, no D: data: the globe still draws from `assets/bodies/earth` (levels 0-2), softer below ~1,000 km.
- [ ] At 120 km by day, then at dusk and at night → stars by day up there; the limb is a blue band over black; the terminator lies where the real sun puts it (not where the moon is at night).
- [ ] Frame time at 120 km looking at the horizon, and while climbing fast (tiles streaming) → no hitch over ~30 ms.
- [ ] The same on a phone or the Quest (Mobile renderer, maybe a 24-bit depth buffer) → no flicker between globe tiles or against the flat tiles far out.
- [ ] Stay up across midnight at the end of a month (or start a game on the 1st with a save from the day before) → the globe's colour changes to the new month's without holes.

## Account management on the website ([#1360](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1360))

After the deploy with `--setup` (the new Caddyfile), on https://unitsport.infrack.ch.

- [ ] The site's header, signed in: the name is a link to `account.html`. Change the name there → the header and the page show the new name; a taken name says "That name is taken".
- [ ] `account.html` → Email me a link: the reset mail arrives and its link opens `reset.html` (no 404).
- [ ] The dashboard: open an account, Rename it → the list and the detail show the new name.
- [ ] The game, signed in to the official server: Account screen → Manage your account on the website opens the page in the browser. Rename there, come back to the game → the Account screen shows the new name. With a pad: the button takes focus and A opens it.
- [ ] On the deployed server, with its saves from before: join under your usual name → your bank balance, buildings, placed things, farm stand and BR career are all there (the server log says each was claimed). Then `/name` something else and rejoin → still yours; `/br stats`, a stand's sign and the pinball board show the new name.
- [ ] `/admin list` shows names; `/admin add <name>` for an online player and for one who left (last seen); an old admin by name shows "(by name, not seen since)" until they join.

## Player birthdays ([#1423](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1423))

Set your birthday to today on the Account page (title screen, the account button), with a year and "Let other players see it" on.

- [ ] The Account page's Birthday row: pick a day, a month, a year by mouse, by pad and by VR laser; "31 April" says it has no 31st; Clear empties it.
- [ ] The title screen: "Happy Nth birthday, <name>!" under the account name, in amber; the profile picture wears the party hat, its tip not cut off.
- [ ] Signed in: set the date, sign out, sign in on another machine (or after deleting the birthday fields in `settings.json`) → the date comes back from the account.
- [ ] In the world: the party hat on your head (third person); the gift in the pack with a greeting; Open it → a collectible hat, a party hat, a cake, 3 rockets, CHF 30, paper over your head.
- [ ] Wear each collectible hat (and see `--models,test_output/models`, Headwear) → none clips the face or floats; hair under the propeller cap is hidden.
- [ ] Set the cake on a restaurant table (seated and standing), on a terrace table and on grass → it sits on the top; E takes slices, the cake loses one each time; gone after 8.
- [ ] A Polaroid and a phone selfie by the cake → the print has confetti on the border and bunting at the bottom.
- [ ] Light a rocket at night → a minute of fireworks overhead, the finale of rings; a second rocket at once is refused and kept.
- [ ] Two players online, the server on today's date: the joining celebrant's chat line with the age; the other player looks at them → "Wish <name> a happy birthday" on E/Y; the wish → paper and chime for both, the celebrant's toast counts the wishes; a second wish is not offered; `/birthday` lists them.
- [ ] A server with bots free-roaming: a bot within 40 m walks up, wishes you, waves.

## Buildings meet the ground ([#1417](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1417))

`--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2597738,1119166` (Sion, a hillside door that gets a 3-step stoop); Lausanne `--at 2538476,1152508` (a 12 m plinth).

- [ ] Walk up to the Sion door: the stoop's steps climb on foot (keyboard, then pad) up to the sill, no jump, no catching on a tread; walk off it back down.
- [ ] A downhill house in Lausanne/Zermatt: no dark slot or daylight under its uphill-to-downhill walls, the plinth reads as a basement storey, in Cartoon and PS1.
- [ ] Fly out over the building rings (strides 2, 4, 10, about 1-3 km): no sliver of daylight under a house at the ring change, and no footing poking out of the ground.
- [ ] A door whose ground rises in front of it: the sill sits on a level landing, the door opens and you walk in with the interior floor at the sill.
- [ ] Realistic style: the plinth wall and stoop show plain masonry, not a roof texture.

## Pool ([#1324](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1324))

BowlinGland (Gland): `--chunks D:/UnitSportSwitzerland/terrain_chunks --origin 2510000,1140000 --enter bowlingland`, a pool table by the bar.

- [ ] E at a table → a place, the camera down behind the cue ball (ball in hand from above for the break); A / D aims, Shift fine, W / S follow or draw (the prompt shows it); hold Space and let go → the power swings up and down and the shot goes off at the power shown.
- [ ] The same on a pad (left stick aims, right stick nudges, A strikes, B steps back) and on a phone (stick aims, Bowl strikes).
- [ ] E again alone → a bot sits opposite and shoots on its turn; the balls roll and turn, the stripes read as stripes, the clack, cushion and pocket sounds play; the HUD line says whose turn and what the last shot did.
- [ ] VR: E by grip at the table, then the pad's stick and A through `XrPad` play it (holding the cue is a gap).

## Darts ([#1324](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1324))

BowlinGland (Gland): `--chunks D:/UnitSportSwitzerland/terrain_chunks --origin 2510000,1140000 --enter bowlingland`, a dartboard on a wall.

- [ ] E within the throw line → the board fills the view, a yellow ring sways over the treble 20; W / A / S / D moves it, Shift finely; hold Space → the sway settles for a second or so, then grows; let go → the dart flies in an arc and sticks where the ring was (give or take a few mm), the thunk plays, the HUD says what it scored.
- [ ] Three darts, then the next player; a bust goes back; the checkout hint (e.g. "out: T20 D20") is right; E alone adds a bot that throws its visits.
- [ ] The same on a pad and a phone; VR through the pad (throwing by hand is a gap).

## Table football ([#1324](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1324))

A bar with a table (`/enter` a pub or a bar; the arcade's grouped tables too).

- [ ] E at the table → your side (red first), looking across; W / S slides your rods towards and away from you, Space kicks (the ball shoots up the table), Shift lifts the rods; the ball is served from the side; a goal moves a bead and says the score; first to 10.
- [ ] E again alone → a bot takes blue and plays; online with a friend, each sees the other's rods and the ball smoothly (it's streamed 20 times a second).
- [ ] Pad and phone the same; VR through the pad (gripping the handles is a gap). Does it feel playable, and are the kicks strong enough?

## Air hockey ([#1326](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1326))

An arcade (`/enter` one; Billard Bluff, Geneva, has one on its ground floor).

- [ ] E at a table → your end, looking down it; the stick drives the mallet as you see it, Shift for full speed; the puck clacks off the mallet and rails, a goal buzzes and counts on the scorer; first to 7.
- [ ] E again alone → a bot takes the other end; online, the other player's mallet and the puck move smoothly.

## Arcade coins, tickets and prizes ([#1326](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1326))

An arcade, with some cash in your pocket (`/enter` one; Billard Bluff, Geneva).

- [ ] E at the change machine → 5 CHF become 5 Batzen (a clatter, a toast); with less than 5 CHF it says so.
- [ ] At air hockey, Jump → a Batzen goes in and the puck comes out; with none, it points you to the change machine. At the game's end, tickets print into your pack (two a goal, eight more for the winner).
- [ ] E at the prize counter → the panel: your tickets, each prize and its price, the ones you can't afford greyed with how many more; Swap gives the prize (it's in the pack, the plush throws like the Blåhaj). Pad and VR pointer work it; Esc / B / E closes it.

## Claw machine ([#1326](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1326))

An arcade's claw machines (by the door), with a few Batzen.

- [ ] E at the machine's front → looking in; Jump puts a Batzen in (the countdown starts at 30), the stick steers the claw as you see it, V looks from the side to judge depth, Jump drops: down, closed, up, back to the chute. A win drops the plush into your pack with a jingle; a near miss says so.
- [ ] Does it feel fair? (right over a prize wins about half the time, a few cm off much less, and a prize can slip on the way up.)

## Arcade machines' games ([#1326](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1326))

An arcade with uprights, a racer twin, a dance machine (Pixel Paradise in the fun world has them all).

- [ ] E at an upright → its screen fills the view, attract mode (title, INSERT BATZEN, high scores by turns); Jump puts a Batzen in and Snowball Patrol (or Col Rush, by the machine) starts on the screen; play it to the end → tickets, and your name in its high scores; a friend online sees "NOW PLAYING" with your name, then your score.
- [ ] The racer twin's Col Rush (steer, forward faster) and the dance machine's Yodel Beat (the four directions on the beat): are they fun for a minute, and readable on the screen at that distance?

## Zoom-aware detail ([#1433](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1433))

`--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2538500,1154500` (above Lausanne), the camera item in hand.

- [ ] Aim the camera and zoom from 35 to 200 mm and back over the town and a forest → no holes in the forest (trees neither 3D nor billboards), no flicker at the zoom steps beyond the usual crossfade band; far houses, signs and parked cars appear while zoomed.
- [ ] At 200 mm, pan slowly across the town for ~20 s → no stutter beyond the tiles refining; the terrain sharpens in the new direction within a few seconds.
- [ ] Binoculars (9°) and a gun's aim do the same; leaving the aim, nothing stays refined in a way that costs frames for long.

## No CD burns on an online client ([#1414](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1414))

An exported build, a fresh `user://` (so the default CDs are still to burn), joining a remote server alone.

- [ ] Quit, start offline → the default CDs burn then; the game and its sound stay smooth while they do (a few cores only).

## Wide tile heights, France terrain ([#1400](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1400))

Needs a v3 region (`tools/build-france.sh test mont-blanc` on the NAS, copy `terrain_chunks_france_test/mont-blanc` and point the game at it with `--chunks`).

- [ ] Start the game on the Mont Blanc tiles, walk to the highest cell (about 4,779 m): does the ground reach it (no flat top at 4,700 m), the terrain look right and the Swiss region still load unchanged afterwards?
- [ ] Camargue tiles (`camargue`): the lowest ground is below 0 m (-1 m) and the player stands on it without falling through.

## Sit on chairs, benches and terrace seats ([#1385](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1385))

`--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2499794.3,1117466.5` (Trois Verres, Geneva).

- [ ] A terrace chair, E → seated facing the table, the figure on the chair (third person too); walk off → up.
- [ ] Seated at the table, E → a fondue on that table, not standing up; the hint says Stand up on the jump; Space → up.
- [ ] Inside a restaurant: a table's chairs, a banquette, a bar stool, a high table's stool → each seats you on it, not in the air or in the table.
- [ ] A home: a sofa, an armchair, a dining chair; a church pew; a bench.
- [ ] Pad: Y sits, the stick or A stands. VR: grip a chair → seated.
- [ ] Online: a second player sees you seated on the chair.

## Fondue at a table ([#1384](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1384))

`--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2499794.3,1117466.5` (Trois Verres, Geneva), adventuring on.

- [ ] Walk the street past restaurants → no "Start a fondue" prompt anywhere but at a table.
- [ ] Stand at a terrace table, E → the caquelon stands on that table; a friend's E there sits them at it.
- [ ] Inside the restaurant, at a table, E → the same; at the bar or in the doorway → no prompt.
- [ ] Pad and VR: the same interaction where E works (the pot's existing button).
## Venue music from the street ([#1386](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1386))

`--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2499794.3,1117466.5` (Trois Verres, Geneva), and any bar or club at night.

- [ ] Stand at a venue's door → its music clearly heard, quieter than inside; walk away → it fades and dulls within some 20 m.
- [ ] Two venues side by side → each heard at its own door, neither drowning the street.
## Venues and shop units: their own door and a glazed front ([#1327](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1327))

`--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2499805,1117476` (Trois Verres, Geneva; `--venuecheck --venuedoors "Trois Verres"` prints its door).

- [ ] Walk the street past a block with shops under flats → each shop has its own door and a glazed front of 1.1 m bays, a stone plinth, a fascia; no window of the facade's grid peeks round the glass.
- [ ] Walk in by a café's or a restaurant's own door → straight into its guest room, no lobby; inside, its windows stand where the bays are outside.
- [ ] Look through the panes by day and by night → a room behind, tinted to the venue, warm at night; the name sits on the fascia, an awning clears it.
- [ ] Trois Verres → its door on the school's west wall; its room is narrower than its front (a known limit): judge how it reads.
## Fun world ([#1397](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1397))

Play solo > Explore > world "Neon fun world" (or host it). Spawn on the plaza.

- [ ] The look: violet sky with stars, the striped retro sun on the western horizon, wireframe mountains all round, the grid floor beyond the course, neon edges on the roads and venues, palms and lamp posts. In Cartoon, PS1 and Realistic (`/style`): anything washed out, too dark or flickering (the floor's edge at the course's border)?
- [ ] Venues: enter Strike City (bowl a frame), Laser Palace (a showing on), Pixel Paradise (pinball), Café Miami and Sunset Diner (terrace tables), Club Turbo.
- [ ] Race track: take a pit car, `/race start` near the track; the kart loop with a kart. Is the 14 m track width right, do the neon edges help or distract?
- [ ] Grand circuit (all round the course): take a car from the grid on the south straight, `/race start` there: does the race follow the whole lap, are the chicanes, the esses and the crests fun at speed, is anything too tight for its radius?
- [ ] Airfield: take a small plane from the apron, fly the air rings from the runway's west end: does the next ring read (pink, larger), is the panel on the right readable, does the time stop at the last ring? On a pad, and in VR (the panel is not shown there).
- [ ] Snow hill: skis or snowboard on the slope, the T-bar up.
- [ ] Neon Arena: the concert plays whenever you come.
- [ ] Festival field: Fahnenschwingen, Schwingen ring, alphorns, the stone all open.
- [ ] Stunt park: kickers, gap jump, half-pipe and bowl with a car, a motorbike, skis: fun or frustrating, too steep, too small?
- [ ] Truck yard: reverse the Scania into a dock bay between the trailers, back the tractor under a trailer between the containers, the L alley, the drawbar train's box; the pickup's speedboat down the slipway.
- [ ] PvP block (hosted, with a friend): weapons from the crates hurt only while both stand inside the red outline; nowhere else.
- [ ] Leave to the title and play the open world: no fun world venue, arena, festival field or dusk left behind.

## Phone: interact pills, pause menu ([#1354](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1354))

On the Android phone (a test APK).

- [ ] Walk up to a building's door, a shop counter, a loot cupboard: a cyan pill names it ("Open the door") on the right edge; a tap does it.
- [ ] II (pause) on a phone held sideways: every entry down to Quit can be reached (it scrolls when it does not fit), Leave to main menu works.

## Loading and PC responsiveness ([#1382](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1382))

- [ ] Load the open world offline and join the server with a browser, a video and the task manager open: does the PC stay responsive while loading (mouse, windows, video), does the loading screen stay near 30 fps, and does the game's own frame limit come back once in the world? → nothing stutters outside the game; the world still loads about as fast.

## Faster rejoin ([#1387](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1387))

The real server (unitsport.infrack.ch, HTTP mirror and Linux deploy), which loopback cannot stand in for: join it twice from the same install, the cache kept between.

- [ ] First join, then leave and join again: the log shows `index of the last visit to this server merged at boot`, `the copy from the last visit is still the server's` for the horizon and places, and one `[horizon]` line, not two. Is the second spawn clearly faster, and does the horizon fill in behind you instead of holding the loading screen?
- [ ] After the server is updated (new tiles or a new `horizon.bin`), join again: the log says the index changed and the files stream, nothing stale is drawn.
- [ ] Join an older server (no `AssetKind.Digest`): it joins as before, one "not available on the server" line for the digest.

## Sword combat ([#1374](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1374))

`/spawn sword` (admin), put it on the hotbar, `/dummy`; on a server also `/pvp on` with a friend, `/bot add 1`, `/bot arm sword`, `/bot swing`.

- [ ] Feel of the combo: five taps in the rhythm chain the five distinct swings (diagonal, backhand rising, spin, thrust with a lunge, jump and slam). Does each read as its own move from behind in Cartoon and PS1, are the wind-up, the whip and the settle readable, is the lunge a good size and stopped at the target?
- [ ] Standing still versus walking forward gives two sets; do the repeats look varied, not looped? Does the body blend in and out of walking without a snap?
- [ ] Charged blow (hold after a swing, let go after about half a second): crouched wind-up and spinning release; plunge from a ledge: tucked fall and the kneel; dodge in each direction (roll forward, backstep, sidestep).
- [ ] Hit feel: hit-stop, shake (try the screen-shake setting), pad rumble, damage numbers and the dummy's recoil; is the finisher's weight right, is it too much on repeat?
- [ ] The blade's trail through the active frames: visible and not distracting, in Cartoon and PS1; the backhand mirrors it.
- [ ] Lock-on: Middle button / Z / R3 locks the target nearest the view, the camera eases round, the body faces it; does a soft lock turn a swing to a target a little off the aim?
- [ ] Pad: RB swing, B dodge (the pad's crouch and slide are off while the sword is drawn), R3 lock (the view switch is off). VR: trigger swing, B dodge, R3 lock, and the stamina bar is missing there.
- [ ] Hits are the blade touching: does a hit ever count when the blade visibly misses, or a visible touch not count (try the edge of the reach, a moving target, a dummy and a player)? `--sworddebug` shows the capsules.
- [ ] Impact frame: a finisher and a full charge flash the screen with speed lines and punch the view in; Settings > Impact frames turns it off. In VR there is none (only the hit-stop and the spark): is that enough?
- [ ] The grip: the handle sits in the closed fist, no sliding or popping through the combo; the free hand is a quiet counterweight, goes to the handle on the finisher and the charged cut and back without a pop.
- [ ] Auto-holster (#1369) with the sword: it is not put away by a dodge (Shift shares the sprint) nor mid-blow; after about 8 idle seconds it is holstered and Aim or comma draws it again.
- [ ] With a friend: they see your swings and the same variants, the dummy's hits, your knockback on them; a dodge in time avoids a blow.

## Wheel zoom, holster, fading hotbar, hand chip (PR for [#1369](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1369))

On foot in third person, anywhere (`--world fixture` does).

- [ ] Sprint (Shift) and turn the wheel: the camera zooms in and out, the hotbar does not move. Alt + wheel steps the slot; releasing Alt after a wheel step does not free the cursor (a lone Alt tap still does).
- [ ] Press the number of the slot in hand, and `,`: the item leaves the hand and comes back. Does the chip (bottom right) read well dimmed as "holstered", and "Empty hand" on an empty slot, over snow and over a dark scene?
- [ ] Leave an item alone for 8 s: it holsters by itself. Does 8 s feel right? Every item goes away, the hammer, rod and detector too; aiming, a camera held up and a cast line do not.
- [ ] Start sprinting (Shift / L3) with an item in hand: it goes in the pocket at once and stays there after the sprint; Use draws it on the run, and a new sprint start holsters again. Does it feel right (not annoying when you want the item while running)?
- [ ] Pad: tap D-pad right steps the slot; hold it (about half a second, a tick) holsters or draws. Does the tap feel late now (it fires on release)?
- [ ] VR: hold the grip at the right hip for a third of a second (buzz): the item goes away, again it comes out. A quick squeeze there still steps to the next slot.
- [ ] Settings › Gameplay › Hotbar: Always, Fade out (default), Hidden. In Fade, change slot / holster / use an item / open the quick wheel: the bar shows for about 3 s then fades smoothly. Is 3 s right?
- [ ] A second player sees your hand empty when you holster and the item come back when you draw.
- [ ] Touch (phone, or `--mobile`): the hotbar stays always visible and there is no chip.


## Fasnacht ([#1364](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1364))

`--festival test --date 2027-02-04 --world fixture` (Luzern's: the Larven stall 9 m west of the fixture's start, the Guggenmusik stage 14 m east and 6 m north); `--date 2027-02-15` and the clock at 04:30 (`--time 4.5`) for Basel's Morgestraich with its lantern 11 m north; or online on the western map in the real dates (easter-52 for six days, easter-41 for three, relocated to the region's largest town).

- [ ] Look at the six Larven on a figure (Waggis, Alti Dante, Harlekin, Teufel, Fritschi, Ueli: model viewer Figures / Hat - Larve...), in Cartoon, PS1 and Realistic: do they read as faces at game distance, is the Waggis's nose funny and not scary?
- [ ] The Larven stall: E takes a mask and a bag of Räppli once a day; the mask goes on from the pack; others see it. With nothing on the head, the festival's own mask (Fritschi in Luzern's window, Ueli in Basel's) is worn.
- [ ] Räppli: Use with the bag in hand throws a handful; does the paper look and fall like confetti in all three styles, does a second player near see it, is the toss sound good? Ten handfuls pay 3 Batzen.
- [ ] The Guggenmusik: E at the stage, the count-in, tap on every note (LMB, pad RT, VR trigger). Is 120-140 BPM playable on the drum (40 notes in 15 s) on the pad and with the VR trigger? Do the snare, bass drum, trumpet and sousaphone sound like a Gugge (loud, a bit sour)? With two friends on the other voices, does "in sync" feel earned (the din's result line)? Esc leaves; walking away ends the song.
- [ ] Basel's Morgestraich at 04:00 of day 1: do the street lamps and lit windows really go out (houses, street lamps, props) while the lanterns shine, is it dark enough to be an event, and does the drum roll with the saying land? At 05:30 do the lamps come back?
- [ ] The stage, the stall and the lantern as props at night and by day (Cartoon, PS1, Realistic): readable, not z-fighting.
- [ ] VR: a grip at the stall, the lantern or the stage works through the pad route; tapping the notes with the trigger; striking a drum by hand and tossing Räppli by hand are not built.

## Sechseläuten ([#1363](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1363))

`--festival test --date 2027-04-19 --world fixture` (the pyre stands at the fixture's start, the Weibel 9 m east of it; `--sechsepace 1` makes a minute of the burn a second, `/time set 17:59` as admin lights it at once), or online on the western map on the real date (third Monday of April, relocated to the region's largest town).

- [ ] Look at the square: a ten metre pyre of crossed logs with a cotton-wool snowman on top (blue and white sash, a broom, red firecracker fuses round the head, a pointed hat), the Zunft Weibel with his staff and six guild banners. Cartoon, PS1 and Realistic: does it read well, and is the pyre not floating or sunk on a slope?
- [ ] At the Weibel E (pad Y) takes the purse once; at the pyre Use (pad X, VR trigger) steps the minute and E places the bet: is the picker readable, does the coin sound land, is it clear that the panel changes after you bet?
- [ ] The light at 18:00: the whoosh and bell, flames rising over about fifteen seconds with smoke, the glow on the square at night. Do the flames look like fire in each style, and are the billboards not clipping the logs too visibly?
- [ ] The bang: flash, the burst of sparks and the boom, the head vanishing, the pyre falling to glowing embers. Is it a satisfying moment, loud but not harsh? Is a bet on the right minute worth the wait (a median burn is 78 s)?
- [ ] After the bang E at the pyre grills a Cervelat; eat it (LMB, pad X): warm for 2 minutes. With two players: the board names both bets and the shares are fair by closeness.
- [ ] VR: a grip at the pyre or the Weibel works through the pad route; dropping a coin or stepping a dial by hand is not built.
## Chalandamarz ([#1361](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1361))

`--festival test --date 2027-03-01 --world fixture` (the Treichel stand is 45 m west of the fixture's start, the loop of seven stations round it), or online on the western map on 1 March (Scuol, Zuoz or Guarda, else the region's largest town).

- [ ] Look at the loop: the Treichel stand (wooden frame with five brass Treicheln, a blue board, a straw doll) and seven pennant banners on a ring of 45 m. Cartoon, PS1 and Realistic: do they read well?
- [ ] E (pad Y) at the stand begins; then ring with E (pad Y) on the beat while walking: does the drum at 120 BPM and the closing ring on the HUD feel like the same beat as the Treichel you hear when you press? Is it fair with real latency (Perfect 70 ms, Good 140 ms around the server's beat)? Is walking at a child's pace (1.4 m/s) comfortable while pressing every step?
- [ ] Two people in a party ringing on the same beats: "In step with <name>! +2" and the chime; do both see it, does the party's total on the Journal's Festival tab add up?
- [ ] Is "Keep walking!" / "Back onto the loop!" clear when ringing on the spot or in the square?
- [ ] VR: a grip at the stand begins and a grip on each beat rings (pad route through `XrPad`); swinging the hand like a cowbell is not built.

## Cinema panel: the cinema's films, stars, the server's films ([#1368](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1368))

At a cinema booth's panel (E at the screen half), online on a server where you are admin and one where you are not.

- [ ] On a phone: pick a film in the drop-down, Play the film → the hall plays it from its start, through the server.
- [ ] Pad (D-pad, A) and the VR laser: open the drop-down, pick, Play the film; reach the star and Server's films….
- [ ] Play a web link, press the star → it fills; the drop-down ends with "Starred: …"; close and reopen the panel, play it from there; press the star again → gone.
- [ ] As an admin, Server's films… → a window: a name and In the halls' rotation; Add → the chat says it was added with that name; the drop-down lists it for every player. As a non-admin the button is not there.
- [ ] Rotation off for a film, then restart the showings (screen off and on in a few halls) → halls never pick it by themselves; on → they may.
- [ ] Server's films… on a film already listed → Save renames it, Remove takes it off for everyone.

## 1 August ([#1362](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1362))

`--festival test --date 2027-07-31 --world fixture --pois fixture --august1hour 22.5` on a server, or online on the western map in the real dates (31 July and 1 August; held in Genève, else Lausanne or the largest town). `/time set 22:30` for the night.

- [ ] The ground: a lampion stand (striped roof, a string of paper lanterns), a fireworks stand, a village fire (log pyramid with a flame), the lampion post with its lanterns and a Swiss flag, a stop lantern at each of ten stops on a ring. Cartoon, PS1 and Realistic: do they read, and do the lanterns and flames glow at night?
- [ ] Höhenfeuer: from the village or a summit at night, flame billboards on the peaks round you out to the horizon (about one in four peaks under 2 500 m). Do they flicker, stay readable at 10 km and not pop when you walk? Does a paraglider over one of them climb?
- [ ] Lake fireworks at 22:00 game time: at Genève, Lausanne-Ouchy, Montreux, Neuchâtel, Zürich, Luzern and Lugano do the shells lie over the water, not over the town? (The quays and bearings are read off the map by eye: report any that are wrong.)
- [ ] The lampion: take one at the stand, hold it; others see its red light. Is it a pleasant light in each style and in VR?
- [ ] The walk with friends: two or three in a party at the post at night, E (pad Y) starts it; the HUD shows the stop, its distance and compass point; lag behind and the party is told to wait. Is the loop's length (565 m, ten stops) and the 30 m rule fair?
- [ ] Own fireworks: buy a box (20 Batzen) at the stand, light it at night with the use key (LMB, pad X, the VR trigger): the fuse hiss and a 40 s volley; others within sight play it too; is it loud and big enough but safe for the frame time on a Quest?
- [ ] VR: a grip at a stand or the post works through the pad route; lighting by hand is not built.

## Zibelemärit ([#1376](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1376))

`--festival test --date 2027-11-22 --world fixture` (four stalls in a row 4 m north of the fixture's start), or online on the western map in the real dates (fourth Monday of November, relocated to the region's largest town).

- [ ] Look at the lane: four booths with red-and-black awnings, onion braids hanging at one, tarts on a rack, an iron kettle with a glowing lid, crates of eggs under a bunting. At night do the lanterns glow warm? Cartoon, PS1 and Realistic: do they read well?
- [ ] E (pad Y) at a stall: "Taste at the Onion braid stall (free)" pays 6 Batzen with a bell; E again buys the braid for 6 Batzen with a paper rustle. Is the prompt readable and the outline round the stall right? All four stalls in a day pay the Marktgang.
- [ ] Buy six confetti eggs at the Konfetti stall and throw them (LMB, pad X, the VR trigger): is the burst of paper like the Räppli, does every fifth throw pay with the crack sound, is 16 Batzen a day fair?
- [ ] Eat the Zibelechueche and the Mehlsuppe (LMB, pad X): the soup warms for 3 minutes.
- [ ] VR: a grip at a stall works through the pad route; grabbing a braid or throwing an egg by hand is not built.

## Escalade ([#1352](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1352))

`--festival test --date 2027-12-11 --world fixture` (the Marmite stands at the fixture's start, the pot 9 m east, the start line 12 m west), or online on the western map in the real dates (second Saturday of December, relocated to the region's largest town).

- [ ] Look at the square: a cast-iron Marmite with a chocolate lid and a red-and-white band, marzipan vegetables and a little flag; a copper soup pot over a fire; the start arch; six torch posts on a ring of 55 m. Cartoon, PS1 and Realistic: do they read well, and do the fire, torches and lanterns glow at night?
- [ ] Two people in a party at the Marmite: E (pad Y) as the first says "You hold the Marmite", the other gets "take the other side now!"; the second's E smashes it. Is the saying readable, the crash and crumbs a good sound, the chocolate in both packs? A third party member near it is paid but cannot smash.
- [ ] The soup pot: one E feeds everyone of the party within 12 m; the others see "<name> ladles you a bowl of soupe". Eat the soupe (LMB, pad X): warm for 3 minutes.
- [ ] The Course: E at the start arch begins it with the horn; the panel counts the time and shows the next gate with its distance and compass point; the torch posts are easy to find; a bell rings at each gate and at the line. Is par (a good jog) fair, are the gate rings of 6 m forgiving?
- [ ] VR: a grip at the Marmite, the pot or the start line works through the pad route; gripping the lid or the ladle by hand is not built.

## Christmas market ([#1349](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1349))

`--festival test --date 2027-11-30 --world fixture` (the market stands at the fixture's start; `--date 2027-12-06` for the Samichlaus's day), or online on the western map in the real dates (Montreux, Grand-Rue).

- [ ] Walk into the market's lane: two rows of four stalls with the tree at one end and the Samichlaus at the other. At night do the lanterns, garlands and baubles glow warm? Cartoon, PS1 and Realistic: do the stalls, the tree and the Samichlaus read well?
- [ ] E (pad Y) at a stall: "Taste at the Glühwein stall (free)" pays 8 Batzen with a ting; E again buys the mug for 4 Batzen with a clink. Is the prompt readable and the outline round the stall right? Does a stall's counter face the lane on both rows?
- [ ] Drink the Glühwein mug (LMB, pad X): the mouth pose and the gulp look right; Settings > Gameplay > Alcohol off: no glass icon and no effects; real: a mug is 15.8 g, so a few mugs climb the glass icon.
- [ ] Taste at all eight stalls in a day: the last shows "Marktgang!" and the day's stall-hop has paid 80 Batzen; the Journal's Festival tab shows the Batzen and the party's points.
- [ ] 6 December: the Samichlaus's prompt reads "Take the Samichlaus's bag" and the sleigh bells play; the day before it says he comes on 6 December.
- [ ] VR: a grip at a stall tastes and buys (through the pad route); holding the mug to the mouth drinks it. Grabbing the mug off the counter by hand is not built.

## Schwingen at the Älplerfest ([#1315](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1315))

Online (a server and two clients), or `--festival test --date 2027-08-18 --world fixture`; the ring stands 20 m north of the festival's middle. `/schwing bot` works anywhere a bot is near.

- [ ] Walk to the sawdust ring and look at it: the prompt says "Wrestle: Schwingen"; E (pad Y) joins the queue, E again leaves it. With nobody else, a bot joins after about 8 s.
- [ ] In the bout: lean with the stick (screen-right is towards them, up and down lean round), throw with LMB (or X on a pad), hook a leg with RMB. Do the leans, the braced stance, each of the six throws and the thrown body read well from the side-on camera in Cartoon, PS1 and Realistic? Does the lying body sit in the sawdust, not float or sink?
- [ ] When they throw, the banner names the throw and tells how to answer; hold Shift (pad B) and lean the named way, or lean the counter. Is the 0.35 s window fair on a pad and at 100 ms ping?
- [ ] On the ground, mashing the punch key pins them or gets you out; do the winner's brush and the loser's dusting look right, and does the ring bell and thump sound good (sound player: Schwing*)?
- [ ] A won bout pays Batzen and party points (chat line, the Journal's Festival tab); a bout under 20 s or a forfeit pays the forfeiter nothing.
- [ ] VR: the stick leans (forward = towards the rival), B braces, the triggers throw; the head keeps its view. Gripping the belt for real is not built.
- [ ] The Schwingerhosen (jute trousers, Alpine set) wear from the inventory and look right in the Bottom slot (they are not yet sold or found: `/give` one).

## A video on a cinema hall's screen ([#1299](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1299))

`--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2499896.6,1117463.7 --detail high` (Cinémas du Grütli, Geneva), walk up to the booth. A dev build needs ffmpeg on PATH (yt-dlp too for YouTube); a release ships both.

- [ ] E at the screen half of a hall's booth panel → the projector panel opens, low on the screen. Paste a YouTube link, Play → within a few seconds the hall's screen, the projector beam, the port and the lens glow show it; its sound comes from the screen and the film music stops.
- [ ] Two players in the same hall (one online, one host) → the same picture at the same moment, the same sound; a third who joins later lands on the same moment.
- [ ] Sound: does the video's level sit right against the hall (too loud, too quiet), and is it heard from the lobby through the door?
- [ ] At High detail, walk into the beam → you wear the video and leave a shadow on the screen. Below High → the pasted picture.
- [ ] Pad: Y at the screen half, D-pad to Paste / a recent link, A → it plays. B closes.
- [ ] VR: grip the screen half → the panel on the VR panel, the laser picks Paste or a recent link.
- [ ] A Twitch live channel and an `.m3u8` live stream → they play (the players a segment or so apart: expected until the relay).
- [ ] Stop the video → the cat slides and the film music come back. Screen off → dark and silent.
- [ ] Perf: F3 Detailed while a 480p video plays in the hall → note the frame time against the slides.

## A cinema hall's video through the server ([#1298](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1298) phase 2)

- [ ] On a server, tick **Through the server** in the projector panel while a video plays → every player's picture turns a little softer (the server's copy), it goes on at the same moment, nobody's restarts.
- [ ] A phone (or the Quest) joins the hall → it shows the video and plays its sound through the server, on time with the desktops.
- [ ] Block the video's domain on one PC (hosts file) and play it → that player gets it through the server after a few seconds; the others are unaffected.
- [ ] A live Twitch channel through the server → every player on it sees the same moment (unlike each fetching it).
- [ ] Server bandwidth: three players watching through the server → about 1.5-2 Mbit/s each in the server's stats; nothing when nobody watches.

## Sharing a screen, a window or a webcam ([#1301](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1301))

- [ ] Projector panel › Share from this computer › a monitor, Sharp → the hall shows your screen about 1.5 s later, for you and the others at the same moment; text on it reads from the middle rows.
- [ ] Share a browser window playing a video, with **PC sound** → its picture (even while the game covers it) and its sound in the hall; the hall's own sound does not come back into it (no echo).
- [ ] Add a microphone → your voice over the PC's sound, both in sync with the picture.
- [ ] Share the webcam (with its mic) → your face on the screen, the mirror the right way for the audience?
- [ ] Smooth on a game or a video → motion looks fluid; note the upload in Task Manager (about 6 Mbit/s).
- [ ] Leave the cinema while sharing → after about 5 s the hall goes back to the slides; Stop sharing → at once.
- [ ] Pad: D-pad through the share pickers (OptionButton popups), A to pick, Share. VR: the laser on the pickers and Share.
- [ ] Play a video file… (an mp4 or mkv from your disk) → the hall plays it from the start, everyone at the same moment, its sound from the screen; at its end the slides come back. A file of several GB starts within a few seconds.
- [ ] **NDI** (needs NDI Tools from ndi.video; OBS's NDI output already checked by the scripts): host a concert and `/concert ndi on`, then in a cinema's projector panel pick `NDI: … (PGM)` → the concert's program camera on the hall's screen. With OBS: its sound heard in the hall, in sync with its picture, the same moment for two players. ([#1303](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1303))
- [ ] Walk into a cinema you never entered → some halls are mid-film: an open film (Sintel, Spring, …) or the cat slides, with its sound; a friend joining sees the same moment. `/cinema pool` lists the films; as an admin `/cinema pool add <a YouTube link>` → "Added …", and after a while new cinemas show it too.
- [ ] Play a 16:9 video, then a scope (2.39:1) film → the side curtains glide in to frame the 16:9 picture and back out for the scope one, smoothly, no jump; a dark opening scene does not close them on the picture.
- [ ] Projector panel › Display: Cover, then Stretch, then Contain with 4:3 and 1.85 → the screen, the beam (High detail) and the picture in the porthole's glass all show the same framing; the curtains glide to its edges; a friend in the hall sees the same.
- [ ] **VR sharp cinema screen** ([#1319](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1319)): in a headset, play a 2D film in a hall → the log says the screen is on a compositor layer; the picture is sharper than with Settings › VR sharp cinema screen off; it stays put on the screen as you walk and turn (no swimming, no lag); a seat back, another player's head, the curtains and your hands cover it where they are in front; Cover/4:3 framing as on the mesh screen; walking out of the hall takes it away; the menus' panel still draws over it.
- [ ] **Cinema video quality** ([#1319](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1319)): Settings › Video › Cinema video Low / Medium / High while a film plays → it restarts in a moment, on the clock with a friend's; High visibly sharper from the front rows; no stutter on your machine at High (CPU).
- [ ] **3D**: play a side-by-side or top-and-bottom film (a name with SBS / TB picks the layout, or the 3D picker) → with red-cyan glasses the screen has depth; untick Red-cyan glasses → the plain left picture. In a headset → each eye its own picture, real depth, no colour fringes. Does the depth feel right (eyes not swapped)? ([#1298](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1298) phase 6)
- [ ] Linux (X11): a monitor share and the PC sound (PulseAudio monitor). macOS: a monitor and a camera share (screen-recording permission asked).

## What E acts on is outlined ([#1291](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1291))

`--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2499896.6,1117463.7` (Cinémas du Grütli, Geneva), then walk in.

- [ ] At the booth's control panel, stand at its left half, then its right → the outline covers only that half, and the floating prompt says what it does (lights / screen). E does what the prompt says.
- [ ] Indoors: a cupboard, a fridge, a locker, a shop counter, a vending machine, a bank counter → each outlined alone (not the whole room), and the outline moves when you turn to the next one.
- [ ] A flat's front door, the street door from inside, an elevator's call button and its cabin panel → the leaf or the button plate is outlined; E works that one.
- [ ] Outside: a building's door (plain, a barn's pair, a garage's roll-up door), a building site's skip and crane ladder, a farm stand, a summit cross or stamp post, a reward chest → outlined while the prompt shows.
- [ ] Look: is the border readable over a dark cupboard, at night, through the Cartoon, PS1 and Realistic styles? Is a whole ski lift shed or another player outlined too much?
- [ ] Pad (Y) and VR (grip near the thing) → the same thing outlined as with the keyboard.
- [ ] A dropped item on the floor next to a cupboard: point at the item → only the item is outlined and the floating prompt is gone (the bar says Pick up).

## /locate and chat coordinates ([#1278](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1278))

Offline is enough for most: `--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2538000,1152500` (Lausanne), then `/locate castle`.

- [ ] Click a pin or coordinates in an answer → the choices list opens beside it. Esc closes the list, and the chat stays open.
- [ ] Choices › **Teleport** → you land at the point. Online, on a server run with `--no-teleport` and not as an admin, it is refused with a reason, and Teleport is not in the list at all.
- [ ] Choices › **Track** → navigation's marker, compass and guiding wind point there. Pick Track on the same point again → tracking stops.
- [ ] Choices › **Show on map** → the adventure map opens centred on a red pin with the place's name.
- [ ] Choices › **Copy**, then paste into the chat and send → the sent line shows the coordinates with a pin, and its own choices work.
- [ ] Pad: hold Back › **Chat** → the chat opens on the "/" picker. Build `/locate church + spire` with the D-pad and A only, then Send. Move up to an answer line, press A → its choices open. B closes the choices, then the chat.
- [ ] VR: Menu hold › Chat → the picker and a point's choices can be pressed with the ray.
- [ ] Judge the size: the picker and choices buttons are 30 px tall (the usual `UiKit.Button` is 38 px). Comfortable on a pad and a 4K screen?
- [ ] Dev region (6,699 tiles), first server boot with `user://cache/locate/` deleted → the `[locate] building index: … in N ms` line. Estimated ~50 s: note the real time here. During the build, `/locate apartment building` from a player should answer at once round them, with the "isn't finished" note only when something unread is nearer.
- [ ] A region with `pois.bin` → `/locate a lake`, `/locate station`, `/locate church` (named after the survey's church) answer with names.

## Public toilets by gender ([#1288](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1288))

`--chunks D:/UnitSportSwitzerland/terrain_chunks`; CinéVersoix `--at 2501700,1126110`, BowlinGland `--at 2510395,1140935`.

- [ ] In a multiplex or a big bowling centre's lobby, find the toilets at its end → a women's and a men's door with their signs over them, and the accessible WC's door. Open one → the room with the basins and mirrors beside the door, the stalls along its far wall.
- [ ] Walk in → one door to the room, then a door to each stall, nothing between; in the men's, urinals with screens along the lobby wall. Walking feels right: no snagging on the screens, the dryer, the doorways (0.9 m).
- [ ] E at a stall door → it swings into the stall and shuts again; step in and turn round with the door open → room to stand (the stall is 0.88 m clear). Pad: Y. VR: grip the door.
- [ ] Two clients: one opens a stall door → the other sees it open.
- [ ] A small town cinema, a café, a bar → a shared anteroom with a women's and a men's stall, or one WC with its own door and a sign. A village Beiz in a house → the house's WC has the sign and a door leaf.
- [ ] The light in the stalls (they have no lamp of their own; the washroom's reaches them) → not darker than the washroom.
- [ ] An IKEA → toilets in a low block along the back wall of the market hall, the stock room beside them.

## Geneva lag, doors, sound occlusion setting ([#1282](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1282))

`--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2500300,1118450` (Geneva).

- [ ] Spawn in Geneva, F4 or the perf overlay → steady frames near the GPU's time (measured 20 ms median, was 52 ms).
- [ ] Walk (no slide) into a house's open door, with the Adventure layer on → you go through, no climb up the facade. Push into a plain wall for a second → the climb still grabs it.
- [ ] Walk past a café or bar, then into one → its music fades in as you near it (it wakes within ~15 m of its reach) and plays inside.
- [ ] Settings › Audio › **Sound occlusion** off, stand behind a building from a playing car radio → heard as in the open; on → muffled again. Same row on a pad and in the VR panel.

## Interiors follow the building's outline ([#1294](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1294))

Generated world (the spawn's villages have an L, a U, a courtyard, a trapezoid and a bent block each within a few km: `--shapedcheck` prints where), or a real old town (Geneva above, Sion `--at 2594000,1120000`).

- [ ] Walk into an L-shaped house → rooms in both arms (a hall down the far arm with rooms off it), none out in the yard.
- [ ] Look out of a window on an angled wall → the day's light comes in through it like any other.
- [ ] VR: walk into an angled room → the walls hold you (teleport into the corner too).
- [ ] A house drawn on the web with an angled wall (`--house-layouts`, see `net/house-layouts`) → that wall is one straight wall in the game, its door in it.

## Doors placed where the plan has a way in ([#1329](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1329))

Geneva: `--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2499896.6,1117463.7`; `--outlinesurvey --key E_N_I` names a building's doors.

- [ ] Walk round a block of flats → its doors are on the street front, each into its own stairwell lobby; no door on its ends or at the back.
- [ ] Walk into a school or an office with a long wing → the wing has rooms and its own stair; its side doors open into them, and the wing joins the rest through an arch.
- [ ] A works of several halls → each hall wing has a floor, and you walk from one to the next through an arch.
- [ ] A side door on a stretch of facade no room reaches → it opens into a short corridor, square to the door, ending in an arch into the room behind; walk it both ways, no snag at its angled end.

## Cinemas: hall height, a panel per hall, aisles to the walls, the service door, film music ([#1280](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1280))

`--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2499896.6,1117463.7 --detail high` (outside Cinémas du Grütli, Geneva).

- [ ] Go in: the halls are three storeys high (8 m), not one.
- [ ] The booth (up the stair in the staff corridor): walk its whole length → nothing blocks the way, and every hall's panel beside its projector can be reached.
- [ ] At a hall's panel, E on its right half → only that hall's screen comes on; another hall's panel works its own. Its left half cycles that hall's lights. Same with the pad's interact and a VR grip.
- [ ] Online, a second player in another hall → sees each hall's screen as set; a late joiner too.
- [ ] In a hall: the side aisles run up against the side walls, the walkway along the back wall behind the top row, no drop anywhere.
- [ ] At the top of one aisle: walk up the steps to the service door, E opens it → walk through into the booth (onto its deck in a floor-level booth), and back down into the hall.
- [ ] A hall's screen on → its film music plays (Radio Swiss Classic; offline, the Film modules); off → it stops. Judge the five Film modules: drop any that do not fit.
- [ ] Grütli's third hall (and Empire's 3rd, 5th, 6th) is mid-film when you arrive: its door shut, lights off, the cat on, music playing. The others lit and dark; their doors shut too and open with E.
- [ ] Two halls showing side by side → different music in each (some halls play the radio, others the modules).
- [ ] Walk along a row's lane to a seat → no climbing through seats, the step down to the next row at the lane's front edge; E sits facing the screen, E or walking stands up. Rows staggered, the top row against the back wall.
- [ ] Switch a hall's screen off and on → another tune.
- [ ] Sit down → your seat's cushion folds down under you (and someone else's, online); stand up → it folds up again.
- [ ] Lights off in a hall → they fade over some seconds to dark but for the screen's glow; dim → between. Walk into another hall → its level at once.
- [ ] Look at a hall's port from the seats with the screen on → the picture faint in the hole, the lens glowing in the picture's colour; screen off → both gone.
- [ ] The lobby's music: the same level across the room.
- [ ] The beam: bright at the lens, nearly gone at the screen, faint from the side; walk into it → a dark wedge behind you in the beam, not only on the screen.
- [ ] Grütli from outside → one entrance, no extra doors round the building.
- [ ] The box office's glass → see-through, the cashier visible behind it.
- [ ] High detail, in a hall with its screen on, walk into the beam → the cat on you, your shadow on the screen.

## Stuck keys after a hitch ([#1284](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1284))

Windowed on Windows, with a heavy place to cause hitches (Geneva: `--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2500300,1118450`).

- [ ] On foot, hold Shift to sprint, let go of it during a hitch (a teleport or `/goto` far away freezes the game for a moment) → the log says `[input] Shift was let go during a hitch: released` and the player walks again within ~0.2 s, without pressing Shift again.
- [ ] Same with W held → the player stops.

## Versteckis, hide-and-seek in a village ([#1273](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1273))

Host a game: main menu › Host, then Activities › **Versteckis** › Open (bots fill the empty places).

- [ ] Real map, dev region: open a game near a village with a church → the play area rings the church square, the decor props stand in sensible places (none inside houses or in the road), and the hiders find spots.
- [ ] As a hider: open the Disguise radial, pick the hay bale, stand still among the bales → you can't tell yourself apart from the decor from 15 m (look with a friend or a spectator).
- [ ] As the seeker: wait out the blind count, then Tag and Sniff → a miss costs the cooldown, a catch shows in the results table.
- [ ] Pad: the radial, Tag, Sniff, Decoy, Sprint and Moo on the hotbar; hold Y at the church bell → it rings and your disguise drops.
- [ ] VR: hold the grip near the bell or the Höhenfeuer → the objective runs; the hotbar tools work from the wrist.
- [ ] Phone or touch: the Versteckis tab and the hotbar tools are usable.
- [ ] Windowed `tools/brcheck.sh` → the Battle Royale still looks and plays as before (its spectator camera now lives in `Ui/FollowCam`).
- [ ] A game with 8 players (or 1 + 7 bots) → frames stay steady (F4), the server's `--serverstats` line shows no spike.

## Adventure together: hands, rope, the shared pot, mentors ([#1274](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1274))

Two players in one party, `--systems ...,adventure`. On a real region for the glacier and the climb lines.

- [ ] Hold E 0.5 s at a party member, the other accepts with F2 → hands are posed to meet at hip height on both screens; walk with no input as the follower and you are led along the leader's trail. Tap E at the same person → still the fist-fight challenge.
- [ ] Pad: hold Y at a party member → the same invite; Y with no target lets go. VR: the same through the pad route (hold Y); gripping a hand and opening the grip are not built. Judge whether the hand pose looks natural.
- [ ] Rope up on a glacier or a snowfield (`/rope <player>`), then fall off a ledge or into the snow → the rope catches you, you hang at the rope's length; the partner holds E 2 s (pad hold Y) → you rise. Judge the swing and the haul speed.
- [ ] Hidden crevasses: see the section "Hidden crevasses" below.
- [ ] A mountain hut, a Beiz or a lit campfire with a fondue pot (E, or use the pot item at the fire) → the panel opens, the party sits down; trace an eight with the mouse (hold LMB) and the right stick (VR: the stick; no real fork yet) → the cheese stays smooth; stop stirring on a high heat → it splits with a hiss. Judge the stirring feel and the panel's size on a pad and in VR.
- [ ] Lose your bread (keep dipping) → the forfeit popup (line, buy a round, yodel) answers with 1-3, D-pad + A and the laser; `--forfeits mild` hides the money one.
- [ ] Two-handle gate at a castle, hut or mine (`RewardPlacer` layouts, real region) → two players hold E at the two wheels within 1.5 s and it opens for 60 s; leg-up: crouch at a high boulder, the partner jumps onto the step → 2.6 m climb-jump without stamina.
- [ ] With a veteran (3 summits) guiding a newcomer to a first summit on a real map → both get their cap (Erstbesteigung, Bergführer); the Journal's Collection > Together page shows the stamps, the week's minutes and the mentor table. Judge the page's layout.
- [ ] `--world fixture` is enough for everything except the glacier, the real huts and the gates; the Crevasse, Caquelon, Rope, Harness and Gate models are in the model viewer (`--models`, category Adventure) → look right in Cartoon, PS1 and Realistic.
## Hidden crevasses (#1372)

A real glacier (Aletsch, Rhône, Morteratsch: `--chunks` at real tiles with glacier cover). `Settings › Gameplay › Crevasses` on (default), or `--crevasses on`.

- [ ] Unroped, walk across a glacier for a few minutes → now and then (4 % of 12 m cells) the snow bridge breaks: you fall 10 m into a blue ice slot, unhurt, and the toast says to climb. Judge how often it happens and whether the fall, the dark slot and the sky above read well in Cartoon, PS1 and Realistic (the terrain is not drawn from underneath: look up and sideways).
- [ ] In the slot, push the stick / W into an ice wall → you grab it and climb out (the stamina ring pays); at the top you stand on solid snow, not falling through. Pad: the left stick into the wall. VR: the same through the pad route, or hand over hand (`XrClimb`). Judge the climb speed and whether the top-out is smooth.
- [ ] Wait a minute in the slot without climbing → you are set on the lip (the rescue). Judge whether a minute is the right time.
- [ ] Roped to a standing friend within the rope's length → the bridge breaks, the rope holds you 3 m under the lip (zip sound), you hang; the friend holds E 2 s (pad: hold Y) → you rise out. Your friend sees you in the slot on their screen. Judge the swing and whether the friend can see what is going on.
- [ ] Settings › Crevasses off, or the server started with `--crevasses off` → nothing breaks.
- [ ] A server run (`StaminaWatch` on): the server log shows `is down a crevasse: not watched` and no `implausible climb` for the climb out.
- [ ] The Crevasse model (`--models`, Adventure) and the Crack and Thud sounds (`--sounds`) look and sound right.

## Festival framework, part 1 of the festivals ([#1295](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1295))

Nothing is player-facing yet but the Journal tab and the poles: the check-only festival stands in for the real ones. Offline: `<godot> --path . -- --festival test --date 2027-03-11 --systems ui,physics,occasions,adventure --world fixture` (add `--chunks D:/UnitSportSwitzerland/terrain_chunks` for the real map, where the test festival is held at the Riddes spawn).

- [ ] Press J → the **Festival** tab (between Collection and Travel) lists "Test festival at the test field", day 2 of 5, the bell open, the gong tomorrow, the closing show, the score bar and the Batzen. Judge the layout at 1080p and on a phone-sized window (`--mobile`): readable, nothing cut off but the scroll.
- [ ] Pad: the tab opens with LB / RB; the stick or D-pad scrolls the page (it has no buttons yet) → it scrolls, focus stays visible.
- [ ] Walk round the spawn → a ring of 16 red Swiss-flag poles stands about 60 m out. Settings › Occasions › the test festival › Off → the poles go, while the Journal's Festival tab and the score stay.
- [ ] Real map, dev region, a dedicated server with the same flags → the log says `[festival] running: test day 2/5 at the test field`; join with a client and open the Journal → the same tab, with the same day.
- [ ] Real map: a real festival site outside the region relocates to the largest town ("held this year in Bulle"): needs a real festival, so this waits for part 3 (Älplerfest); the rule is unit-tested only.

## Alcohol: a real blood alcohol level and two breathalyzers ([#1309](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1309))

Offline is enough for most: `--systems ui,physics,adventure,terrain` on any map; `--alcohol-clock 30` makes the half-hours pass faster, `/alcohol test drink 4 40` logs four beers drunk 40 min ago, `/give` the Breathalyzer and the Breath test (or buy them at a pharmacy).

- [ ] Drink three beers within a few minutes, wait (or `--alcohol-clock 30`) → around half an hour in the view starts to sway a little; at about 0.5 per mille driving a car, the steering answers a beat late. Judge whether the sway is subtle, not nauseating, and whether the lag is fair rather than frustrating.
- [ ] At 0.8 and over (`/alcohol test drink 6 30`) → the screen edges blur, walking drifts slowly to the side, and the view feels drunk. Judge the blur strength in the Cartoon, PS1 and Realistic styles and the drift's size.
- [ ] At 1.5 and over (`/alcohol test drink 10 30`) → you stumble now and then (flat for a second), a climbable wall will not be grabbed, and the toast says "Not in this state". Over 2.5 you pass out for a minute and wake. Judge how often the stumble comes and whether passing out feels fair.
- [ ] Settings > Gameplay > Alcohol: **View effects** off → no sway and no blur, the input lag stays. Mode **Off** → drinks carry nothing; **Mild** → half the effects, nobody passes out.
- [ ] VR: drunk, the head does not sway; a soft vignette comes instead, and the lag is the same. Judge the comfort on a headset.
- [ ] Hold Use with the electronic Breathalyzer in hand → 5 s of rising tone in the view pose at the mouth, two beeps, then its screen low in the view: `0.62 ‰ · 0.31 mg/L` and `> 0.5 ‰: do not drive`. Within 15 min of a drink it says `WAIT 12 min`. Pad: RT; VR: RT (bringing it to the mouth by hand is not built). Judge the screen's size and how long it stays (8 s).
- [ ] With a friend online: hold the device out (E, pad Y, or a VR grip near them) → they get an invite, accept with F2 / the invites panel, and both screens read the same number. A server-run bot accepts at once and reads 0.00.
- [ ] The single-use Breath test: blow 5 s, a tube on screen turns green (under 0.5) or amber, then it is used up. Judge whether the colours read clearly and whether "no number" feels right.
- [ ] The glass icon left of the stamina ring appears above 0.3 per mille and nowhere else shows the level. Judge its place against the Together chip and in VR.
- [ ] Models: the Breathalyzer and the Breath test tubes (clear, green, amber) in the model viewer, category Adventure, and in the hand in first and third person → they look right; the sounds are in the sound player under `AlcoholSounds`.

## Festival fireworks and the closing show ([#1310](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1310))

`--festival test --date 2027-03-14 --time 22 --world fixture --chunks fixture:flat --systems ui,physics,occasions,adventure` (the last day of the check-only festival, 22:00): a show starts about 15 s after load. Online: a server with `--festival test` plus a client, same date.

- [ ] Walk to the field (the mortar rack with its tubes stands at its middle, the flag poles round it) → the first shell climbs with a spark trail, bursts with a flash on the ground, and its bang comes a moment later. Is the delay believable, the bang low and round rather than a click?
- [ ] Watch from 150 m, 1 km and 3 km (walk or `/tp`) → the bursts stay readable sparks at 3 km, the bang is 9 s late there, and the light on the ground and the tent fades with distance.
- [ ] Peony, chrysanthemum, willow, palm, ring, crossette (four small ones a second after) and the Swiss cross (a white cross hanging over a red burst, turned to face you) → each is told apart from the others. Judge the willow's droop and the palm: do they read as such?
- [ ] The finale (the last 20 s of 6-12 minutes; wait, or join late) → forty shells with no stutter. Note the frame time with F3 or `--perf`: the plan's budget is under 0.3 ms.
- [ ] Join a second client halfway through the show → it sees the shells from where the show is, not a pile of old ones, and the same shell at the same moment as the first client.
- [ ] Cartoon, PS1 and Realistic (Settings › Style) → the sparks, flashes and sky look right in each.
- [ ] Settings › Occasions: set the test festival to Off → no shells and no bangs, and the Journal's Festival tab still shows the score.
- [ ] VR headset: stand at the field, look up → depth reads right; no particle sheet or flash light clips close to the eyes.
- [ ] The player at the site for 20 s of the show → the server log says `watched the closing show of test` once.
- [ ] Real map: a real festival site is not part of this PR (the Älplerfest comes with its games); the real launch line (a lake's shore) is not built.

## Steinstossen, the Älplerfest's stone put (part 3 of [#1269](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1269), [PR #1318](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1318))

Offline on the check-only festival: `<godot> --path . -- --festival test --date 2027-03-14 --systems ui,physics,occasions,adventure --world fixture --chunks fixture:flat` (its stone opens on day 5). The real Älplerfest runs 14-24 August at Interlaken, Schwägalp or Schwarzsee, or in the region's largest town: `--date 2027-08-16` with the real map.

- [ ] Find the grey stone on the sawdust lane (12 m south of the site's middle, clear of the flags, the horns and the wrestling ring) → a prompt "Put the stone (3 of 3 today)" and a box round the stone; E (keyboard) / Y (pad) takes it. Does the stone read as a stone, the lane as a lane, in Cartoon, PS1 and Realistic?
- [ ] Hold LMB / RB, watch the meter rise and fall, let go on the peak → the effort sound; is the meter easy to read, the peak band clear, a heavier stone slower? Then press LMB / RB on each of the four drum beats → PERFECT / GOOD / MISS flashes, a drum you can follow. Does it feel fair at 90 BPM with a pad and with the mouse?
- [ ] Look up to about 40 degrees at the fourth beat (the push) → the stone flies its arc and lands; the distance, Batzen and points show beside the body, a stake with your name and the distance stands 90 s. Does a perfect put near 4 m feel right for the real Unspunnen stone, and how much further does the 40 kg and the 18 kg one go (Space while lifting changes the stone)?
- [ ] Let go of the lift at the bottom of the meter → "The stone slipped from your hands", nothing paid, it still counts as a put. Walk, jump, a held weapon and the hotbar do nothing during an attempt; E again puts the stone down and gives them back.
- [ ] Three puts, then the prompt says the stone rests until tomorrow; the Journal's Festival tab shows the Batzen and the best score.
- [ ] Two players (or a second client) near the stone → the other sees your stone fly and the stake with your name; pay and score are yours alone, and the party board gains your points.
- [ ] Walking away from the stone mid-attempt (it is locked: try the game menu or Esc) → nothing breaks; after 90 s without a lift the attempt expires.
- [ ] VR headset (pad route): E at the stone is the grip / Y, the trigger is `use_item`; judge whether the meter and the lamps are readable in the headset (they sit beside the body). The real two-handed lift and push by hand speed is not built.
- [ ] Real map, dev region, `--date 2027-08-16`: the Älplerfest relocates to the region's largest town ("held this year in ..."), with the poles, the stone and the lane at its middle.
## Älplerfest flag swinging, part 5 of the festivals ([#1316](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1316))

The checks drive the stick and the use key from a script; what only a person can judge is the feel of the figures and the screen. Run with the Älplerfest on (a real date 17-24 August, or the operator's `occasions.json`, or `--festival test --date 2027-08-16`).
- [ ] Mouse: at the flag stage press the interact key → "Getting in line", a drum, the ring closes on each beat; draw the figure with the mouse (up, a circle, an eight, a sideways sweep, down) → it is recognised without big sweeps, the camera does not turn, the flag in your hand follows the figure.
- [ ] Pad: the same with the right stick (the stick's feel at 30 Hz sampling, the dead zone) and the use button for the throw.
- [ ] VR headset (pad route): Y at the stage, the right stick draws the figures, the trigger throws; the HUD is readable at the bottom of the view, not in the way. Swinging the flag by hand is not built.
- [ ] The high throw: hold, let go on the 1st, 2nd or 3rd beat → the flag flies as many beats as it was held plus one; catching on the beat it lands is fair at 96 BPM; a dropped flag ends the routine and the score.
- [ ] Two people ask within a few seconds of each other → the same routine, "in step x1.3" when both land most figures; one alone gets no bonus.
- [ ] Cartoon, PS1 and Realistic: the flag's cloth and the stage look right in each (the cloth is its own shader, it ignores the style).
- [ ] The result panel and the Journal's Festival tab agree on the points and the Batzen; the daily cap of 100 Batzen stops the Batzen but not the points.
- [ ] Real map: the Älplerfest at Interlaken's Höhematte (a western-region run moves it to the largest town); the stage stands on level ground there.

## Désalpe, the cow drive, part 7 of the festivals ([#1341](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1341))

The checks script the keys and the walk behind the herd; what only a person can judge is how it looks and feels. `--festival test --date 2027-09-24 --world fixture --chunks fixture:flat` puts the Désalpe at the fixture start (a 45 m route); on a real date (20 September to 5 October) at Charmey (a western-region run moves it to the largest town) the route is 700 m.

- [ ] On the alp, walk up to a cow: the prompt says "Dress the cow: wreath" with the outline round it; E (pad Y) turns the shape (wreath, straw hat, fan crown, bare), LMB (pad X) turns the colour. Do the three headdresses read from 5 m in Cartoon, PS1 and Realistic, and do the six colours differ? Does the Leitkuh's big Treichel look right on every cow's neck (dressed and bare)?
- [ ] Look at the dressed herd from the side, front and a distance of 60 m: headdress on the head when the head is down grazing and up walking; the Treichel swings with the stride. Any flicker (z-fight) on the headdresses or the collar?
- [ ] At the alp sign: E (pad Y) starts the Alpabzug, the herder's call plays. Walk behind the herd: do the cows stay together, go on when you are behind them and back off when you come at them from the front? Is the 5 m flight zone right on foot and the 9 m mounted (bike, quad, tractor)? Do the cows stop when you leave them?
- [ ] At a junction a cow or two wander into the field: does the panel say so ("wandered off: go round them from the field side"), and does it take the right feel to bring them back? Are they lost (150 m) too easily?
- [ ] Alone, farmhands make up the flanks: do they read as help (not as cheating) and is the herd still lost cows to a careless player? With a bot beside you?
- [ ] Sounds (sound player: Treichel big / middle / small, herder call): the bells ring from the walking cows near you, deeper on the Leitkuh, the call at the start. Level against the field herds' moos and the alp ambience.
- [ ] At the fair the herd stands in the ring (the round fence, the board of rosettes). On day 4 (`--date 2027-09-24`) walk into the ring: E (pad Y) gives the vote to the herd shown, LMB (pad X) picks the next one; your own herd is refused. Online with a friend: they vote for yours, you see the count.
- [ ] The result panel, the chat line and the Journal's Festival tab agree on the points and the Batzen; the daily cap of 120 stops the Batzen but not the points.
- [ ] VR (pad route): Y at a cow, the sign and the ring, the trigger for the colour and the pick; the panel readable at the bottom of the view. Dressing by holding a headdress to the cow's head is not built.
- [ ] Real map: the Désalpe at Charmey's fair: the alp (700 m up the valley, in the seeded direction) and the fair's ring stand on level ground and the herd does not walk through houses or off a cliff (the route is not the real road yet).

## Adventure errands: givers, dialogue, daily Postkarten, canton reputation ([#1311](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1311))

On the fixture (`--world fixture --pois fixture --givers fixture --systems ui,terrain,physics,adventure`) the eight givers stand within 350 m of the start; on a real map there are wardens at the huts, masters at the stations and the landings only (the OSM stage for post offices, farms and dairies is not built).

- [ ] Walk up to a giver → a figure stands at its place with an amber card glyph over its head; within 3 m the prompt says "Talk to ..." and its outline shows. Judge the figure's height, the glyph's size and whether it reads from 20 m.
- [ ] E (pad Y, VR: reach out and grip toward the giver) → the dialogue opens bottom centre with three choices. Pad: D-pad + A pick, B leaves, LB / RB switch cards. VR: laser + trigger on the panel. Judge the panel's size and distance in VR.
- [ ] Take the mail run → three sacks in the pack, the card in the Journal's Quests tab and the tracker, a stamp toast and sound. Hand a sack over at each stop (Journal › Hand over) → CHF in the account, +3 reputation in the canton.
- [ ] Take three cards, then ask a fourth → "Three cards a day". Wait for midnight in Switzerland (or `--errand-day-offset 2`) → the running cards expire, their cargo goes back, three new cards.
- [ ] With a friend in a party: both take the same card (or Share with party in the Errands tab, the friend Joins) and finish it → both get "Together with ...: +CHF" and +1 reputation. Judge whether +50 % is felt.
- [ ] Journal › Errands tab on a pad (LB / RB to it): cards, Track, Share, reputation. Judge the layout at 1080p and with `--mobile`.
- [ ] Reputation 10 / 30 / 60 / 100 points in one canton (many cards) → level-up toasts, the title "Ehrenbürger von ..." at the top. Judge the pace.
- [ ] Giver models in the model viewer (`--models`, People › Errand givers) → eight figures with the Sennenkäppi, guide hat and vest; look right in Cartoon, PS1 and Realistic.

## Pinball ([#1333](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1333))

`--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2510425,1140985` (BowlinGland, Gland: its main door reads as locked, go in by the side door; two pinballs by the arcade corner). Any arcade or bar with pinballs works.

- [ ] E at a machine's front → the eye view over the lockdown bar, the backbox's display at the top; a game starts (the ball on the plunger). V → straight down; V → back.
- [ ] Hold Space and let go → the ball goes up the shooter lane; soft → into the top lanes (the lit one: "SKILL SHOT"); hard → round the arch.
- [ ] Left Shift flips only the left flipper, Right Shift only the right; Enter pulls the plunger and does not open the chat (Enter away from a machine still does).
- [ ] Finish a game with a good score → "New high score: #n!", then in attract the backbox shows the high scores with your name, in the table's style (reels, segments, dots, LCD). (A server restart keeping them is in `tools/pinballnetcheck.sh`.)
- [ ] A / D (and the arrows) flip; a ball rolling down an inlane can be cradled and aimed. Do the flippers feel strong enough, too strong? Can you make each ramp and orbit on purpose?
- [ ] W nudges (Q / R to the sides): a few hard nudges → "DANGER", then TILT (flippers dead, the ball drains, no bonus).
- [ ] Play a whole game on each of the four tables (Clockwork, Space Mission, Haunted Castle, Alpine Ski Race): the lit scoop starts a mission, its shots blink, the timer runs; lock lights, two locks → multiball; ball save; the bonus at the drain; GAME OVER and MATCH. Is it fun? Is any shot impossible or too easy?
- [ ] The backbox per era readable from the player's eye and from 3 m away: reels (Clockwork), segments (Space), orange dots (Castle), LCD (Alpine).
- [ ] Sounds: flippers, bumpers, slings, drops, spinner, plunger, drain, knocker; Clockwork's chimes; the jingles on the others; the ball's roll and the wire forms.
- [ ] Pad: LB / RB and LT / RT flip, A holds the plunger (and the right stick pulled back), X nudges (left stick for the side), R3 the top view, Y Start, B steps back.
- [ ] VR: reach out and grip at the machine; the head stays the view; the grips and triggers flip, A plunges, X nudges with a buzz.
- [ ] Two players online in the same venue: one plays, the other watches the balls, flippers, lamps and backbox move a little behind; the watcher presses E at the machine during ball 1 → joins as player 2; at the drain the table passes to them (their client runs it), scores on the backbox for both.
- [ ] The player up walks out of the venue mid-ball → their ball is skipped, the next player is up (or GAME OVER alone).
## Venue patrons and ambience ([#1331](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1331))

`--enter bowlingland --time 20` (BowlinGland, Gland), then `/enter "pathé galeries"`, `/enter "brasserie de montelly"`, `/enter hype club` (add `--patronhour 1` for the club, `12.5` for lunch). Walk about in each.

- [ ] Look away from a full table and back, many times over a few minutes → guests change only while you were not looking; nobody pops in or out on screen.
- [ ] Sit in a cinema seat a patron is in → the patron is gone as you sit; stand up and leave the hall, wait 15 minutes of play, come back → the audience may have changed, never while you were in it.
- [ ] A queue at the kebab or the box office → it steps forward now and then, the served customer steps aside; nobody joins the back while you watch it.
- [ ] The loops look right at a glance: eating, sipping, talking, the pool shot, darts, table football, the arcade sticks, the dancers, the cheers on the settees (no arm through a table or a head).
- [ ] Sound: the murmur and the cutlery sit right under the venue's music, louder in a full room, gone in an empty one; the grinder, the tap, the jingles, the coin, the pool click, the dart and the cheer are not too loud or too often.
- [ ] A terrace at lunch on a warm day (`/weather temp 20`) → most tables taken; at 23:00 or in snow → empty.
- [ ] Perf on the Quest: a full multiplex hall and a full restaurant → note the frame time.

## Bowling ([#1328](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1328))

`--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2510425,1140985 --time 22` (BowlinGland, Gland; its main door reads as locked, go in by the side door on the same wall, 34 m along).

- [ ] E at the shoe counter → signed in, the hire shoes on your feet (red and cream, blue heel); E again → shoes back.
- [ ] E at a ball rack → the ball you face is in your hand (the lower row when looking down), its weight in the prompt.
- [ ] E on your lane's approach → the bowling camera: A/D moves your spot, Space sets it, A/D turns the line, Space, hold Space and move the mouse sideways → the curve bends; let go → the ball rolls at once, the pins fall, the slow-motion replay plays on the screen, then the score. Does the hook feel right (too much, too little)? Does the swing's power feel controllable?
- [ ] Shift in the bowling camera → the view down at the pins.
- [ ] The ball comes back to the hood with a thunk after a few seconds; E at the hood → it is in your hand again.
- [ ] Sound: the ball's rumble rising with speed, the crash, the machine, the gutter's rattle.
- [ ] Pad: Y at the counter, rack, hood and approach; left stick and A for the steps, L3 to look at the pins, B steps back.
- [ ] VR: grip at the counter and the rack; on the approach grip your ball, swing and let go → it rolls with your line and speed; twisting the wrist at the release hooks it.
- [ ] Two players online on one lane → turns alternate; the other sees your ball roll and the same pins fall; a third who walks in later sees the score and the standing pins.
## Älplerfest alphorn and yodel ([#1317](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1317))

The Älplerfest runs 14-24 August (Interlaken; a region without it moves it to its largest town). Try it any day with the check-only festival: `<godot> --path . -- --festival test --date 2027-03-11 --world fixture --chunks fixture:flat --systems ui,physics,occasions,adventure`, or with the real map and `--date 2027-08-18` near Interlaken or the relocated town.

- [ ] Walk to the three horns on trestles, 16 m east and 7 m north of the festival's middle → the prompt "Play the alphorn and yodel" appears; E starts a four-beat count-in. Judge the look of the horns (Cartoon, PS1, Realistic) and whether the row is easy to find.
- [ ] Play the melody with the mouse (wheel to pick the note, hold left button from a note's start to its end) → the word PERFECT / GOOD / MISS shows on each press, the breath bar drains while blowing and refills in rests, the note sounds like an alphorn. Is the bottom panel readable at 1080p and with `--mobile`, and does it stay clear of the hotbar?
- [ ] Same on a pad (R stick up / down to pick, RT or RB to blow, A for the yodel) and in a headset (right stick, trigger, A through the pad route) → the same song plays; the prompts name the right buttons. VR gap: raising a horn to the mouth is not built.
- [ ] With the real map in a wide valley (Interlaken), blow facing a mountain face → the note comes back a few seconds later from the wall, duller and quieter; facing the open lake or a flat plain → no echo. Does the delay feel like the distance?
- [ ] Two or three players sit down within 45 s of each other (the first opens the song, the others join it) → they get melody, second voice and drone, play the same song, and each is told the harmony multiplier (up to x1.6) and the Batzen; the Journal's Festival tab and the party board show the points. Does the harmony reward feel fair? Does a late joiner understand they play the same chart?
- [ ] Press Esc or walk away mid-song → the song ends with nothing paid and a message; a fifth player is told the row is full.
- [ ] Others near the row do not hear the blower (a known gap): is that too strange for a festival? A bot taking a seat is a server-side call; there is no bot spawner for it in the game yet.

## Errands part 2: world events, the hiker and postcard cards ([#1340](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1340))

A windowed offline game on real terrain with the adventure on. `--worldevent cow,hiker,avalanche,fire` plans one of each in turn near you (season and chance aside); `--world-events rare|off` changes how often they come on their own. A fire needs forest cover under you, an avalanche steep ground (the forced ones relax the height and the slope).

- [ ] The cow: a Simmental cow stands 45 m off and walks away from its pasture; stand on its far side within 7 m and it turns home at a walking pace. Does it read as a stray cow, and does the bell clank carry?
- [ ] The lost hiker: a compass diamond ("Last seen near ...") and a map letter H; find them (a figure standing by a peak or pass), E / Y talks, they follow you to the hut or stop. Does the walking figure look right behind you, and the call carry?
- [ ] The avalanche: a heap of snow blocks on a slope; within 60 m a beep quickens as you near ("Signal 25 m"), hold G (pad X) at the spot: the bar fills in about eight seconds, a probe pole marks the place. Is the cone well set into the slope (no floating or buried rim)?
- [ ] The fire: flames and rising smoke at a forest edge; beat a cell out by holding G (pad X) next to it for two seconds; the smoke dims the view up close but never hurts. Do the flames flicker well, is the smoke too heavy or too light, does it spread too fast (one cell in 15 s)?
- [ ] Two players: both see the same event, dig it out in half the time, and both are paid (a toast "CHF 60, +5 VS"); five of one kind give a title in the Journal.
- [ ] Walk into a Versteckis game or a Battle Royale round near an event: no toast, no pay, nothing drawn from it.
- [ ] VR: the dig and the beating on the gather hold (X); grip-and-pull is not built, so the hold stays on the button.
- [ ] The lost hiker's Postkarte at a hut warden ("A hiker is lost near ..."): the hiker sits where the card says, talking is step 1, the walk to the hut step 2, the card pays; the postcard home ("A postcard of ...", take the photo of the famous view then post the card at a post office; a view already in the album still counts).
- [ ] The Errands tab lists the cards near each party member; the Atlas shows "Errands: Bekannt (12 points)" under a canton heading.

## Teleport on foot lands outside buildings ([#1342](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1342))

- [ ] On foot, click a house in a dense town on the adventure map (and the phone's hologram, `/goto` onto a footprint) → you land on the nearest open ground beside it, never inside; the travel curtain lifts only once you stand there.
- [ ] Teleport into a forest → you end up in the nearest clearing (up to 150 m); is that acceptable?

## City main-thread hot spots ([#1345](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1345))

- [ ] Walk up to a stadium during a show (`--concert 1`, or a venue with an event today): the rig, the LED wall and the crowd are lit and moving as you cross 900 m, with no frozen beams or black screens on the first frames, and the beams swing in from their DMX position rather than from a stale one.
- [ ] Walk out beyond 900 m and back, once while the show is on and once after it has ended: the crowd is gone when the show is off, and the rig comes back lit.
- [ ] Stand beside a building-site crane (a tower crane at rest, then one worked from its remote): the jib, trolley, hook and rope still move, and a crane at rest stands still with its hook where it was.
- [ ] Walk along a street with doors: the "Open the door" prompt appears at the right doors, facing one door over a nearer one at your back, and in the lower right the key hints (E, R, F1) still change when you step to a door, mount a vehicle or touch a pad.

## Playtest panel confirmations ([#1388](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1388))

`tools/playtest.sh batch` (or `--playtest --playtest-batch --playtest-record`).

- [ ] Pad: L3+R3 opens the panel, Note → "✔ Note N saved" beside "Recording · N notes" for 4 s, and on the card once the panel is closed. End session → "Saving the session…", then "Not recording: session ended", the report's path and "Claude reads it next"; Note and End session go grey and the focus lands on Top view, not nowhere.
- [ ] VR: the same Note and End session on the XrUi panel through XrPad: the confirmations are readable at the panel's distance.
- [ ] With the movie on (no `--playtest-nomovie`): End session waits on "Saving…" while the replay is saved, then the "Saved" line names the 3D replay.

## Montreux Jazz Festival (PR for [#1394](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1394))

- [ ] With the real map at Montreux (the full region needed; `--date 2027-07-11 --time 21` shows the stage today, or in the real 3-18 July window): the small stage stands on the Place du Marché by the quay, facing east with the lake behind the band, the crowd seated on the sand, the promenade along the water free to walk, the fence open on the lake side, nothing inside the stage. Does it look like Montreux? Outside the festival's dates the square is the square (no stage, no crowd, no fence).
- [ ] The quartet (an upright bass, a sax, a piano with its stool, a drum kit): do the four instruments look right in Cartoon, PS1 and Realistic? Does the sway read as jazz, and do the warm washes feel calm (never a strobe or a flash)?
- [ ] Listening: E at the stage-front rail (pad Y, VR grip or the pad's Y) marks you; a toast top right for each song heard to its end. Does the toast stay clear of the stage and fade in about 3 s? Is a song's 6 Batzen (about CHF 2 a minute at the festival's real pace) a fair pay?
- [ ] The encore, alone and with a friend on a second machine: the ring closes at the bottom centre on every beat, the meter's text ("7 of 12") is readable, jump / the pad's A / the VR pad's A claps. Does the ring feel fair with a pad and in a headset? Two friends with 6 claps each fill the meter; does it feel good that strangers' claps count?
- [ ] The Jazz Night (day 8) and the closing night (day 16, `--festival test` is not needed: set the date `--date 2027-07-17` at the real map): the set is longer, the last song of the closing night pays the 20 Batzen finale and the two confetti cannons fire on each song's last chorus.
- [ ] A real 3-18 July run: the festival is on, the Journal's Festival tab shows the days, the Jazz pass (item 511) is in the pack after the first song, the Batzen convert after the last day.
- [ ] No audio plays at the stage yet (lights only, the made-up songs): once the owner picks copyright-free jazz tracks (`CdLibrary.JazzUrls`), does the set follow the CD, and does the 80 % rule need `ConcertMusic.At` as the games' clock (a follow-up noted in `occasions/festival-montreuxjazz`)?

## What's new (PR for [#1413](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1413))

- [ ] In a real exported build, update from an older release (delta patch, then again by unpacking the archive by hand) and reach the title: the "What's new" popup lists every release since, newest first, once; the next launch shows none. Offline at the first launch after an update: no popup, it comes at the next online launch.
- [ ] Pad and VR: the "What's new" title entry opens the notes; the stick scrolls them, B closes (VR: pointer on Close). Is the text readable at the panel's distance?

## The real sun and moon (PR [#1436](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1436), [#1430](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1430) H6)

Normal play (no check flags), any region; `--date` pins the day.

- [ ] Play an evening today: the sun sets around the time a weather app gives for your town, in the south-west in winter, the north-west in summer; `/time set sunset` goes there.
- [ ] Night with the moon up: hills keep a lit side facing the moon, its glow sits where the real moon is; a night with no moon (around a new moon) still reads, not flat.
- [ ] `--date 2026-12-24`: Christmas snow under a short day, dusk before 17:00; a paraglider finds weaker thermals than in June.
- [ ] Online, a client joining a server: both see the same sun.

## Earth curvature drawn round the camera (PR for [#187](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/187))

Launch: `--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2548600,1148500` (Lavaux, the Alps across the lake).

- [ ] PC VR (Quest via Link): look at the far side of the lake and the Alps → both eyes agree, nothing swims or doubles at the horizon as you turn your head.
- [ ] Standalone Quest: the same view → the horizon and the far peaks sit where they do on PC, no seam or gap under the far ridges.
- [ ] Compare a known panorama with a photo (Lavaux → Dents du Midi, or La Dôle → the Alps) → the far peaks stand as high above the lake as in the photo, no longer ~170 m too tall at 50 km.
- [ ] Debug menu → Terrain → "Earth curvature" off and on while looking at the far horizon → the far ground drops and rises; nearby nothing moves.
- [ ] Fly the Cessna across several km (origin shifts) looking at the horizon → no jump in the horizon at a shift.
- [ ] Navigate to a place 20-30 km away (adventure map) → the diamond sits on the place, not tens of metres above it.

## Telescope and the moon in the sky (PR [#1441](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1441), [#1440](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1440))

`/spawn telescope`, any region, a night with the moon up (`--date 2026-12-23 --time 23` for a full moon).

- [ ] The moon in the night sky with the naked eye: a small bright disc where the moon really is (a sky app), the right phase; by day a pale disc, its dark side the sky's blue.
- [ ] Set the telescope up (Use), E at it: the view opens, the wheel zooms, the mouse turns it slowly; LMB locks on the moon and holds it while the hours pass; E steps back.
- [ ] Pad: D-pad ↑ ↓ zoom, right stick turns, RT locks, B steps back.
- [ ] VR: Y or grip at the tripod; the eyepiece's picture floats before the eyes and follows the head; the right stick zooms, the trigger locks.
- [ ] Pointed at far mountains at 8,000 mm: the frame rate holds (the zoom-aware detail has no cap yet).
- [ ] Online: a second player at the tripod reads "Someone is looking through the telescope" and gets in once you step back.

## The night sky: stars, planets, satellites (PR [#1445](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1445), [#1444](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1444))

Normal play, a clear night (`--occasion none` in December: the snowfall hides the sky).

- [ ] The stars against a sky app tonight: Orion, the Plough, Cassiopeia where they are; they come out at dusk and sink into the haze at the horizon.
- [ ] Venus, Jupiter, Saturn, Mars as bright points where a sky app has them; Venus also by day.
- [ ] The telescope on Jupiter (lock with LMB) at 20,000 mm: its belts, its four moons beside it; Saturn's rings and Titan.
- [ ] After dusk or before dawn, satellites drift across as points; the ISS on a pass (Heavens-Above times for your town) where and when it should be. Online first: the game fetches fresh elements once a day (`[satellites] fetched` in the log).
- [ ] The frame rate with the night sky up, and with Starlink's ten thousand after the first fetch.

## The curvature at altitude (PR [#1458](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1458), [#1430](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1430) H1)

`--chunks D:/UnitSportSwitzerland/terrain_chunks --at 2538300,1151200 --occasion none`, the spectator (T), boost up.

- [ ] Climb steadily from the street to 50 km: the ground falls away smoothly, no jump or shimmer at 5, 20 or 50 km; it stops at 50 km.
- [ ] The UFO the same way: it stops climbing at 50 km.
- [ ] VR: the same climb, both eyes agree on the horizon all the way.
- [ ] From 20-50 km: no z-fighting on the ground (the far plane grows to ~1,000 km), frame rate as on the ground.

## The sky's depth floor and the shuttle film (PR [#1519](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1519), [#1518](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1518))

- [ ] In space (`/orbit 100`, or the shuttle's drive at 60-130 km), look straight at a planet, the moon and the shuttle: no disc of missing stars round what you look at.
- [ ] On the ground at night (`--sun real`, a clear night), stars over a mountain range 50-70 km away: they still stop at the ridge line (stars now win against ridges within ~2 depth steps of the far plane, past ~62 km of a 70 km view).
- [ ] At noon only Venus shows by day; Jupiter and Mercury come out with the stars at dusk.
- [ ] `tools/shuttlefilm.sh` on another machine: the film has the game's sound in step (the take-off's roar with the take-off).

## From space to the ground (PR [#1529](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1529), [#1528](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1528))

- [ ] Climb (or come down from `/orbit 100`) over Switzerland between 5 and 80 km: no patch of tiles with a hard edge against the globe; the flat world's edge dissolves into it.
- [ ] Land from space at Geneva or Zurich: from 15 km down the ground and the Alps show out to the horizon, no haze-coloured plane with lakes on it.
- [ ] The same in VR (a standalone headset sinks the faded edge instead of discarding it).
- [ ] From orbit and on the way down, the atmosphere's haze and limb glow cover the whole view (no clear disc round where you look).

## No snow above the clouds (PR [#1641](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1641), [#1637](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1637))

- [ ] `--occasion christmas`, take off in a plane and climb: the snow thins out about 2 km over the valley floor and is gone above it, no pop; coming back down, it returns.
- [ ] Inside a house with a door open: the street's snow still shows through the doorway.

## Space under `--frame earth` (PR [#1638](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1638), [#1630](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1630), [#1631](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1631))

`--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks --at 2500956,1117569 --date 2026-06-21 --time 11`, in a window; beside it the same without `--frame`/`--leaves`.

- [ ] Fly the spectator straight up to 400 km and back down, by keyboard, then by pad → the sky goes black past ~60 km (`[origin] the earth frame re-anchors every 20 km from 60.x km`), the limb, the Alps and the Mediterranean as in the flat run; back below 50 km the 3 km re-anchors resume, and on the ground the town is there at once.
- [ ] The UFO, `/orbit 400`, a few minutes, then thrust down and land → the orbit looks as on flat, the ground loads under the landing.
- [ ] The shuttle: the `--shuttlefilm` command line of `tools/shuttlefilm.sh` plus `--frame earth --leaves ...` → the climb to black and the landing on 22 look as the flat film's.

## The cloud deck while it snows (PR [#1644](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1644), [#1643](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1643))

- [ ] `--occasion christmas`, fly a plane up through the deck: grey overcast under it, a white-out inside, a sea of cloud under you above it; frame rate unchanged.
- [ ] Over a lake from above the deck, and under it: no water surface drawn over the cloud or through it.
- [ ] In VR: the deck is the same in both eyes.

## Traffic on leaves under `--frame earth` (PR [#1645](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1645), [#1636](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1636))

`--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks --at 2500956,1117569 --walkers 80 --bikes 40 --trams 6`, in a window, against the same without `--frame`/`--leaves`. The graphs take ~40 s to build at first (`[traffic] built around`).

- [ ] Drive a car through Geneva's centre for 5 km, across two re-anchors and several graph rebuilds (every 800 m) → cars, trams, walkers and riders much as dense as in flat; cars stop at red and go on green; no car, tram or walker jumps, turns round on the spot or vanishes at a rebuild or a re-anchor.
- [ ] Stand at the Pont du Mont-Blanc lights for two cycles → walkers cross on green only, riders wait at their line, trams run their lines over the bridge.

## The traffic-lights region under `--frame earth` (PR [#1651](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1651), [#1647](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1647))

With "World frame" set to earth (or `--frame earth`): Play solo, World: Traffic lights region.

- [ ] Start it the first time → the loading screen says the region and its leaves are being built (up to two minutes), then you stand at J1's south-west corner on flat grass.
- [ ] Tab to J2, J12-GE and J14 and watch a cycle at each → lights, poles, paint and traffic as on flat. Where a leaf edge crosses an arm, a pocket or a bike lane may be missing ([#1660](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1660)).
- [ ] Host a game in that world and join from a second copy → the host builds the leaves before the server starts, and both stand on the same junctions.

## Leaves streamed from the server under `--frame earth` (PR [#1662](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1662), [#1655](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1655))

A server `--server --frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube`; a client in a window `--connect <host> --frame earth --leaves <an empty folder> --cache <an empty folder> --at 2500956,1117569` (Geneva).

- [ ] Join and look round while the ground arrives → the fill (if on) gives way to the real ground in place, no hole, no fall; roads, buildings and the lake come with it.
- [ ] Drive 5 km out of town at speed → the ground keeps up (a few seconds' wait at most at the 3 MB/s cap), the far view under the globe fills in.
- [ ] Settings → Data: the cache grows, Clear empties it, the session's MB count rises; Low data on → near ground still comes, the far view past it stays coarser.
- [ ] On the phone over mobile data, the metered warning, then the same join → ground arrives; note the MB on arrival.

## The earth fill on the globe's pyramid (PR [#1688](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1688), [#1678](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1678))

`--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks --at 2546600,1148700` (Lavaux, by B4's staircase at E ≈ 2547), in a window, against the same without `--frame`/`--leaves`.

- [ ] Walk, then drive east along the shore road from the real leaves into the fill → no hole, step or trench where the real ground ends; the lake runs on as one water, never a grey band or green land on it.
- [ ] Fly at 300 m along the shore from Cully to Vevey, then from 12 km up over the staircase → one shoreline, no squares, seams or pale lines on the water.
- [ ] The same in PS1 and Realistic (`/style`) → as in Cartoon (only Cartoon was shot).
- [ ] Look for the fill's generated roads near the shore → none runs under the lake's water.

## Group rides on the home trainer, and the trainer itself ([#1467](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1467))

Two PCs (or two windows) on one server, Cartoon, `--date 2027-07-15 --time 12`; the owner's smart trainer on one of them.

- [ ] Pair the real trainer (Training app → Search, then the trainer), load a GPX, ride 2 km → watts and cadence in the HUD, the resistance felt changing on a climb (SIM), ERG holding its target: the first run of RideLink's WinRT path on real FTMS hardware.
- [ ] On the trainer's PC: Training app → Host a group ride; on the other: Training app → Join → both on the same course, each sees the other's bike on the road and "Group:" in the HUD with both names and the gap in metres.
- [ ] Ride close behind the other rider on a flat → the speed rises a little at the same watts (the draft).
- [ ] Join from a pad and in VR (the app's buttons by stick and by poke) → the same as with the mouse.
- [ ] One rider stops the training → it leaves the group; the other's HUD shows only itself; when it stops too, the group is gone from the list.

 ([#1467](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1467))

In a window, Cartoon, `--date 2027-07-15 --time 12`, the phone's Training app, a GPX through a town (or `--trainingcheck traffic --trainer-sim --world fixture --chunks fixture:junction --traffic 60` windowed).

- [ ] Ride into a queue at a junction or a red light → the bike rides on through the queued cars at its own speed, no jolt, no stop; judge whether passing through a car looks acceptable from the chase camera and in first person.
- [ ] A car stopped at the road's edge on a wide road → the bike steps round it rather than through it.
- [ ] After the finish, ride the bike yourself into a parked traffic car → it is solid again.

## Farm fields, Christmas gifts and the trainer under `--frame earth` (PR [#1730](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1730), [#1729](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1729))

Offline, in a window, each against the same without `--frame earth`.

- [ ] `--frame earth --farmmonth 7` on the default fixture course, walk to the wheat field and round it → the crops lie on the ground (never floating or sunk), their edges follow the field, as on the flat world.
- [ ] `--frame earth --date 2026-12-15` on the generated world, walk to a village's square → the Christmas tree with five gifts under it stands on the ground in the open; gather (G) a gift → it goes.
- [ ] `--frame earth --trainingcheck --trainer-sim --world fixture --chunks fixture:hairpin` → the rider rides round a car stopped at the edge where the road has room, and through the traffic otherwise (#1467): it never queues behind a car.

## No camera jump at the earth re-anchor (PR [#1780](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1780), [#1763](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1763))

Offline, in a window, `--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks` (Cartoon), the playtest's `earth-3-reanchor-drive`.

- [ ] Walk (third person) across a re-anchor (the `[origin] shift` line, every 3 km) → the camera holds its place over the shoulder: no jump up, no ease back down.
- [ ] Drive a car across one in chase view, then in cockpit view → no jump. The headless check measured 0.0 cm in the car before the fix too: if a jump remains while driving, note what was driven and from which view.

## The earth re-anchor's stall (PR [#1784](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1784), [#1764](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1764))

Offline, in a window, `--frame earth --leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube --chunks D:/UnitSportSwitzerland/terrain_chunks` (Cartoon), the playtest's `earth-4-reanchor-flight`, traffic on.

- [ ] Fly and drive across Geneva's re-anchors (every 3 km, the `[origin] shift` line) → no lag spike you notice; the line reads well under the 117-203 ms of Nov 12 (headless on a loaded machine: 23-48 ms), traffic keeps driving on its roads after each.

## A view opened by E keeps the press (PR [#1815](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1815), [#1813](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1813))

Offline, in a window (any frame).

- [ ] Set a telescope up, walk to it, press E (keyboard), then pad Y, then VR grip → the view through it opens and stays; E again steps back.
- [ ] E at a pinball machine → you step up, no game starts (and no coin goes) until you press E again.
- [ ] E at a pool table or dartboard → you step up without sitting down; E again sits.
- [ ] Empty hand, point at a set-up telescope (Geneva, `--frame earth`), after looking through it with the tube tilted → the yellow "pack it up" halo sits on the tube and the legs as drawn, tilted with the tube; same on a flag, a campfire and a workbench.

## The sky from space (PR [#1855](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1855), [#1845](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1845))

In a window, `--frame earth --sun real --date 2027-12-22`, Cartoon, the spectator, `/orbit 400` or the speed up to 20,000 km.

- [ ] Over the night side at `--time 5`, look at the moon (a waning crescent) → a glow with its lit side bright, never a black disc in a ring; the same from the ground at night.
- [ ] From 20,000 km with dawn or dusk under the camera → the Earth's day side as bright as with noon under it; the twilight band where the sun sets, about as wide on both sides of the line.
- [ ] From 400 km over the night side before dawn → satellites as moving points above and below the horizontal, gone behind the Earth's limb.

## The globe's terminator and the spectator speed readout (PR [#1806](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1806), [#1798](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1798))

In a window, `--frame earth --chunks D:/UnitSportSwitzerland/terrain_chunks`, spectator camera (Shift+T).

- [ ] Climb above 500 km and fly at 100 km/s, then with boost, along the day/night line → the lit half stays put on the ground: no drift with the camera, no snap twice a second.
- [ ] Change the speed (wheel, `^` / `'` on a Swiss keyboard, RB / LB) → the speed shows bottom right under the key hints, clear of the F3 overlay at top right, and fades 1.5 s later.
- [ ] On a Swiss keyboard the hints read "Wheel ↑ / ^" and "Wheel ↓ / '"; on a US keyboard "=" and "-".
- [ ] On a phone (`--mobile`) the speed shows at top centre, not under the pedals.
- [ ] At night in Geneva (`--date 2026-11-13`, after sunset) → no dim blue blob in the sky; the crescent moon low in the south-west, its dark part faintly lit, no star through it.
- [ ] Fly up over the night side as the sun sets below (1,000 km) → the sun shines above the Earth's limb; turn so the Earth hides it → it is gone. From the ground at night it never shows.
- [ ] With the telescope on the moon → the moon at its true size, as before.

## A short day on every body ([#1992](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1992))

Offline, in a window, `--frame earth --bodies E:/UnitSportSwitzerland/planets` (Cartoon), no `--date` (today's sky).

- [ ] `/goto Moon 17 59`, T, `/time speed normal`, watch a minute → the sun climbs or sinks visibly (about 15° a real minute), the stars and planets wheel with it; the Earth stays at the same place in the sky, its phase changing slowly.
- [ ] Wait or `/time add 6` → the sun sets, the night comes with the full star field; `/time add 12` → day again.
- [ ] `/time speed real` → the Moon's sky stands still to the eye (its real 29.5-day day); `/time speed normal` → moving again.
- [ ] Fly up from the Moon to 60,000 km (spectator) → the sun and stars swing back over the climb, the Earth does not move; no jump when the crossing into the Earth's sphere happens.
- [ ] `/goto Mars 0 0`, T → Mars' sun moves at the same pace; Phobos rises and sets.

## The Moon's ground light ([#2024](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2024))

Offline, in a window, `--frame earth --bodies E:/UnitSportSwitzerland/planets` (Cartoon).

- [ ] By day on the Moon (any sunlit site) → the ground reads grey, not white; the walker, boulders and a colony's modules cast hard black shadows.
- [ ] At a low sun (shortly after sunrise) → long shadows, bright sunlit slopes, black hollows; the relief reads strongly.
- [ ] At night on the near side (e.g. Hadley, `/goto Moon 26.13 3.63` on a night) → a dim bluish light from where the Earth hangs, relief readable, the walker's shadow pointing away from the Earth.
- [ ] At night on the far side (`/goto Moon -24.15 -126.15`) → a dim cool light from the north: not a flat grey; the horizon no brighter than the ground.
- [ ] Flying up from the ground to orbit → the ground brightens smoothly to the globe's look, no jump; from orbit the Moon looks as before.
- [ ] On the Earth (Switzerland) → nothing changed: shadows, ambient, the night.

## The sky on an airless body ([#1989](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1989))

Offline, in a window, `--frame earth --bodies E:/UnitSportSwitzerland/planets` (Cartoon), `--date 2026-11-15`.

- [ ] `/goto Moon 17 59`, T, look east and up → a blinding white sun: a bright core, long spikes, a soft bloom fading into black with no ring at its edge; no light shafts.
- [ ] Turn away from the sun there → a black sky with a few dozen bright stars (and planets); none drawn over the ground or the far horizon.
- [ ] `/goto Moon 26.13 3.63` (Hadley, lunar night) → the full star field (the Milky Way's stars, the Pleiades), the Earth hanging in it.
- [ ] Fly a long way on the Earth (10,000 km, spectator), come back down at night → the stars are still there.

## The telescope on the Moon ([#1995](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1995))

Offline, in a window, `--frame earth --bodies E:/UnitSportSwitzerland/planets` (Cartoon); then online, two clients on the Moon.

- [ ] `/goto Moon 17 59`, T, set up a telescope (from the catalogue), E at it → the view opens; the menu's first entry reads "Earth"; it centres the Earth; Up shows its readings (about −16 to −17, ~400,000 km, its lit share).
- [ ] Zoomed on the Earth → its phase matches the "lit %" line (a gibbous Earth when the Moon is a crescent from the Earth).
- [ ] Right / Left through the planets → each centred; Use → the drive holds the stars while the Moon's short day turns the sky.
- [ ] Quit and restart, `/goto Moon 17 59` again → the telescope is still there and works; pack it up with an empty hand.
- [ ] Online on the Moon: setting up → "works offline only for now" (until C3b, #1852); nothing appears on the Earth.
- [ ] On the Moon offline: a Swiss flag, a campfire, a photo card, a trampoline → each set down and still there after a restart; a zipline, a farm stand or a travel flag → its own refusal.
- [ ] Back on the Earth after placing on the Moon → nothing of the Moon's shows in Switzerland; the Earth's own flags are where they were.

## The sun as a body (PR [#1834](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/1834), [#1479](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1479))

Offline, in a window, `--frame earth` in Geneva (Cartoon), `--date 2027-07-15`.

- [ ] Noon (`--time 13`) → a small bright disc with a soft corona and faint spikes, no 20° blob; stars and planets near it hidden.
- [ ] Sunset (`--time 20.6`, then 21) → an orange disc low over the Jura, a wider warm corona; it sets behind the ridge, cut by it.
- [ ] Walk so trees or buildings stand in front of the low sun → beams between them; Settings → Graphics → "Sun rays" off → gone, on → back.
- [ ] Night (`--time 23`) → no blob anywhere; the moon at its own place.
- [ ] Fly up past 40 km (spectator) → the sun stays where it was, gains strong spikes over black; behind the Earth it is gone.
- [ ] VR (Link): the sun and the beams in both eyes at the same place.

## Placed things after a restart (PR for [#1835](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1835))

- [ ] Offline (`--frame earth`, Geneva): set up a telescope, quit, start again, E at it → the view opens and stays.
- [ ] At the longest end (500,000 mm), follow the moon from the menu → its surface holds still; on the drive (Use) it may tremble by a pixel.

## The phone: folded first, walking everywhere ([#1825](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1825))

In a window on a real map, Cartoon, first and third person.

- [ ] Third person, open the phone (Y twice): the unfold and the camera over the right shoulder are the old ones (about half a second), the phone seen from above and behind, its labels readable; walk with WASD and the picture stays steady and the phone stays in view; fold (Esc) and the normal camera and the corner phone come back. The idle chat hint and the key list are gone while it is open; the finger is only a fingertip over the page.
- [ ] Open, hold the right button and look around: the shoulder camera turns with the mouse; the cursor works the phone's tiles again on release. Walk into a wall or a tree behind you: the camera does not go through it.
- [ ] First person, open: the phone is still the small one in the lower right, no shoulder view.
- [ ] Walk with the cursor on a real mouse: open the phone on the Map, WASD to walk, move the cursor over a row, click it; hold the right button and turn the view → the cursor hides while held and comes back at the same place on release; does the hold-to-look feel right (no jump of the view on press or release)?
- [ ] On a real gamepad with the phone out (folded, then open): left stick walks, right stick looks, D-pad picks, A presses → A never jumps; hold B puts the phone away; the emote wheel does not open from D-pad ↑.
- [ ] Press Y three times → folded (about 0.15 s), open on the app you used last, put away; a digit on the cover opens its app; Y typed in the Map search types. Does it feel quick, not abrupt? In a car, Y is still the cruise control.
- [ ] Folded, the mouse looks freely with no cursor and the wheel zooms the camera; open, a cursor appears; Esc back to the cover and the mouse looks again.
- [ ] Open on any app and sprint from standstill (Shift) → the phone goes away; nothing stops the walk.
- [ ] Look at the phone folded and open while walking, in both views, at 1920x1080 → the screen is in the lower right, about 43 % of the width open, readable and clickable, the world and horizon visible, the body and the pointing hand not in front of it.
- [ ] A Map pick still hides the jump behind a black curtain, however you walk meanwhile.
- [ ] In a headset: the phone still opens by the free hand, the fingertip works the glass, the body walks (nothing changed).
- [ ] On a phone or tablet (touch): the PHONE pill takes it out folded, a tap opens it, the apps are square on and the stick does not walk meanwhile (unchanged).
## The shared motion helper, on the pause menu ([#1831](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1831))

In a window (`--menu`, or Esc in a world), Cartoon.

- [ ] Open and close the pause menu with Esc, a few times fast → it springs in (a slight overshoot, about 0.18 s) and shrinks out quicker (0.10 s); keys and the pointer work at once, Esc twice in a row never leaves it half-faded.
- [ ] Click Resume, Settings, Controls → each button squashes a little and springs back; the page it opens is not delayed.
- [ ] Settings › Gameplay › Reduce motion on, then open and close the pause menu → a plain fade, no scale and no squash.
- [ ] In a headset, open the pause menu → a plain fade, no scale.

## The Map app is a real map ([#1826](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1826))

In a window on a real map, Cartoon, first and third person.

- [ ] Third person, open the phone on Home (camera over the shoulder), then open the Map: the camera eases back to the normal one under the map and the small phone appears at the lower right; Esc to Home and it eases back over the shoulder.
- [ ] Open the phone on the Map (Y twice from the pocket): a large see-through map springs in over about three quarters of the view, the world visible behind it, the phone peeking at the lower right. Drag with the real mouse: it follows the hand without lag; the wheel zooms about the cursor.
- [ ] Walk (WASD) with the map up: the background fades to about 20 % over a fraction of a second, the labels, borders and arrow stay crisp; stop and it comes back. Judge it over snow, a bright sky and night.
- [ ] `/` (or the bar's Search): the drawer opens, type a town, Enter: the map glides to it and the card shows Travel; Enter again travels behind the black curtain. Esc closes the drawer, then the card, then the app.
- [ ] On a real gamepad: D-pad pans, LB / RB zoom, X opens the drawer, D-pad down to a row, A picks it, A again travels; the left stick keeps walking.
- [ ] Hold the right mouse button over the map: the view turns, the cursor returns where it was; click a marker right after.
- [ ] Adventure on: fog over unexplored land, found places as discs; off: every town, summit and pass, no fog.
- [ ] In a headset: the Map app still lists places on the glass (no map over the view); touch (`--mobile`): the same list.
- [ ] In a fox suit (`--fursuit fox`), open the phone on Home (the reflection in the eyes), then the Map: the big see-through map comes up with the camera eased back, and Esc to Home returns to the eyes.


## Walking and floating aboard the shuttle ([#1493](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1493))

Offline, in a window (Cartoon), `--frame earth` at Geneva or `--world fixture`, `--date 2027-07-15`; the shuttle from the ride menu.

- [ ] Parked: E stands you up behind the commander's seat; walk to the opening on the right, down the ladder, up again → it feels like a steep ladder, not a wall or a slide; the rail does not snag.
- [ ] By the hatch on the mid deck, the prompt reads "Out by the hatch"; E → you stand on the ground on the left of the hull, and E there gets you back in at the controls.
- [ ] `/orbit 400`, E: you float. The stick pushes you toward where you look, Space / Ctrl (pad A / B) up and down; let go near a wall and you stop; push off hard into the mid deck and drift → feels right, not twitchy or sluggish.
- [ ] Floating, third person: the figure treads (as in water) and strokes when pushing; it looks like floating, not swimming in air badly.
- [ ] VR (Link): floating with the left stick and A / B works; note how gripping and pulling should feel (the planned VR way).
- [ ] Two players online (a pilot, a walker): the walker floats in orbit and stands again in the glide and on the runway, seen right from the pilot's seat.

## Moon colonies' rooms on the interiors system ([#2005](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2005))

In a window, Cartoon, `--frame earth --chunks fixture:straight --sun real --date 2027-07-15 --time 10 --occasion none --moonsites artemis:close`, on foot.

- [ ] Walk in through an airlock and through every module and tube of Artemis Base (hub, each can, a moondust dome by a can's side door, the hangar down its steps) → no gap or hole in the walls, floors or doorways, no step at a doorway's sill, nothing to walk through; the rooms lit evenly, not washed out, screens and lamps glowing.
- [ ] The same at Moon Village (`--moonsites moonvillage:close`, its glazed alleys and stacks) and the Cold War biodome (`--moonsites coldwar:close`) → the alleys' walls and the biodome's ring wall solid, the garden walkable, the trees' trunks solid.

## Moon colonies on a server ([#2014](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2014))

A server with `--bodies`, a client in a window, Cartoon, `--date 2027-07-15 --time 10 --occasion none`, `/goto moon -89.384 -150.055 0.3` (admin).

- [ ] In a window, walk to an airlock's top step and press E, go through the chamber and press E again → the doors move as offline, and a second client sees them move at the same time (the headless check presses E; a look by eye is left).
- [ ] Watch the colonists in the hub and the cans → they walk the rooms without passing through furniture or walls, and come through the airlocks on their EVAs.

## A bot flies the shuttle ([#1498](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/1498))

Offline, in a window (Cartoon), `--date 2027-07-15`, on foot at Geneva's or Zurich's cargo apron by the parked shuttle.

- [ ] `/bot shuttle 300` → a bot walks to the shuttle, gets in, taxis without hitting the other parked aircraft, takes off; the taxi from the real stand to the runway looks sane (no lawn crossing through a building).
- [ ] Watch the take-off and, an hour or so later in game time (`/speed`), the landing on the same runway; the bot parks and climbs out by the hatch.
- [ ] `--frame earth`, free camera on the bot (`/bot shuttle moon orbit`, then follow it): the trip, the drop onto a colony's pad (inside its 60 m), the lift-off, home; the descent and touchdown look like a lander, not a crash.
- [ ] Online (server + client): `/bot shuttle 300` at Geneva → the bot flies round the Earth and lands home, seen from the ground.

## A planet followed at the longest end on any body (PR [#2029](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2029), [#2028](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2028))

`--frame earth`, on the Moon (`/goto moon 17 59`), a telescope set up, normal speed.

- [ ] Pick Jupiter in the target menu and zoom all the way in (wheel), then wait a minute → Jupiter's globe stays in the middle; the same with `/time speed real`.
- [ ] The same with a pad (D-pad up to zoom, X / LB to pick the target) and in VR (the eyepiece picture before the eyes) → it stays centred.

## Travel between bodies and the place search by body (PR [#2040](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2040), [#2039](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2039))

Offline, in a window, `--frame earth --bodies <planets>`, real terrain (`--chunks D:/...`), `--date 2027-07-15`.

- [ ] On the Moon (`/goto moon 0.67 23.47`, then T), M → the search opens on the Moon with its map; type `bern` after Page Up to the Earth, Enter → you land in Bern on your feet, the Earth round you.
- [ ] From Bern, M, Page Down to Mars, click Olympus Mons on the map → the fly camera arrives 220 m over the volcano (on foot: you stand on it).
- [ ] With a pad: LB / RB step the bodies, the D-pad and A pick a place; in VR the ‹ › buttons with the ray do the same.
- [ ] Online (a server): the stepper still browses, but another body's place says it waits for online play and nothing moves.

## Cover, scatter and fine ground on other bodies (PR [#2057](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2057), [#2016](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2016))

In a window, Cartoon, `--frame earth --sun real --date 2027-07-15 --time 10 --occasion none`, once with `--bodies E:/UnitSportSwitzerland/planets` and once without.

- [ ] `/goto mars 18.7 37.9`, T, walk and sprint a few hundred metres over the rocks → rocks from knee height stop you (step round or jump), smaller ones you walk over; the rocks never float or rebuild in view; the ground meets the horizon with no band or step.
- [ ] Spectator (Shift+T) low over the Moon and Mars at medium speed for a minute → no crater or patch pops in or out a few hundred metres to 2 km away as the squares follow you.
- [ ] Drive a Moon rover (`--moonrovercheck open` area, or one from a colony depot) into a boulder → it stops or rides over it, never through.
- [ ] `/goto mars 81 -40 4` and look round, then `/goto mars 72 -40 6` → frost to the horizon at 81°N, bare dust at 72°N (the cap's edge is ~77°N in July 2027); the cap's edge ragged, not a circle.
- [ ] `/goto europa 0 -87`, T → ice blocks, solid from about knee size; their sunny faces glint at a low sun.

## Concert cameras: the kit on the floor, the pit dolly and side track raised ([#2073](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2073), [#2059](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2059))

In a window, on the real tiles (the checks ran on generated terrain), at Geneva during a show: `--concert 1` (end), `3` (round), `4` / `7` (side west / east), `13` (thrust), `--time 22`.

- [ ] Walk to the pit dolly and the side track → the rails lie on the floor (pit) or on a trestle standing on it (side), never sunk into the boards or floating; the dolly rides them upright as it runs, its operator on its deck.
- [ ] `/concert camera take 2`, then `take 3`, drive each to both ends → the artist stays in frame over the deck's edge and over the crowd's heads; on a thrust the pit dolly stops short of the catwalk.
- [ ] Look up at the wire cam while `/concert camera take 4` flies it about → its four cables run from the roof's inner corners to the camera and follow it; it never flies into the stage's roof or screens (round: it circles the rig).
- [ ] `/concert camera take 11` (artist POV) during a song → the view rides the lead artist's head as they dance, steady enough to watch (no shake or roll), never showing the inside of their head; the mouse or right stick only looks a little round, the zoom works. Cut it to air (Enter) on a second client → the same view there.
- [ ] Watch the FOH long lens and the Steadicam on the program (`/concert view`) → they keep the lead artist framed as they move, without jitter.
- [ ] At an arena (Hallenstadion) and an open air (the Gurten) during a show → the tracks stand on the floor or the slope, the side track's trestle under the ceiling.

## The road web app as a static folder ([#2096](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2096), [#2095](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2095))

`tools/traffic-web/build.sh dist E:/somewhere/traffic-web`, then `python -m http.server -d E:/somewhere 8765` and http://localhost:8765/traffic-web/site/ in Chrome or Edge, visible (checked headless only; nothing is published).

- [ ] First visit, then close the tab and open it again, with the browser's network panel open → the second time no `dotnet-*` file comes over the network ("(ServiceWorker)"), and the editor still builds.
- [ ] Stop the server and reload → the editor still opens and builds (offline, from the service worker).
- [ ] The About and licences link, the OpenStreetMap link → both open; the licence texts are readable.
## Radio: the song shown is the song heard ([#2126](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2126))

An exported build with real songs, joined to a server with its own CDs (the checks use click tracks).
- [ ] Start the game with a default CD still missing locally (or delete one from `user://cds`) and join the server while it burns → every radio row and "now playing" title matches the song you hear, on a thrown radio and in the hand, through next / previous and every mode
- [ ] After that session, play offline → the local list is your own CDs again (not the server's), each title matching its song

## Driving a train from its cab ([#2116](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2116), [#71](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/71))

In a window, Cartoon, `--date 2027-07-15 --time 14`, beside a real line (Valais: `--frame flat --chunks D:/UnitSportSwitzerland/terrain_chunks`, by the Sion line), or on the fixture course with `--world flat --traincheck 1,shots` to see it driven. Checked headless (`--traincheck` for every consist) and over loopback (`tools/trainnetcheck.sh`) only.

- [ ] Within 30 m of a track, the picker's Train (or `--seat train:1`) → an InterCity stands on the nearest track facing your way; away from any track, "No track here".
- [ ] W / S held, then let go → the lever moves notch by notch and stays where it was left; the HUD shows P1..P8 and B1..B7, and the speed against the limit.
- [ ] Drive at power through a curve and toward a switch set with A or D → the HUD's "ahead" figure falls before the curve and the diverging switch; the train takes the side you set; at more than 10 km/h over the limit "OVERSPEED BRAKE" brakes it.
- [ ] Drive a minute without touching anything → "DEADMAN" from 30 s, the train brakes to a stand at 37 s; pull the lever into braking to release it.
- [ ] V → the cab: the desk, the dials and the lever in front of you, the line through the windscreen, the view steady at speed.
- [ ] A second player beside the line → your train's cars on the rails on their screen too, in curves and through switches; E out of the cab puts you beside it (the train is not parked yet).

## Explicit cross sections in the road editor ([#2113](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2113))

`tools/traffic-web/build.sh OUT_DIR` (AOT=1 for speed), serve `OUT_DIR/site`, open `editor.html` in Chrome or Edge, visible (checked headless only), and open `tools/RoadGen/Design/examples/explicit-sections.json` (Open).

- [ ] Select road A1, drag a grip in the section drawing with the mouse, then with a finger on a touch screen → the strip follows smoothly in 5 cm steps, stops at its kind's bounds, and the plan rebuilds once on release.
- [ ] Click "Explicit strips" on a road drawn by the rules, reorder strips with ← →, change a lane's way and arrows → the plan's preview while it rebuilds shows the strips where they are, and the built road matches it.
- [ ] Drag a road's end while it has explicit strips → the preview under the drag is as wide as the strips, not the class.
- [ ] Keyboard only: Tab through a strip row (kind, width, way, arrows, ← → ×) → every control is reachable and reads its tooltip.

## A train's controls on a pad and in VR (#71 phase 3)

`--seat train:1` beside a line (or the fixture with `--world flat --traincheck 1`), a pad, then a headset (`--vr`).

- [ ] Pad: RT / LT move the lever and it stays, A emergency, the left stick sets the next switch, RB / LB the reverser standing, X the doors standing → the HUD's lower line names these pad buttons.
- [ ] VR, V into the cab → the lever on the desk left of you: grip and push forward for power, pull back for braking; the reverser beside it; the red button and the doors button on the right of the dials; each works as on the pad.

## A driven train through real switches ([#2135](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2135), after #2122)

On tiles rewritten with #2063 phase 4 (`RNOD`), `--seat train:1` beside a station throat (Lausanne, `--at 2537300,1152190`).

- [ ] Drive toward a facing turnout with A or D set → the train takes the side you set at the record's diverging speed (the HUD's "switch ... diverging NN"); from the straight leg it never takes the diverging one backwards; over a diamond it keeps straight on.

## A parked train ([#2142](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2142), [#2135](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2135))

In a window, Cartoon, `--date 2027-07-15 --time 14`, `--seat train:0` beside a real line (Valais: `--frame flat --chunks D:/UnitSportSwitzerland/terrain_chunks`, by the Sion line) or the fixture with `--world flat --traincheck 0,shots`. Checked headless (`--traincheck`) and over loopback (`tools/trainnetcheck.sh`) only.

- [ ] E while the train runs above walking pace → "Stop the train to get out", you stay in the cab; stopped, E → you step down beside the cab's door and the train stays where it stood, on the rails in a curve too, not in a straight line.
- [ ] Walk into its cars, try to walk through a coupling → solid; push it with a car → it does not move.
- [ ] E at the cab's door (the prompt bar says "Get in the train") → back in the cab, the same train facing the same way; W drives it off along the same track.
- [ ] Walk the length of a FLIRT or an InterCity to the far end's cab, E → you drive from that end (the head lamps there, the line ahead through that windscreen); a goods train offers only its engine.
- [ ] A second player watching → your parked train on the rails on their screen too, gone the moment you get back in; with a pad (Y) and in VR (the grip at the cab's door) the same.
- [ ] Park it, walk 300 m away and come back → still on the rails (posed once, not every frame); on a real line, park it, let the tiles around it reload (walk far and back) → on the rails again.
## A train cab's working dials ([#2135](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2135))

In a window, Cartoon, `--date 2027-07-15 --time 14`, `--seat train:0` then `train:1` beside a line (or `--world flat --traincheck 0` / `1`), V into the cab. Checked in the check's 1280x720 shots and the model viewer only.

- [ ] Power up to speed, then brake → the middle dial's needle follows the HUD's speed; the yellow mark on its rim sits at the HUD's limit and moves when the limit changes; the right dial (brake cylinders) rises to about 3.8 bar on B7 and falls on release, the left one (main pipe) drops from 5 to 3.5.
- [ ] Space (emergency) → the left gauge falls to 0 and the top-left lamp lights red; open the doors standing → the lower-left lamp lights green.
- [ ] Drive 30 s without touching anything → the top-right lamp lights yellow; go 6 km/h over the limit → the lower-right lamp lights red.
- [ ] At your screen's size and FOV → the dials read at a glance, are not hidden under the HUD's two lines, and do not hide the track ahead; in a tunnel and at dusk they still read (backlit).
- [ ] VR (`--vr`) in the cab → the dials sit in front of you at the desk's front, readable in the headset, and do not get in the way of the lever and the buttons.
- [ ] A second player rides beside your train → through its windscreen the needles and lamps move with yours (speed, pressures, lamps; no limit mark there).
## A driven train's horn and sounds ([#2135](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2135))

In a window with sound, `--seat train:0` (FLIRT) or `train:1` (InterCity) beside a line, or the fixture (`--world flat --traincheck 1`, then drive by hand); the sound player (`--sounds`, categories TrainSounds and Train) for the sounds alone.
- [ ] Hold H (pad D-pad ←) in the cab → the two-tone horn: the high tone, then after half a second the low one until you let go; a tap is the high tone alone. It sounds like a Swiss loco's horn, loud but not painful, no click at the start or the end.
- [ ] Pull away at full power to 120 km/h, then coast → the motors' whine climbs with the speed and is not annoying over a minute; coasting it drops to a murmur.
- [ ] Full service brake from 60 km/h to a stand, then the lever back to neutral → a hiss as the brake applies, a squeal over the last 20 km/h, gone at the stand; a brighter hiss as it releases.
- [ ] G standing (open), then G again (shut) → the doors slide; closing, the warning beeps, then a thump as they shut home.
- [ ] Drive 35 s touching nothing → the deadman's buzzer after the lamp, until it brakes or you answer (Shift).
- [ ] A second client beside the line as the first drives by sounding the horn → it hears the horn, the motors and the brakes from the passing train, as loud as a train should be from the platform.
- [ ] VR, V into the cab → the horn lever on the desk right of you: grip and push down, the horn sounds while held.

## Phone frame rate: Very low detail, 0.5 scale ([#2171](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2171))

On an Android phone with the release APK of this PR (measured only on a Mi 8, debug side package, offline generated world).

- [ ] Fresh install, play solo → Settings shows Detail "Very low", render scale 0.5; about twice the frame rate of the previous release at the same place.
- [ ] Update over an older install that kept the old defaults → Detail "Very low" and 0.5 after the first launch; any other setting you changed is untouched; one you set to something else than Low or 0.6 is kept.
- [ ] Look on the phone screen at 0.5 with FXAA → text and the HUD sharp (2D is not scaled), the 3D soft but readable; touch controls respond as before.
- [ ] Join a server from the phone → same frame rate (only offline was measured).

## Phone: fewer ground triangles ([#2176](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2176))

On the Mi 8 (or any phone) with a release APK of this PR, in the real Swiss region (the measurements ran on the generated fill, a plain with little relief).

- [ ] Walk or drive on real mountain slopes, valley floors and a village on the phone → the ground near you is as sharp as before; farther out it softens smoothly, with no visible popping steps while you move and no thin gaps along the leaf borders (about every 600 m) or at tunnel portals and building pits.
- [ ] Climb a steep hillside and look across the valley → ridges keep their silhouette; no flat-shaded facets on cliffs a few hundred metres out.
- [ ] Same spot as on the previous release → clearly higher frame rate (about 22 fps against 15 at Very low, 0.5 scale on a Mi 8, generated fill).
- [ ] Morning or evening sun in real mountains on the phone → the ground no longer shadows itself (new phone default); trees, buildings and props still shadow the ground, and slopes still read as slopes. Too flat? `--groundshadow on` is the old look.
- [ ] Play 10 minutes without a break → the frame rate holds instead of dropping after about 4 minutes.
- [ ] Take a photo with the camera item (any device) → the white flash still shows and fades.
- [ ] Optional: `--groundshadow off` (phones only matter if the frame rate is still short) → ground no longer shadows itself; trees and buildings still shadow the ground.

## Timetabled CGN steamers (PR [#2108](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2108), [#379](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/379))

In a window on the D: region with the N4 line (`--frame flat --steamer-lines <transit_boats.json>`, or a `transit_lines.json` holding it), on foot at Bellevue's landing (`--at 2501141,1123417 --time 10`), then a second client joining.
- [ ] Wait for the steamer → it comes in slowly along the pier, ends a few metres off it, and is drawn in sideways onto the berth; nothing clips through the pier head; the board on its paddle box says "N4 → Corsier GE".
- [ ] Walk over the gangway while it lies there, stay on the upper deck → it leaves on time, turns out onto the lake and berths at Corsier the same way; you stay aboard.
- [ ] The second client on the Corsier pier → it sees the same steamer come in, with you standing on its deck.

## Railway signals in game ([#2087](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2087))

On a region rewritten with #2063 phase 6, `--frame flat`, Lausanne station:

- [ ] Each station throat and platform end has a 6 m mast beside the track, its black screen facing the trains coming at it; none stands on a track or a platform.
- [ ] With AI trains on (F9, Traffic → "Rail blocks" to see the blocks): a signal shows red while its block is held (red in the view) and green once it is free; a distant signal shows orange where its block is held.
- [ ] With traffic off, every main signal shows red and every distant one orange.


## Motorway tunnels after ASTRA (PR [#2201](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2201), [#2193](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2193))

In a window on the Geneva region (`--frame flat --chunks D:/UnitSportSwitzerland/terrain_chunks --at 2496215,1119090 --date 2027-07-15 --time 13`), driving a car into the Vernier tunnel's north-east mouth and through it, then on foot.
- [ ] Drive in at speed → the brighter entrance zone and the lamp rows read as a lit motorway tunnel, not a glowing box; the lane lines carry on inside; no flicker on the walls or the kerbs.
- [ ] Brush the kerb and the wall → the car rides up the 18 cm kerb's chamfer onto the walkway and stops at the wall without snagging or launching; it never ends up inside the wall.
- [ ] On foot, walk along the walkway → you pass an orange SOS niche on the right every 150 m and a green lit exit on the left every 300 m; the blue and green signs are readable and not floating.
- [ ] At night (`--time 23`) → the tunnel looks the same as by day, and the portal collar and wing walls sit on the ground at both mouths of a covered cut (Bachet, tile 2498_1114).

## Motorway bridges and overpasses (PR [#2200](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2200), [#2194](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2194))

In a window on the D: tiles (`--chunks D:/UnitSportSwitzerland/terrain_chunks`), summer daytime: the A1 between Geneva and Nyon (the Nyon overpass at 2505483,1138967, the Versoix viaduct at 2500187,1126320).
- [ ] Drive a car along an A1 viaduct, then against its outer edge → the car rides the deck without a bump at the deck joints or a tile cut, and stops at the edge beam and Leitmauer; it does not fall through between the two carriageways' decks.
- [ ] Drive under the Nyon overpass on the A1 → the median pier stands between the carriageways without touching either, and nothing of the deck comes lower than a lorry's height.
- [ ] Fly along a viaduct and under it → piers stand on the ground (none floating or sunk deep), spans look even, the deck ends close with an abutment; nothing flickers where the decks meet the roads.
- [ ] Walk off a deck end in VR → the abutment and wing walls read as one structure, nothing is open underneath.

## Motorway railings from ASTRA (PR [#2199](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2199), [#2197](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2197))

On tiles rebuilt with this branch (`RoadGen --rewrite`), driving the A1 at the Nyon interchange (`--at 2505500,1139000`).
- [ ] Drive along the outer box rail, then into it at a shallow angle → the car is stopped by the rail and slides along it, without passing through between the 2 m posts.
- [ ] Drive onto a ramped terminal at a gore from its low end → the car climbs over or is stopped as with any low prop, with no snag or launch.
- [ ] Look at the median from the driver's seat → one row of posts with a rail on each face reads as the Swiss double guardrail, not as two separate rails.

## Traffic knocks a player on foot ([#2211](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2211))

- [ ] Offline, step onto a road in front of a traffic car too fast to stop: you are knocked over ("RUN OVER!", ragdoll, damage), thrown ahead of it and up, not glitching inside the car.
- [ ] Online with `--servertraffic` on the server, the same with a server car: knocked over as offline; the other player sees you go limp.
- [ ] Online, leave a car standing in a lane: the server's cars stop short of it and wait; none drives through it.

## Ontario driving rules: stops, turn order, right on red (PR [#2230](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2230), [#2228](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2228))

In a window, Cartoon, summer day: the course built by `tools/ontario-course.sh` (`STAGES=build`), then `--chunks <OUT>/region --rules ontario --at 2940500,1320500 --date 2027-07-15 --time 12`.
- [ ] Watch J1 (the all-way crossroads at the start) for a few minutes → every car stops at its bar; they go one at a time in the order they stopped, two opposite cars going straight together; none waits forever.
- [ ] Drive a car to J6's lights (`/tp 2942500 1321450`, heading north) and stop at the red → the line "Right turn on red: stop, then yield…" shows under the middle of the screen while you wait; it goes when the light turns green or you drive off; the same on a pad, and on the VR panel with the wheel.
- [ ] Watch J6 on red → cars turning right stop at the line first, then turn when nobody is crossing; with `--rules switzerland` none turns on red and the hint never shows.
## Bus stops and doors ([#2105](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2105) B2)

A server with `--servertraffic --busline fixture` on `--world fixture --chunks fixture:junction`, a client joining (and a second one), on foot at the line's second stop (`(480, 0, 500)`):
- [ ] Wait by the pole → the bus stops for you; while its doors are open it leans down about 7 cm on the door side and rises again once they shut; three falling beeps just before they close.
- [ ] Sit aboard: the hint shows "Request the stop" (G / pad X); with nobody asking, the bus drives past the next stop at about 25 km/h without opening.
- [ ] Press G (pad X; in VR grip while seated) → "Stop requested.", a two-tone bell, a red STOP lamp at the front; the second client sees the lamp and hears the bell; the bus stops at the next stop.
- [ ] Standing at a pole, E (pad Y; VR grip at the pole) asks for the stop the same way; away from the poles, E does nothing.
- [ ] Stand in the middle doorway past the departure time → the doors stay open (up to 10 s); step out and they close.
- [ ] The beeps and the bell are in the sound player (`--sounds`).

## Bus next-stops display ([#2105](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2105) B3)

The same setup as "Bus stops and doors":
- [ ] Aboard, the screen behind the driver shows the line, its destination, the next three stops with minutes counting down and the terminus; it reads well from a seat (Cartoon).
- [ ] As the bus stands at a stop: three rising notes as the doors open; the stop just served leaves the list.
- [ ] A late bus (block it with a car for a minute): the screen's minutes and the stop's countdown board both run late, the second client's the same.
- [ ] The gong is in the sound player (`--sounds`).

## Kerbside parking ([#2258](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2258), Street life S4)

On tiles rebuilt with the PR (`RoadGen --rewrite`, then `--cover-only`), Cartoon, `--date 2027-07-15`, daytime:
- [ ] A residential street: cars along one built-up kerb in painted bays (none along a park, a wood or a field; a village only a few near its centre), facing the traffic on that side, none across a driveway you can see, none on a crosswalk.
- [ ] A town residential street: blue zone bays (blue lines), cars in runs with empty stretches; a centre street: white bays. The junction's corner kerb coming out over the strip, no car in the corner.
- [ ] Drive into an empty kerbside bay and park; walk into a parked kerbside car (it is solid), aim at it and get in (it wakes).
- [ ] Online, a second client sees the same cars in the same bays.
- [ ] Frame time in a dense centre street with both sides full: no worse than the same street on main.

## Village dressing ([#2267](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2267), Street life S10)

Cartoon, `--date 2027-07-15`, daytime, any village on the D: tiles (Riddes for the Valais):
- [ ] Walk a village lane: garden fences, hedges and low walls along the street with a gate gap at each door, vegetable patches and fruit trees beside and behind houses, a woodpile against some walls, a bench by some doors, a few flags; nothing in a town centre.
- [ ] Walk into a fence, a hedge, a woodpile, a bale and the fountain: each is solid; walk through a gate's gap and through a vegetable patch.
- [ ] Drive a car slowly into a garden fence: it stops the car like a wall (no launch, no fall through).
- [ ] A village church: a trough fountain and a big linden tree on its square, neither on the road.
- [ ] Online with bots: a bot walking a village street does not pass through a fence (the server builds the dressing's collision).
- [ ] VR: the pieces look right at standing height (fence 1 m, hedge 1.2-1.5 m, bench seat 45 cm).
- [ ] Frame time walking through a village: no worse than with `--novillage`.

## Overhead layer: flags and projecting signs ([#2278](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2278), Street life S8)

Cartoon, `--date 2027-07-15`, daytime then night, Geneva's old town and the Rhône bridges, Lausanne's centre and Grand-Pont:
- [ ] Walk an old town's main street: rows of Swiss, cantonal and communal flags out of the facades at the first floor, and projecting signs (iron bracket and board) over shop fronts, their words reading left to right from both sides.
- [ ] A centre's shops: some lit sign boxes, glowing at night.
- [ ] A town bridge: flagpoles on both parapets, staggered; walk and drive into one: it is solid.
- [ ] A village church square: a flagpole beside the fountain.
- [ ] VR: a facade flag's pole is well over head height (4 m), a sign's board over 4.5 m.
- [ ] Frame time walking an old town: no worse than with `--nooverhead`.

## London, Ontario's street look in town: furniture, names, PXOs, heads ([#2242](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2242))

The London leaves rebuilt with #2242 (`--cube-roads --cube-osm ...`, then `--cube-network`, `docs/notes/tools/ontario-street-sources.md`), Cartoon, `--date 2027-07-15 --time 13`.
- [ ] Walk up to a pedestrian crossover with flashers: its amber lamps start flashing in turn (ground bar, and on a Type A or B the overhead lamps) and stop about the walk line's length in seconds plus 5 s after you leave.
- [ ] At a downtown light, watch a walkers' head through a cycle: white walking person, then the orange hand flashing with the seconds counting down beside it, then the steady hand.
- [ ] On an older residential street, the wooden poles' lines run pole to pole with no line through a house or across the street; walking or driving into a pole, a light or a hydrant stops you.
- [ ] A corner's green name blades read the real street names from both sides.

## News service for NPCs ([#2358](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2358), [#2347](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2347))

- [ ] Restart the host once → `tmux ls` has `unitsport-news` again and `/news/index.json` on the site has a new date (deployed Dec 15 2026 with `tools/deploy-linux.sh --news`)
- [ ] Start the game once that is up, then look in `user://news` → the index and the cantons' packs are there; start again offline → no error, same packs
- [ ] With a free `NEWS_OTD_KEY` → the log says "siri ok" with some facts; compare three lines with the real disruptions

## Build wheel ([#2414](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2414))

- [ ] Mouse: hammer in hand, hold B, aim with the mouse: the sector under the pointer lights up, the middle shows its cost; the wheel or Q / E changes the material and the counts follow; let go to pick; a quick tap of B changes nothing; Esc cancels. Does the ring feel fast enough, is the dead zone right, is the text readable over snow and over a dark scene?
- [ ] Pad: a quick tap of D-pad up turns the piece on release; a hold (about half a second) opens the wheel and does not turn; right stick aims, D-pad or left stick left / right changes the material, B cancels; Aim + D-pad up still changes the material at once. Does the half second feel right, or is a tap ever read as a hold?
- [ ] VR (Quest): hold the right stick up, aim with the right hand, left stick left / right for the material, let go to pick; a tap of the right stick up turns the piece. Is the ring big and far enough, are the names and counts readable, does anything cover the view?
- [ ] Touch (phone): the Emotes button with the hammer in hand opens the build wheel (not verified): can a finger aim at the 8 sectors and the 4 materials, and does the ring fit above the thumbs?
- [ ] A sector that is dimmed says why in words (walls only in sandbags; "Need 3 Stone"), and one the pack cannot pay for can still be picked.
## Phone and eyes: a real reflection, blinks, breathing hands, the trip's black (PR [#2419](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2419), [#2400](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2400))

In a fursuit with big round or pie eyes (fox, dog, bear, bunny), by day, desktop:
- [ ] Open the phone on Home, third and first person → the phone, both forearms and the landscape in the shoulder-side eye, the phone upright and ~15 % of the eye, no sleeve over a tile; the screen reads the right way round
- [ ] Look at the hands, sleeves and the phone's rim in the eye → as crisp as the screen's text, no purple edge; the landscape behind is softly blurred, no rings at the rim
- [ ] Open it in a place with mountains in front (Lavaux, Rigi viewpoints) → sky, mountains and ground still told apart in the blur round the upper rim; colours like the direct view
- [ ] Watch the eye for 30 s → it blinks, the lid covers the reflection; a click during a blink still works; the hands rise and sink a few millimetres, calmer with the cursor on the screen; nothing moves with Reduce motion on
- [ ] Walk and turn with the phone open → the hands glide; does the landscape in the eye step (it is filmed at 15 Hz)?
- [ ] Travel from the phone in a suit, third person → the lens goes slowly on into the eye, the pupil closes over the picture, black; at the new place it comes out of the eye with the new landscape in it, sharp (no phone, no blur), round the head and back behind you, no phone in hand; does it feel smooth, is any part too fast?
- [ ] The same without a suit, from Home (camera over the shoulder) and from the Map → the lens first swings round to the face, then into the eye; out as above
- [ ] First person without a suit → your lids close to black and open on the new place; in a suit it goes into the eye and the lids open at the end
- [ ] With dark glasses, a Fasnacht mask → it stops just before the face and goes black
- [ ] Travel standing close to a wall, in a narrow street, on a steep slope, and to such places → the swing does not go through anything
- [ ] Esc at any moment before the black, on the pad B → the lens goes back the way it came; after the black nothing happens
- [ ] Settings, Reduce motion → plain fades
- [ ] On a touch phone → the Cancel button is there about a second, then the lens leaves from the square view; how does that look?
- [ ] A bulky coat: look at how the arms sit in it in the reflection
## Shooting ranges: targets, butts, aprons ([#2407](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2407), stage 2)

- [ ] Walk to the 300 m / 50 m / 25 m facility at LV95 2559500,1186000 in Cartoon and PS1: a row of numbered target frames with a timber butt behind them stands at each range, and on the far side a pad with mats (300 m, 50 m) or tables (25 m), a canopy, numbers hung under it and a red flag
- [ ] From the firing pad the lane numbers read the right way round, the faces are the ring faces, nothing floats and no part stands inside the ground
- [ ] Walking into the posts, tables, butt and pole stops you; no trees stand on the pad, the butts or between pad and targets
- [ ] On a hillside range the butt is missing where the slope already rises behind the faces
- [ ] Where a longer range shoots over a nearer one (Jussy, LV95 2509770,1120823) the nearer butt is lower or gapped and some of its frames are missing: it still looks built that way, not broken
- [ ] Petit-Lancy (2497509,1117037): the mapped wall ends cleanly either side of the 300 m lanes
- [ ] Fly or drive past a range: it appears with its tile, once, and goes with it (no double butts where two tiles meet)

## Shooting ranges: taking a lane and shooting a series ([#2407](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2407), stage 3)

Petit-Lancy, `--at 2497509,1117037`: 300 m, 50 m and 25 m.
- [ ] Mouse: take a 300 m lane, hold the aim, hold the breath and shoot ten with care; then ten as fast as the gun allows. About 85 to 95 against clearly less. The numbers so far are a simulation's
- [ ] The same with a gamepad: the right stick is fine enough to hold the black through the sight
- [ ] VR: lying at the lane the view is not sickening and not inside the mat; the hand's turn moves the cross on the monitor's target, slowly enough to aim, and the panel is readable
- [ ] Two players side by side: each sees the other lying or standing, hears the shots, sees the marks appear and the score under the name
- [ ] Take a lane with your own pistol or rifle and a few rounds: they are spent, then the range lends a gun, and your own is in your hand when you get up

## NPC language model download (PR [#2378](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2378), [#2377](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2377))

Hidden for now ([#2649](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2649)): start with `--npc-model-row` to test it, on a desktop with a llama-server (a release's `bin/llama`, or `--npc-llama-server`): Settings > Data > NPC language model. The model is Gemma 4 E4B.

- [ ] Download the real 5.0 GB model from Hugging Face (never done in the game, only its address, size and hash were checked); cancel at 30 %, start again, quit the game at 50 %, start again → the bar restarts after a cancel, resumes after the quit; at the end "Checking", then "Use it" is on and the file is in `user://models/npc`
- [ ] With a full disk or a cut network → the row says why, "Try again" resumes
- [ ] Delete → frees the file, the toggle goes back to the server's lines
- [ ] Reach every button of the row with a gamepad (D-pad, A, B for the popups) and on the VR panel with the pad or the laser → focus never lost after a state change
- [ ] On a Mac with Apple Silicon (macOS PR): the row's text names the Mac and 16 GB; the model answers

## London playtest's signals and signs ([#2438](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2438))

London's leaves rebuilt from `--cube-network` with #2438, Cartoon, `--date 2027-07-15`.
- [ ] Queens Ave at Colborne St (42.988 N 81.240 W): the ONE WAY arrows point west, the way the cars drive and the far-side heads face.
- [ ] Drive up to a few lit junctions: a STOP HERE ON RED sign stands on your right at the stop line, its arrow pointing down at the line, and it never stands in a lane or a crosswalk.
- [ ] A walkers' head through a cycle: the symbols in the upper section, the countdown in the one under it, both readable from the far kerb.

## Motorway added lanes and lane drops as road pieces ([#2451](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2451))

In a window on the test region (`--frame flat --chunks <region> --origin 2912500,1319300`), Vehicle paths on:
- [ ] The parclo's motorway exits and entrances → exiting cars move into the added lane before the ramp, entering cars run on in it and move left before it closes; no path cutting across the gore
- [ ] The Perly A1 branch bridge (`--origin 2910650,1317300`) → the right lane's edge line closes in over ~95 m, cars leave it before it ends, the one-lane road goes on in line

## Motorway exit gore follows the turn path ([#2480](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2480))

- [ ] Any motorway exit, best a sharp one (Perly's, or the test region's at `--origin 2912500,1319300`) → from the nose G, the ramp's edge line on the gore side and the added lane's outer edge curve into the ramp with no corner where the ramp starts; the gore's chevrons still sit between them

## London, Ontario's dual carriageways as one road with a median (PR [#2443](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2443), [#2439](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2439))

The London store republished after #2443, Cartoon, `--date 2027-07-15 --time 13`.
- [ ] Drive Wonderland Road through Southdale, Oxford and Sarnia both ways: one junction each, the median a kerbed island you cannot drive through, traffic keeping to its own side and turning left from the pockets.
- [ ] Walk across a merged arm: one crosswalk per arm, the median's kerb no wall to step over.
- [ ] Ride a bike along Upper Queen Street or Pond Mills Road: painted bike lanes; elsewhere no bike path that OSM does not map.

## Shooting ranges: gun serial numbers and sight correction (PR [#2500](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2500), [#2498](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2498))

At a real range (a window, Cartoon, then PS1), with the lent gun and with a pistol or rifle of your own:
- [ ] Open the inventory and hover a gun → its number ("No. XXXX-XXXX-XXXX") in the details and the tooltip; two pistols have two numbers; drop one, pick it up again → the same number
- [ ] Take a lane and fire a few sighting shots with no clicks → the group is 6 to 9 rings off the middle and the monitor says which way ("Group: 7 right, 4 down of centre"); the first shot may miss the card: "Last shot off the card, high right"
- [ ] Click the other way with the arrows (pad: the D-pad; VR: the right stick) → one ring a click, a small tick and a short rumble, "Sights: 7 left, 4 up", the group centres; the phone does not come out on Up, the emote wheel does not open on D-pad up
- [ ] Get up, walk away, take the same lane again → the sights are as you left them; take it with another gun → that one is fully out again
- [ ] Come back after 10 minutes, or from another range → "Sights may have moved" in amber on the group line and the group is 1 to 2 rings off; stay 20 minutes at a lane → about a ring; a scored series is never changed under you
- [ ] Settings > Gameplay > Sight drift: Off → a new gun hits where you aim, the clicks still work
- [ ] The 4 key rows in the lane's key list read well on the pad and in the headset; the monitor's extra lines fit the panel on a small window and in VR

## Shooting ranges: the Swiss programmes (PR [#2517](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2517), [#2499](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2499))

At a real 300 m range and a real 25 m one (Petit-Lancy, `--at 2497509,1117037`), a window, Cartoon, then PS1:
- [ ] G (pad: X; VR: the left X; phone: the button) goes round "Obligatorisches Programm", "Feldschiessen" and the free series in the region's language; at 50 m there is nothing to choose
- [ ] With a gun never sighted in the monitor says so before the start; with the hunting rifle the range lends a Fass 90 on the first go and starts on the second
- [ ] Shoot the compulsory programme at 300 m with care, then the Feldschiessen → passed, with a card or a wreath; the target changes from the black A5 to the green bust on the lane, the neighbours keep theirs
- [ ] A rapid string: "Anschlagen" (French or Italian in those regions, English beside it), "Feuer", the 10 s calls, the last 5 counted; time enough to aim each shot without hurry? The hits come up only at the end
- [ ] The pistol: "Sind Sie bereit?", "Achtung", 7 s, "Feuer", "Halt"; shot standing, the sight sways more than lying and the breath helps less → with care a card is usually but not always earned; hurried, about 150 of 200
- [ ] After each pistol shot the sight picture flips up and a little right and settles within a second or two → a player sees it and learns to wait; shooting fast visibly costs points (keyboard and mouse, pad; in VR the same jump on the monitor's dot)
- [ ] The bust is easy to aim at through the sight in fog, at dusk and in PS1; nothing on the cards flickers
- [ ] VR: the command at the top of the panel is seen while aiming, and the result sheet is readable

## Ontario 400-series interchange ([#2488](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2488))

In a window on the test region (`--frame flat --chunks <region> --origin 2912000,1331000`), Cartoon, `--date 2027-07-15 --time 12`:
- [ ] Drive the freeway east from E 2910100 → the guide sign (401, EXIT n) on the right well before the parclo's exit; the left edge line yellow, the lane dashes short with long gaps; a single broken 20 cm line along the exit lane; no chevrons in the gore; the green EXIT sign at the gore
- [ ] Take the exit to the parclo's south terminal → far-side heads at the lights, the two left and two right lanes; turn onto the arterial and look back: DO NOT ENTER at the ramp's mouth and further in, ONE WAY on its right
- [ ] Drive the wrong way up an off-ramp (from the arterial) → a WRONG WAY sign facing you at the gore
- [ ] The diamond at E 2914000 → both terminals at lights; entrances leave the terminal, no free loop
- [ ] Vehicle paths on → no car spawns or vanishes on the arterial's bridge or on a ramp; generators stand out on the freeway

## Plot edges along village streets (PR [#2465](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2465), [#2461](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2461))

In a window, Cartoon, `--date 2027-07-15 --occasion none`, at Chéserex (`--at 2502840,1140197`) or Bretigny (`--at 2539081,1160631`):
- [ ] Walk along the street → hedges, fences and low walls line the gardens 1.6 m off the road, with a gate at each front door and an opening at each garage; walk into a fence → it stops you, walk through a gate → it does not
- [ ] Drive a car along the street and into a hedge → it collides; drive up a gravel drive → no bump at its edge
- [ ] Compare with `--noplotedges` at the same spot → only the plot edges, drives, paths and letterboxes differ

## Vineyards: vine rows and terrace walls (PR [#2539](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2539), [#2530](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2530))

In a window, Cartoon, `--date 2027-07-15 --time 11 --occasion none`, on the Corniche above Epesses (`--at 2546522,1149226`):
- [ ] Walk off the road into the vines and along a terrace → you pass between the rows; the stone wall at the terrace's foot blocks you, and you can stand on its top
- [ ] Drive a car off a track onto a terrace and toward a wall's face → it stops against the wall; driven over a wall's edge from above, it drops to the next terrace
- [ ] Walk up a steep footpath through the vines → the concrete steps sit on the path, without floating or sinking
- [ ] Fly at 30-80 m over Lavaux and Saillon → the rows end at about 62-66 m from the camera, a ring that reads as acceptable against the painted rows past it
- [ ] With a pad and in VR, walk the same terrace → nothing new to press; the walls block as they do on foot

## Zone and speed signs at zone boundaries (PR [#2534](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2534), [#2523](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2523))

Needs road tiles rebuilt with the v9 OSM overlay (the D: tiles have no zones yet: no zone signs there). On the E: copy of Nyon
(`--chunks E:/UnitSportSwitzerland/scratch/s4/2523/chunks`), in a window, Cartoon, `--date 2027-07-15 --occasion none`:
- [ ] Drive from the 50 road into a Zone 30 side street (`--at 2505377,1138280`) → the "ZONE 30" panel stands on your right as you turn in; drive back out → "end of zone" on your right, struck through
- [ ] Walk the old town's Begegnungszone (`--at 2506439,1138352`) → the "ZONE DE RENCONTRE" 20 panel at its entries, in French; nothing at junctions inside the zone
- [ ] Read a panel from 10 m → its words and number are legible and not mirrored; drive past it → it does not block the lane
- [ ] Compare with `--no-zone-signs` at the same spot → only the zone panels differ

## Engadin houses and kerbless lanes (PR #2541, #2533)

Needs Guarda's and Ardez' tiles: built on E: in `E:/UnitSportSwitzerland/scratch/s4/2533/chunks` (2806-2810 x 1183-1184);
D: has no Engadin tiles. Launch with `--chunks` there, `--date 2027-07-15`.
- Walk Guarda's lanes from `--at 2807143,1184012`: white or ochre houses, sgraffito round the windows and over the ground
  storey, small windows deep in their splays, arched barn gates; no log walls; setts with no kerbs or sidewalks.
- Walk and drive a car along a lane and across its junctions: nothing to trip on where the kerbs were, no invisible step.
- Ardez (`--at 2810896,1184066`): the same; the main road below keeps its kerbs.
- `--no-engadin` brings back the chalets and kerbs (the before state).
- The oriels (PR #2544): about half the old houses have a bay over the door on the first floor; it sits flush on its wall
  (no gap, no wall showing through), and never collides with a balcony or a sign.

## Custom interiors (PR [#2487](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2487), [#2486](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2486))

With a layout file of your own (`/building`, or `tools/building.sh edit <egid> <e> <n>`):
- [ ] The local editor for a whole house: draw, drag, undo, change floors, save, reload → the file in `assets/custom_interiors/` matches what was drawn
- [ ] On a server whose folder holds the file, two players enter the building → both see the same rooms, furniture and decor, and nobody walks through a wall
- [ ] An exported build with the file in its pack → the custom interior, not the generated one
- [ ] In VR and in the PS1 and Realistic styles, look at the decor (curtains, paintings, rugs, aquarium, plants) → no flicker, nothing floating or sunk into a wall

## Sing along, the corner cue, special moves (PR [#2512](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2512), [#2501](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2501))

In a window with a pad and in VR, at a show:

- [ ] Pick Sing on the emote wheel's first page, with the song on → the microphone comes to the mouth, the body dances to the music, the lips sing the CD's line, the mic lowers between phrases
- [ ] In VR the same wheel starts it → the microphone in the right hand looks right from the eye (not through the face), no mirror
- [ ] Third person, camera behind the singer → the face mirror is up with the microphone in it; swing the camera round the front → it goes (no flicker)
- [ ] Jump on the beat twice → a soft glow in the top right corner pulses with the beat, gold or green; stop → gone within about 2 s; first jump alone shows nothing; with Reduce motion it does not pulse
- [ ] Pad: the beat-jump feel with the corner cue only (no ring) is judgeable
- [ ] Beat your best combo from x8 → a spin jump, star jump, knee slide or a break move on the next bar with sparkles, then back to what you were doing, combo kept; another player sees it
- [ ] A touch screen: the mirror and the microphone arm do not hide the on-screen buttons

## Concerts: the stage guest, the singer's cameras and key light ([#2501](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2501), part C)

At a concert, a song that is mostly sung, in Cartoon and in PS1:
- [ ] Watch the program camera (the screens) through a sung verse and a chorus → many shots on the singer (face, bust, full figure), never the same shot twice in a row, cuts on bars; an instrumental part goes wide again.
- [ ] The singer's face is readable on the screens (eyes, mouth) while they sing, the LED wall is not washed out.
- [ ] Walk onto the deck during a sung part and hold the Sing emote → over a few seconds a follow spot finds you, some (not all) cameras frame you alone or with the lead; step off or stop singing and it lets go gradually, no flicker when you do a special move.
- [ ] The lead singer turns to you: eyes first, then the head, then the body, with now and then a look back at the crowd; no twisted neck. Check it from the other side of the deck and from a second player's window: the same shots, same turn.
- [ ] Two players singing on the deck at once → the spot and cameras do not jump between them every second.

## Story dialogue and babble voices (PR [#2565](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2565), [#2564](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2564))

In a window, Cartoon, `--date 2027-07-15 --occasion none`, the test chain (`--world fixture --chunks fixture:flat --story-test`):
- [ ] By ear: the sound player (`--sounds`), "Story voices" → each person sounds like their age and character, none is annoying over ten lines, no clicks; two people are told apart with the eyes shut
- [ ] Walk to Edith → the voice comes from her, the jaw moves with it, the pace of the letters is comfortable to read
- [ ] Pad: Y and A go on, the D-pad moves between the answers, A answers, B twice skips; the first answer is never picked by a press meant for the line
- [ ] VR: the panel is readable and not in the speaker's face; closing a hand goes on, the laser answers; no accidental skipping while gesturing
- [ ] A touch screen (phone upright and lying): the panel fits, tap goes on, answers are easy to hit, the on-screen sticks do not lie over it
- [ ] Two players in a party: the friend reads the same lines and "Lea decides", keeps walking freely, sees the answer; the panel is not in the way while driving

## Street ground from OSM surface (PR [#2576](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2576), [#2282](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2282))

Needs road tiles rewritten with the v10 overlay. D: has none yet; Saillon and Hermance are on E:
(`--chunks E:/UnitSportSwitzerland/scratch/s4/2282/chunks`). In a window, Cartoon, `--date 2027-07-15 --occasion none`:
- [ ] Walk Saillon's bourg (`--at 2580430,1113400`) → its lanes are setts from end to end, junctions included, with no asphalt cap between two sett lanes
- [ ] Hermance's pedestrian streets (`--at 2507795,1128660`) → paving stones; the asphalt streets around them stay asphalt
- [ ] Compare with `--no-osm-surface` at the same spots → only the ground differs

## London's two-way left-turn lanes (PR [#2520](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2520), [#2516](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2516))

In a window, Cartoon, `--date 2027-07-15 --time 13`, the test region's Ontario zone (World: Traffic lights region, `--at 2913500,1327400`) and London after a rebuild (Oxford St W at 42.983151,-81.294945):
- [ ] Walk or drive along the stroad → a flat centre lane with a solid yellow line on the through lanes' side and a broken yellow one on its own side, each edge; pairs of left arrows pointing opposite ways
- [ ] Drive toward the lights in it → it becomes the left-turn pocket with no hatched lead-in and no jog in the kerbs; a left arrow in the pocket
- [ ] Watch traffic at ON-J34 with `--traffic 150` → cars turning left wait in the pocket and turn; nobody drives through along the centre lane mid-block

## The airport playtest at Geneva ([#3137](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3137), PR [#3138](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3138))

A guided walk through the airport, one question at a time, mouse and keyboard, alone. It needs the test leaves with Geneva's airport (the launcher names them); the published Switzerland has none yet (`docs/notes/general/playtest.md`, "The airport set"). The airport lines a person alone can judge moved into it; what is left is in the next section.
- [ ] `tools/playtest.sh airport short`, about 15 minutes: road signs, car park, check-in, security, the way to the gate, boarding, arrival → every `airport1-*` scenario has a verdict in `tests/playtests/`; send Claude the session's `report.md`
- [ ] `tools/playtest.sh airport long`, in as many sittings as you like (`airport long retest` goes on with what is due): the footbridge, a rental car, the guard, the French sector, lifts and the cabin, the bus, the bridge, a take-off, the ramp, the runway, the fire engines, the tower, a cockpit, the night, the winter → the same for `airport2-*`

## Airports: with a pad, a headset, a second player, or elsewhere than Geneva

What the playtest above leaves out, one line for each thing (from PRs [#2591](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2591), [#2616](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2616), [#2617](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2617), [#2618](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2618), [#2627](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2627), [#2634](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2634), [#2638](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2638), [#2646](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2646), [#2647](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2647), [#2667](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2667), [#2936](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2936), [#2942](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2942), [#2972](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2972), [#2973](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2973), [#2981](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2981), [#3001](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3001), [#3011](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3011), [#3012](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3012), [#3013](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3013)). The test airport is `--world fixture --chunks fixture:airport --frame earth --airtraffic 1 --date 2027-07-15 --time 13.25`; Geneva starts with `tools/playtest.sh airport`.

With a pad:
- [ ] The desk (ticket, check in, another seat, bag), the phone's Flights page and the rental counter → every control is reached, the focus never gets lost, B closes
- [ ] X aboard once the doors are shut, then the stick and A → the question opens on "Stay aboard", both answers work, the prompt names the pad's buttons
- [ ] The radio: hold Back, Radio, D-pad and A → the frequency changes, B leaves

In a headset:
- [ ] The same desk, phone and rental counter with the laser → every button is reached; the boarding pass and the car key lie between the fingers, the pass readable
- [ ] Seated aboard, reach out and grip, or the phone's Flights page → the question on the panel; the jump, the taxi turns and the take-off are no discomfort, hands stay on the seat
- [ ] Escalator, travelator, lift, the cabin between buildings, a jet bridge that leaves, the apron bus (by stick and on your own feet) → comfortable, the floor stays under the feet, no jolt as one sets off
- [ ] Boards, signs, a fingerpost from 5 m, the caption of an announcement, the words over the follow-me car → readable at the distance you would stop at, no shimmer
- [ ] At night on the airfield → the points of light are the same size in both eyes and do not swim when the head turns; taxiway signs are read at about 60 m
- [ ] Stand next to somebody with a case or a trolley → the hands hold the handle, the size is right; walk into a parked and a passing ramp vehicle → solid, you are not thrown
- [ ] The radio by the quick menu in the tower and in a cockpit, and the poke right of the flap lever in an airliner → reachable, not pressed by accident

One player on a server, over real ground (it passes on the test airport only; the playtest runs offline, where nobody keeps the flight). In Git Bash, `G="--frame earth --leaves E:/UnitSportSwitzerland/scratch/2606/geneva --chunks test_output/playtest/airport-nochunks --globe D:/UnitSportSwitzerland/cube_global --date 2027-07-15 --time 11 --occasion none --airtraffic 1"`, then `<godot> --headless --path . -- --server --admin-password test $G` and `<godot> --path . -- --connect 127.0.0.1 $G --at 46.2352,6.1075`:
- [ ] Buy a ticket, board, sit until the aircraft is off the ground, leave the game, wait 10 s or more, join again as the same player → the curtain stays shut while the world loads, never open sky, never a fall. That map has no second airport: you stand on open ground at the destination, or, where no ground comes, back at the airport you left; no sleeping figure of you stays behind. (On a map with the destination's airport: 2.5 m inside a gate, or outside on the ground if the building is not solid after 75 s)
- [ ] The same, but leave the game while the aircraft still taxies → you come back in the street of the airport you were leaving from

Two players on a server:
- [ ] One flight → two seats, side by side if both take "Another seat" often enough
- [ ] One lift, one cabin, one bus (one player with a slow connection) → doors, cabin and bodies move together, each stands still for the other, nobody is left behind; seen from the hall, the doors do not shut on anybody badly
- [ ] One jet bridge (`--at 46.2352,6.1075 --date 2027-07-15 --time 10.95`, Terminal 1, gate A2, an arrival at 11:11 local), one inside as it leaves, one on the apron → both see it at the same place, the walker inside it
- [ ] One stand → the same vehicles at the same jobs

At Zurich, once a map with its airport is at hand:
- [ ] Follow only the signs from the street past Terminal 2's security to a gate E by the cabin, and the row of cabins at Dock A → no moment where you do not know where to go, every board is read whole
- [ ] The people in the cabin half way, and in the Airside Center's shops → how much it shows that those in the cabin are other people from there on; some go back to the cabin
- [ ] Terminal 1's fifth cabin, to the small hall with four shops ([#3338](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3338)) → it takes you there and back; on a summer morning a handful of passengers are in it, neither empty nor crowded
- [ ] The ramp on its sloping apron (Geneva's south too) → wheels on the ground, nothing floating

At London (YXU), once a map with its airport is at hand:
- [ ] Drive in by the airport's signs, then by the green **P** boards, and walk in by the white lines and the fingerposts → you end where they say, each sign read in time

Longer or rarer than a playtest step:
- [ ] Drive the lane to Geneva Terminal 1's kerb → the car fits past the building's corner (wait for [#3119](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3119), which carries the street over the lane)
- [ ] Go through security with a rifle and a sword, then out by the arrivals door → both back in the street; rent a car at one airport and give it back at another
- [ ] Miss the last bus → it is said, with the stand and the distance, and you can still walk there; stay in a bus until it is back in its park → it opens its doors there
- [ ] Stay on a taxiway for five minutes with a car across it (#2916) → after two and a half minutes the aircraft swings round on the pavement or stays put, the ones behind take other taxiways; the swing looks like steering, not sliding. Step out right before a nose → tumbled aside ("WATCH OUT!"), your health stays
- [ ] A walk up the stairs into an A320, an Embraer 175 and a 737-800, down the aisle and out by the rear door → no step or gap at the sills, the flight deck's door stays shut
- [ ] A small aircraft behind the follow-me car, seen from its side → a sensible distance, no jump as it is let go
- [ ] Drive a car across a loader's way, into a road sign's post and a fingerpost → the loader stops short, the posts stop the car
- [ ] The windsock with the wind the gliders feel; a floodlight mast → solid
- [ ] At real size (PR [#2667](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2667)): fly or drive to Geneva from more than 40 km away, by day, on a PC with nothing else to do → no hitch as its aircraft appear (about 30 km off) nor at the first ones close by; behind the loading screen 1 to 3 frames took 8 to 32 ms, on the way in it was never measured

## Every door reaches its street (#2570, PR #2575)

- [ ] Saillon or Chamoson on foot: walk up and down a door's stone steps → smooth, no snag on a tread, no floating above the path; then drive a car over a forecourt and a path → no bump
- [ ] In multiplayer, a second player walks up the same door steps → same height on both screens (the steps collide on the server too)


## Doors along town ground floors (PR [#2582](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2582), [#2573](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2573))

On foot in Carouge (`--at 2499851,1115696`), Geneva's old town, Lausanne Flon and Nyon's Grand-Rue, summer daytime:
- [ ] Walk a street of blocks → a shop door or front at least every 15 m or so on both sides; no door that stands in the air, on a step, or half in a neighbour's wall
- [ ] Open a few of the new doors: a shop's side door on a side street, a back door of a shop running through to the back street → each opens into that shop's sales floor (the same shop as its front), none into a flat, a stairwell or a wall
- [ ] A shop on a low storey (2.7-2.9 m, Carouge) → its glass front with the fascia under the first floor's windows, nothing overlapping them
- [ ] A restaurant or café in a block → only its own front door; its WCs and kitchen still reachable inside

## Story cutscenes (PR [#2623](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2623), [#2622](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2622))

In a window, Cartoon, `--date 2027-07-15 --time 13 --occasion none`, the test chain (`--world fixture --chunks fixture:flat --story-test`): play Arrival to B (the talk with Edith, then the marker).
- [ ] The cutscene → the fades, the cuts and the voices feel right; nothing of the HUD is seen; at its end the view is the player's again without a jump
- [ ] Hold E, then hold Y on a pad, then Esc twice, B twice → each skips; nothing is mounted, talked to or jumped after it
- [ ] Arrive at B driving fast, on a horse, falling → the body stands (drives, falls) on from where it was, unhurt
- [ ] On a phone: the Skip button twice → it skips
- [ ] In VR: the cutscene is a framed picture in front, the world stays where it was and the head is free; its subtitles are readable; hold the left Y → it skips
- [ ] Two players in one party → it starts together; one skips, the other sees it through, then the mission goes on for both

## Rephotography (PR [#2640](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2640), [#2639](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2639))

In a window, Cartoon, `--date 2027-07-15 --time 13 --occasion none`, the test chain (`--world fixture --chunks fixture:flat --story-test`), Night walk to its last step, then the phone's camera app:
- [ ] Find the stand by the ghost alone, mouse and keyboard → warmer and clearer reads as "closer" without being told; the marks and the arrow say which way to turn and zoom
- [ ] The same on a pad → lining up with the stick is easy enough, LT holds the old photo up, the rumble and the chime come with the golden frame
- [ ] Shoot → then and now plays; D-pad moves the line, A flips, B goes back; later the photo's "Then and now" in the album opens it again
- [ ] With the mouse: press on the then/now picture and drag right, then left → the line follows and the page stays open (no check covers mouse or touch)
- [ ] On a phone: the "Old photo" button; a finger dragged right, then left on the picture moves the line and the page stays open
- [ ] In VR: the ghost sits on the phone's glass and lines up while aiming the phone by hand; the "Old photo" button by fingertip; the reveal is readable at arm's length
- [ ] The Bettmerhorn's old photo and the view of today → the lost ice hits you

## Server request checks (PR [#2685](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2685), [#2677](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2677))

Two players over the internet (a real ping, not loopback) on the dedicated server, neither an admin. Afterwards its log must hold no `may not take`, `may not spawn`, `may not pick up`, `[drop] refused` or `crossing of … refused` for them:
- [ ] Run up to a parked car and get in without stopping, drive, get out, ten times; the same with a trailer hitched on the road → never refused, the vehicle is never lost
- [ ] Drive with a passenger, give them the wheel, get out while rolling, quit the game at the wheel → the passenger goes on with it
- [ ] Drop things and pick them up at a run, and aboard a moving steamer; drive a car into a garage; run in and out of a house → all go through

## Blocks of houses outside towns (PR [#2692](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2692), [#2672](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2672))

Flat (`--frame flat --globe off --chunks D:/UnitSportSwitzerland/terrain_chunks --at 2504080,1130191`), Cartoon, `--date 2027-07-15 --time 11 --occasion none`:
- [ ] Walk Coppet's Grand-Rue → both sides have windows and doors; a door of the long block opens onto a hall or flats, not into a solid wall
- [ ] A second client on a server → the same doors and storeys on the block, the same door opens for both
- [ ] On earth, once the leaves are rebuilt with #2672 (`--frame earth --leaves <rebuilt>`) → the same as flat
- [ ] Gy, Hermance or a farm hamlet → barns and sheds along the road stay plain board or stone, without house windows

## Realistic bicycles and motorbikes (PR [#2866](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2866), [#2864](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2864))

- [ ] Realistic+, ride the road bike → the feet stay on the pedals while the cranks turn, the hands on the hoods, the front wheel turns under the bars
- [ ] Ride a sport bike, an adventure bike and the scooter in first and third person → hands on the grips, feet on the pegs or boards, the screen does not hide the road
- [ ] Change the style in the settings while riding (Cartoon → Realistic+ → Cartoon) → the bike changes at once, rider and bike stay together
- [ ] Two players: the other one's bike and motorbike look the same, wheels and bars move

## Traffic in the game's own cars and bikes (PR [#2802](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2802), [#2746](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2746))

- [ ] Stand beside a busy road in Cartoon and follow cars from 300 m until they pass → no visible change of shape or colour on the way (25, 90 and 190 m), a driver behind the glass by the time you can see one
- [ ] The same through binoculars or a zoom → still no jump, lamps there
- [ ] The same at night → far lamps, brake lamps and indicators shine; at dusk the furthest cars' lamps come on without a pop
- [ ] Switch Cartoon → Realistic− → Cartoon beside the road → near cars, their wheels, drivers and cyclists all change over
- [ ] Two clients beside one road on a server → the same cars in the same colours, the same indicators
- [ ] Together with #310, #309 and #2866 in Realistic− → traffic has the realistic bodies, people and bikes
- [ ] A film recorded beside a road → near cars keep their wheels (they do not turn in a film)

## Client systems on the Earth world's ground (PR [#2684](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/2684), [#2670](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2670))

On the default Earth world with real leaves (none of this was looked at or listened to in a running game):
- [ ] Ride a bike into a trunk in a wood near Riddes, alone and on a server → the trunk stops the rider at the bark, nothing invisible stops them before it
- [ ] Walk from a village into a wood, then along a stream and under a tunnel or bridge → birds, wind and water follow the place, the echo comes and goes
- [ ] Pass a building site by day → its machines are heard from where they stand
- [ ] Walk a shopping street with a bank, and drive past an IKEA → shop fronts, bank signs and the pylon stand on their buildings, not floating or sunk
- [ ] A festival with fireworks, the Böögg (`--festival` with its date) and the horn game → they stand on the ground at the right spot
- [ ] Open the movie studio, move a camera low over a slope, then export a short clip → the camera keeps above the ground, in the clip too
- [ ] Glide with thermals and ride a cable car → thermal cues over the slopes, cables and masts at the stations

## Winter and birds at an airport ([#3006](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3006))

At Geneva or Zurich; `/weather fall 60` brings the snow at once, in summer too, `--airfieldoften` the birds. The ploughs and the de-icers are steps of `tools/playtest.sh airport long`.
- [ ] Stand beside the runway among birds when the white bird control car stops there → three crackers, not too loud near or far, the birds fly off, none dies
- [ ] The same date without snow or frost → no de-icers, the ploughs stay in their row
- [ ] Ask to land in a small aircraft while the ploughs are out → told to go on and wait, cleared once they are gone

## Street furniture off the final carriageway (PR [#3014](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3014), [#3009](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3009))

London's leaves built with the branch (`--frame earth --leaves <store> --at <lat,lon>`), daytime:
- [ ] Wait at the moved stops at 42.98844, −81.243492 and 42.977331, −81.251414 until walkers come → they stand on the sidewalk beside the totem, none on the road (no walker came in three launches)
- [ ] Drive the curb lane past a turn pocket, a bus bay and a stop on Dundas or Wellington → no sign, light, pole or totem to swerve round; the ONE WAY plates at ramp ends stand by the road, not in it
- [ ] Look at a moved STOP HERE ON RED (42.9405, −81.2578) from the stop line → it still reads for the lane it belongs to

## Tracked singer with a hand microphone (#3058)

- [ ] `python tools/video-track.py <link of a live song sung with a hand microphone> --song <ogg> -o x.motion` → the report says "microphone: in the hand", the right hand, and when they change hands
- [ ] The same for videos with a headset, a microphone on a stand, and playback with nothing → "microphone: none in the hand"
- [ ] Watch the tracked singer with that track from the front rows → fingers on the microphone, head at the lips while they sing, nothing through the face or chest; a change of hands reads as a hand-over, both arms still follow the video

## The director and the crowd (#3058)

- [ ] Watch a whole sung song, an instrumental one and a DJ night on the screens (`--concert 5`, `--concert 11`) → the crowd is on only when something happens there (a drop, the singer playing to them), never two such cuts running, and it does not feel missing
- [ ] The drone and the far stand's wide in that program → they read as shots of the show, not as pictures of the crowd

## Corner stairs (PR [#3111](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3111), [#3109](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3109))

- [ ] Hammer: build Corner left and Corner right, walk and sprint up and down both → no catch at the joints, the turn feels right, "left" turns left
- [ ] The same from a raised floor, at its edge and on it → they start at the floor's level
- [ ] Aim one in a tight spot and turn it with the wheel → the ghost and its bent arrow tell where it goes before building
- [ ] On a gamepad and in VR → both kinds can be picked on the 10-sector wheel and read

## Fences on banks (#3094)

- [ ] Walk along a village or suburb street with banks beside it (Renens at LV95 2535188,1154775; a vineyard village above Lake Geneva) → fences and walls step down a bank in short pieces, each with its posts in the ground; none floats over a crest or sticks out of a bank, and no long gap looks odd where a piece was left out

## Concert frame rate, camera feeds and the frame cap ([#3115](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3115))

- [ ] Walk and drive in meadows and on steep ground in Cartoon → the plainer ground (no grain by the vertex) is acceptable, nothing pops or cracks as you approach
- [ ] `/concert view on` through a song, and an open-air concert → the ground's missing shadow is not noticed on any camera; the program and the LED screens move smoothly
- [ ] `/concert record` a minute of a song with nothing else running → the MP4 is smooth and the sound is on the picture
- [ ] Play, click on another window, click back → 30 fps while it is behind (`--bgfps 0`: no cap), the full rate at once after; not capped while recording a concert

## Concert desk: tracking a song ([#3126](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3126))

At a concert, a song of the set opened, then Tracking.

- [ ] With the real tracker installed: paste two YouTube links of the song, Start tracking → the percent, step and bar move, the row in the set says the same, then Tracked with Used / Not used for each, and the picture plays
- [ ] Stop a running job, and track a link that fails → Stopped / Failed with a readable reason, the song keeps its old performance
- [ ] On a server with a second player at the desk: they see the same status; a player who does not run the show cannot remove or replace
- [ ] A song that is not playing: play and pause, click and drag on the timeline → the picture follows, nothing changes on the stage and nothing is heard
- [ ] Pad only: every button, video row and the timeline (left / right) reachable, B goes back with the focus on Tracking
- [ ] Phone (or `--mobile`) and VR: the page is readable, the timeline easy to hit, Paste works without typing

## Song badges on the radio list ([#3126](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3126))

- [ ] On a server with read and tracked songs, open the radio panel on the desktop, a phone and in VR, and hover a row → the lyrics, dance and lips icons are told apart at a glance, crossed out ones too, and the tooltip says the same

## Radio side panel ([#3126](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3126))

- [ ] On a phone (and `--mobile`), open a radio → the panel is inside the safe area, the whole of it scrolls if it is too short, every button is easy to hit, the list scrolls with a finger
- [ ] On a pad: open a radio → focus on Play / Stop; D-pad reaches every control and row and back, Y goes to the search, B closes, also with + Song open
- [ ] In VR: open a radio → the panel is readable and every button and row can be pointed at
- [ ] In a car, at the wheel and riding along, with a station and a song → check what the panel hides (speed, map) while you drive; a passenger sees "Only the driver changes the music." and can still add a song

## Terminals: gates a storey over the apron ([#3177](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3177), PR [#3185](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3185))

At Zurich, a flight at stand A04 or E51, whose gate has no bridge (all of Geneva's have one since #3346):
- [ ] Go through the gate and down the covered stairs to the apron, then back up → the door opens by itself, no step snags, the stairs feel wide enough, and the way to the aircraft is clear
- [ ] The same in a headset → the stairs are comfortable going down, nothing clips the view
- [ ] Look from the gate's window at the apron → it reads as one floor up, and the bridge beside it leaves almost level

## Flats: WC and bathroom sizes, floors at the window rows ([#3128](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3128), PR [#3132](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3132))

- [ ] Walk through a few flats of a block in town, into the WC, the bathroom and the box room → they feel the size of real ones, the short niche of the hall in front of some of them reads as a hall, and nothing blocks a door
- [ ] Look at a tall flat-roofed block from the street, then go up to its top floor → as many floors inside as rows of windows outside, and the top row is not cut by the roof

## Airports: more aircraft to board ([#3275](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3275))

- [ ] Board an A321, an A220 and an Embraer 195 by the bridge and by stairs, find the seat on the pass, sit, look out of the window: does each feel its size, is the A220's aisle beside the middle right?
- [ ] At Zurich with many aircraft about: does the frame rate stay as before while walking along the gates?
- [ ] Walk down a cabin at noon and at night, with a pass in hand ([#3344](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3344)): are the seats and the row numbers easy to read, is the light strip pleasant, not glaring?

## Airports: what the passenger is told and shown ([#3231](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3231))

- [ ] At a check-in desk choose a flight far down the list, with mouse wheel, arrow keys and pad: does the list follow, is it still easy to read?
- [ ] Park a car, walk away, open the map (also the phone's): the car sign is there; click it and press Track: the compass leads back. Is the sign clear at a glance?
- [ ] Land at an airport with a car rental and follow the signs from customs to it
- [ ] With a ticket for a flight that gets late: the new time comes as one message, and reading the pass shows both times
- [ ] Not proven by a check: drop a bag at the desk, fly as a passenger to a place without an airport on the map, and get out there → the bag is back at once, not after up to 90 s

## Airport vehicles one can drive ([#3163](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3163), PR [#3168](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3168))

- [ ] At Geneva, find the four spare vehicles by the fire station, get into each and drive → each feels its size: the tender heavy but quick, the tractor slow and nimble, the car a car
- [ ] In the crash tender hold N (pad: X) and look around, then at a wreck → the water follows the look, sounds right near and far, and the wreck goes out after some seconds
- [ ] In the plough press N (pad: X) while driving → the blade goes down and up; it is seen from the seat
- [ ] In VR: grip the stick right of the tender's seat and pull it back → it sprays where you look; poke the plough's dash button → the blade moves; both are within reach

## Realistic textures as a one-time download ([#3299](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3299), PR [#3303](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3303))

With an exported build, after the first release that has the `realistic-pack` release:
- [ ] Pick Realistic- in Settings with mouse, keys and a pad: the question says the size, the progress moves, Cancel and Esc / B keep the old style, and after the download the ground, streets and houses have their textures
- [ ] Offline: the failure message offers to try again, and the game stays playable
- [ ] Start with a realistic style saved and no pack, on a version whose "What's new" notes show: both dialogs come, one after the other
- [ ] In VR: the question and the progress are readable on the panel and answered with the pointer and the pad
- [ ] On a Mac (Intel and Apple Silicon): after the download Realistic has its textures (the pack is S3TC)
- [ ] On Linux: the download from GitHub works and mounts
- [ ] Windows, with a home trainer: Bluetooth still finds and drives it (the export no longer ships `Microsoft.WindowsDesktop.App`)

## Terrain scan with the smart binoculars ([#3292](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3292))

- [ ] On foot in the mountains, smart binoculars in hand, Use (mouse, then a real pad) → a ring runs out and marks appear; can each shape be told apart while walking, also without the colours?
- [ ] Walk to a red mark and a yellow one: does the ground behave as the mark said (slides you, slows you)?
- [ ] The sound: pleasant after ten pulses, not too loud next to a friend who scans?
- [ ] In a VR headset: scan, look around → the marks are comfortable, the ring is in both eyes, no frame drop on the Quest
- [ ] On a phone (mobile renderer): the ring shows and the frame rate holds
- [ ] On a real glacier with crevasses on: the violet strips are where the bridge then breaks

## Passport control, information desk, prayer room ([#3296](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3296), PR [#3297](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3297))

- [ ] At Zurich or Geneva with a ticket for a flight beyond the border, walk past a passport booth, then through an e-gate → the officer looks up and stamps, the gate beeps, both light green; does the stamp sound like one?
- [ ] At the information desk press E, then the same with a pad and in VR → the buttons are easy to go through, and following "to your left" really leads there
- [ ] Find the room for prayer (large terminals, past security) → it looks calm and respectful; one can sit on its seats

## Bank and shop layouts ([#3301](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3301), PR [#3304](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3304))

In a town with banks and mapped shops, in Cartoon, then PS1:
- [ ] Enter a large, a medium and a small bank → a counter hall, an advice bank, a village agency; each reads as a bank at a glance. Do the large halls feel used, not crowded?
- [ ] Enter shops of different kinds in one street (bakery, grocery, pharmacy, clothes, bicycles, hairdresser) → each is told by its furniture alone, and you walk from the door to the counter without getting stuck
- [ ] Hairdresser vs beauty salon, sport shop vs sport rental: each is told apart at a glance, also narrow units with many side windows look stocked
- [ ] Walk up to a staff door with a key lock and one with a card reader -> you can tell them apart at a glance, and the reader turns green while it opens
- [ ] Walk into a large bank hall -> a clear way from the door to the counter, advice desks in rows with screens, cash machines by the entrance; does it read as a bank and not as a furniture store, and can you pass between the desks?
- [ ] A shoe shop, a sport shop and a ski rental -> the shoe walls show shoes (they were plain dark blocks); in a large rental, walk between the rack rows and up to the counter
- [ ] A hairdresser -> every salon chair has its mirror in front of it, also in a narrow one, and you can still walk to the basins
- [ ] Hold the staff key and the staff card, first and third person -> pinched, not floating, not through the thumb
- [ ] Search a desk in the front room, take the staff key or card, look at it in the hand, then E at its door -> it opens, and locks again once shut
- [ ] Without the item: the dial on a key lock and the pads on a reader, with keyboard and with a gamepad -> both can be finished and leave the door unlocked
- [ ] From the staff side -> E / Y always opens the door
- [ ] In VR: grip a staff door or its reader carrying the key or card, and pick / hack one without it
- [ ] E (then the pad's use button) at a teller desk and at a cash machine → the deposit and withdraw screen opens, and the amounts are right after closing it
- [ ] In a larger building with a bank unit: its desk and its cash machine work the same, online too
- [ ] In VR: the desk and the cash machine can be reached and used, and the screen is readable

## Walk-in gondolas and cable cars ([#2341](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2341), PR [#3392](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3392))

- [ ] Fun world, the gondola beside the snow hill: walk into a cabin as it passes, stand, look round, walk about, walk out at the top, ride another down → no key asked for; is there time enough to get in and out without hurrying?
- [ ] The same in first person, with a pad and in VR → nothing shakes or slides under your feet, the view does not go through a wall
- [ ] Walk at a cabin with its doors shut, at its back, and stand in its way → it pushes you aside, never into the ground or through its wall
- [ ] Main story, "Ankunft", by the cable car at Betten → you find the way in by yourself without a prompt; the loudspeaker talks to you on the way up

## Driving on the apron without right ([#3264](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3264))

- [ ] At Geneva, drive your own car onto the apron by day → after some seconds the security car comes with its lights, tells you off and drives before you to the way out; it feels firm, never in your way
- [ ] Do not follow, then drive in again → it gives up the first time, knows you the second time and waits longer
- [ ] In the follow-me car drive about the apron, then onto a runway → nobody minds until the runway, there the tower calls you
- [ ] In VR, sit in a car while it speaks → the bubble over the car and the message can be read from the seat

## Lifts: control cabin, gates, boards, sounds ([#3383](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3383), PR [#3387](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3387))

- [ ] At a gondola or chairlift, step into the control cabin and open the panel with the keyboard, a pad and in VR → the buttons are quick to reach, and the lift slows, stops and closes smoothly
- [ ] The panel now stands at the left ([#3487](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3487)): use it in VR and with a gamepad → it reads well from the cabin, the lift stays in view beside it, and no button is out of reach
- [ ] Walk up to the pass gates, on foot and on skis → they open in time, with a beep, and nothing feels in the way
- [ ] Read the boards from where one decides to queue → clear at a glance, open or closed
- [ ] Listen at a station, under a pylon and beside a cable car as it leaves → each sounds like the real thing and none is too loud
- [ ] Settings > World: lift opening hours and wind on, then `/weather wind 90` → the lifts empty, stop and say why

## Every mapped jet bridge ([#3346](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3346), PR [#3347](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3347))

Needs airport data made after this change (`--airport-sites` over the region):
- [ ] At Geneva, look along Terminal 1 and round both satellites → every aircraft at a bridge stands where a real one would, the bridge meets its front left door, and no wing is near the next aircraft or bridge
- [ ] Board a flight from a satellite → the walk through its long bridge is not steep, and one steps into the cabin without a snag

## Chairlifts and drag lifts that pick you up ([#3383](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3383), PR [#3390](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3390))

- [ ] With a real gamepad on foot: stand on a chairlift's loading line and press nothing, then ask with the interact button at the gates → both get you a seat; at the top you are set down and can walk on at once
- [ ] In VR, on skis: ask by gripping at the gates, ride a chair, then a T-bar → the seat comes under you without a jolt, the bar and the station pass at a comfortable distance, sliding off at the top does not make you sick
- [ ] With a friend, one on skis and one on foot, on one T-bar → you stand side by side, and your hands on the stem do not cross
- [ ] On a snowboard: a chair and a drag lift → the board hangs across the chair, and stays under both feet on the snow

## One cover for a bank ([#3166](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3166), PR [#3175](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3175))

- [ ] Walk the sloping streets of Renens and Lausanne and along Onex's banks → a bank beside a street is grass, not stripes or triangles of paving and grass; every door still has paving before it
- [ ] At a car park on a slope → its way in from the road is still paved

## People at the ski lifts ([#3383](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3383), PR [#3489](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3489))

- [ ] Stand 5 to 25 m from the queue of a busy four-seat chairlift and watch it move up, at 60 and at 30 frames a second → the walk is smooth, no figure stutters or slides, also as you walk towards it
- [ ] Queue among them, on foot and in VR → they step aside, nobody stands in you, and there is a free seat before long

## Roof eaves and corners ([#3484](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3484), PR [#3485](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3485))

- [ ] In Bettmeralp (2648137,1137813), Cartoon style, look up at a few chalets' roofs and then down on one → no dark triangle sticks out at a corner, the eaves are as wide as before, and the tile or shingle courses run straight across each roof face and along the eave

## The lawn edge ([#3454](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3454), PR [#3455](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3455))

- [ ] Walk past a lawn beside a sidewalk or square in Renens or Lausanne → the paving stays grey up to the grass, no green fringe on the paving, the line about a step wide; walk away from it → no shimmer
- [ ] Cross a leaf's edge where paving meets grass (from above) → no colour step along the leaf's edge

## A tower no longer hangs over Meyrin ([#3465](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3465), PR [#3517](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3517))

- [ ] In Meyrin, walk up to the 7-storey block at 2498195,1119076 and look at it from the street → it stands on the ground with its doors at street level, and nothing hangs in the sky above Servette

## Overlapping junction caps on one surface ([#3408](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3408), PR [#3409](https://github.com/SuperQuentin/UnitSportSwitzerland/pull/3409))

On London's leaves built with this PR (`--frame earth`), with a car, at speed:
- [ ] Drive through Dundas at 43.002662,-81.182953 and the junction at 42.999312,-81.239938, both ways → no step, bump or seam where two junctions' surfaces meet; paint and crosswalks lie on the road
- [ ] The motorway junction at 42.942601,-81.133112 at full speed → no hump or tilt you feel through the wheel

## Likes on gadgets ([#3291](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3291))
- [ ] #3291: the thumbs-up sign over another player in VR, through binoculars and in the Realistic style.

With two players on one server, one leaves a zipline and a trampoline, the other uses them:
- [ ] Ride, bounce, then give a thumbs-up from the emote wheel ("Show" page) facing the gadget, with mouse/keyboard and with a pad -> the toast reads well, the name over the gadget is readable against snow and at night, and the thumbs-up looks like one from the front and the side
- [ ] In VR: open the wheel (hold R stick up), pick "Thumbs up" turned to the gadget -> it counts, the hand looks right seen from the eye, the label is comfortable to read
- [ ] Sit under a friend's camo net and by their campfire for a few seconds -> one like each, once a day

## Sky balloon ([#3293](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3293))

- [ ] Tie one to yourself and to a friend in the real world, in town and in the mountains: is the ride up smooth, the balloon and the sounds (filling, yank, pop) good?
- [ ] On a pad: RB ties it, A cuts the line, A again opens the parachute. In VR: trigger and jump, and is the view on the way up comfortable?
- [ ] With a friend over the internet: their body and balloon look right from the ground at several hundred metres
