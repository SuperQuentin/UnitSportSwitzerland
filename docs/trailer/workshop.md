# The Workshop: short explainers with Murmel (#3123)

A series of vertical shorts (1080x1920, up to 70 s) that explain how something works, filmed in the game with the trailer
director. The host, the room and the rules of a scene never change; an episode brings its props, its board drawings and its lines.

## The host

**Murmel**, an alpine marmot: a fursuit with small ears, a blunt muzzle and two front teeth, round glasses, a scarf. Cute first
(huge eyes, small muzzle, plush body), curious, never a know-it-all. Talks to the lens, in short sentences.

## The room (`WorkshopSet`)

- **The mark**: the ring on the floor, where Murmel stands.
- **The table**: the thing itself, or a cutaway model of it.
- **The board**: one drawing at a time, five words at most.
- Two lights: day, and a blue night for a topic's switch.
- What stands on the table or the shelf is a game object. A thing the game lacks is added to the game first.

## Filming an episode

What the episodes share is `src/Trailer/Explainer.cs` (the host, the shot, the board, `SetDriver`); copy
`WorkshopScript.cs` for single shots, `SolarScript.cs` for an episode. Each shot builds the set, `WorkshopSet.Build(night, table, onTable, board)`, takes its
camera keys from `WorkshopSet.Close`, `TableTop`, `BoardView` or `Wide` (`.Keys(length, push)`), and stands the host
(`Cast.InSet`) on `Mark`, `TableHost` or `BoardHost`, facing the camera (`Heading = 180`). `Cues` sets its face and emote
over time. `board` is any `Control` drawn at 1300x850; it is rendered again only when it redraws.
`Cast.Lines` gives the host a caption's text and time. Those lines are what gets recorded, and what the lips are drawn from;
the seconds there (about 14 characters a second) only matter without a recording.

An episode places its events by its sentences. `SpeechTiming.Lay` puts them one after another (0.3 s before the first,
0.3 s between, at least 0.45 s after the last) with the recordings' lengths, or 14 characters a second without any,
and the shot is as long as that. Each sentence is one caption and one `SpokenLine`. A beat may be filmed in several views,
each a shot cut on a sentence (`SolarScript.cs`: the beat's clock goes on over the cut). `TimedLine.At("word")` is when a
word is said (inside its phrase's span of the recording, shared out by letters). The set's moving parts, flows and
board are a function of the film time, in a `SetDriver` node of the set that the director calls each frame.

## The voice

Murmel speaks with Supertonic 3, voice F2, as synthesised (speed 1.15, de-essed, no pitch change). Install the engine by
hand (a venv and the model under `~/.cache/supertonic/`; `VOICE_PYTHON` and `SUPERTONIC_MODEL` say otherwise), then:

    FILM=workshop tools/trailer.sh voice    # records the script's lines into <trailers>/workshop/voice/
    FILM=workshop tools/trailer.sh render   # lips on the recording's pauses, the voice in trailer.mp4

`voice` reads the script in takes of whole lines up to 300 characters (a short line on its own comes out rushed or with
words missing), tries six of each, keeps the one whose phrases best fit their letters and cuts it at the pauses into a
clip a line. When no take has a pause at every punctuation (a comma read through), it shares the pauses out to whole
lines by their pace, and such a line keeps one span; it fails if no line fits either. Changing any line records the
whole script again, and a render stops on a line with no recording. Listen to each new clip;
delete one (or `manifest.json`) and run `voice` for a new take. A clip longer than its shot is reported in `render.log`:
shorten the line, do not speed the voice up. Without any recording the film is silent, as before.

An episode's sound effects (`Shot.Sounds`: pop, ding, down, ping) are synthesised by the same tool into the voice's folder
(`sfx_*.wav`, about 12 dB under a line), copied beside their shot like a line's clip and mixed by the cut. `voice` first, or a
render stops on a missing one.

The cut brings the sound to -16 LUFS with one plain gain (less where the true peak would pass -2 dBFS). An explainer
episode whose peaks would hold it under takes the full gain through a look-ahead limiter (`alimiter`, -2.5 dBFS) instead.

**Disclosure:** the model's licence (OpenRAIL-M) asks that machine-made speech is said to be so. The text of every post
that carries the film needs a short "AI voice" note; nothing is burnt into the picture.

## The scenes

Up to 70 s, and **every scene gives a usable or surprising fact**, with its source. Hook first (a question about the
viewer's own money or home), one fact a scene after it, a recap and a question back at the end.

- Show the fact with things that move on the table or a number drawn large: the picture alone should tell it.
- Cut often (a view about 2 to 6 s); something moves in every 2 s; a thing arrives with a small overshoot.
- The host's gestures vary, and his hand stays in sight.
- About 150 spoken words. Captions are burnt in; the subtitle files carry the other languages.
- The top 12 % and the bottom 22 % of the frame are the phone apps' own: nothing essential there.
- Every figure said or shown has a source, written in the episode's notes.
- Flow colours keep their meaning in every episode: amber solar, green stored, grey-blue grid.

## Films

- `FILM=workshop`: the host introduces the studio, the format's first test (15 s, one shot per camera, his voice):
  `FILM=workshop tools/trailer.sh stills` or `render` (1080x1920; needs no terrain).
- `FILM=solar`: episode 1, "Solar panels, and you still pay for power?" (about 61 s, nine beats in 18 shots,
  `SolarScript.cs`, boards in `SolarBoards.cs`, what moves in `SolarProps.cs`). `FILM=solar tools/trailer.sh voice`, then
  `render`. Its parts are the game objects of `src/World/Energy` (`docs/notes/world/solar-home.md`) and the interiors'
  washing machine. The house shows no battery until beat 4 buys one (`SolarHouse.SetBattery`). **A sun cube is a tenth of a day's solar**: the same ten show 30 % becoming 70 %. Amber cubes are solar,
  green stored, dim ones gone to the grid; amber beads on the grid line run out while the surplus is sold. Battery power
  reaches the lamp **through the inverter**.

### Episode 1's lines

1. Solar panels on the roof, and you still pay for power? Here is why, and how to pay less.
2. The roof peaks at noon. You need power in the evening. So a typical home uses only about 30 percent of its own solar.
3. The rest goes to the grid, often for less than half the price you pay. Sell cheap, buy back dear.
4. A battery carries noon into the night. Now up to 70 percent stays at home.
5. No battery? Run the washing machine at noon. With the dishwasher, that is up to 30 percent of your power.
6. But in a power cut, a normal solar home goes dark too, even in full sun. Want backup? Ask for it before you buy.
7. And winter? October to March brings only about a quarter of the year's solar. So you keep the grid.
8. What size battery? Divide your yearly use by 730. 4,500 kilowatt hours makes about six. Ten to fifteen costs about 6,000 to 10,000 francs, installed.
9. Use it at noon, store it for night, ask for backup. Which one surprised you?

### Episode 1's sources

- Own use 30 %, up to 70 % with a 4 to 6 kWh battery (4,500 kWh household), washing machine and dishwasher up to 30 % of
  the household's electricity: EnergieSchweiz, "Solarstrom-Eigenverbrauch optimieren", sections 2.2 and 2.3
  (<https://techem.com/content/dam/techem-ch/documents/abrechnung/Solarstrom%20Eigenverbrauch%20optimieren_EnergieSchweiz_web.pdf.coredownload.inline.pdf>).
  15 to 30 % without a battery, by Swissolar's expert (Beobachter, 29 Nov 2023,
  <https://www.beobachter.ch/konsum/nachhaltigkeit/solarstrom-selbst-speichern-lohnt-sich-das-659316>).
- Buying 26.5 Rp./kWh: 2027 Swiss median, profile H4, ElCom figures reported by
  <https://ee-news.ch/a/elcom-2027-bringt-leicht-sinkende-strompreise>. Selling 4 to 10 Rp.: 2026 quarterly reference market
  prices 10.3 / 3.9 / 8.5 Rp. for Q1 to Q3
  (<https://www.regionalwerke.ch/privat-geschaeftskunden/angebot/strom/ruecklieferung-solarstrom>; some utilities pay more).
- Power cut: a conventional inverter switches off, some hybrid inverters can run on, full backup needs a battery
  (<https://www.swissolar.ch/de/wissen/anlagenbetrieb/solarstrom-bei-netzausfall>).
- Winter half-year 23 %, conventional roofs in the Mittelland: EnergieSchweiz, "Studie Winterstrom Schweiz" (25 Jan 2021),
  cited in <https://kreuzlingen.ch/datei-download/3471>.
- Battery size, yearly use / (2 x 365): <https://www.swissolar.ch/de/wissen/solarenergie-kombiniert/batteriespeicher>.
  6,000 to 10,000 CHF for 10 to 15 kWh **without backup function**: Swissolar fact sheet, July 2025
  (<https://www.swissolar.ch/02_markt-politik/faktenblatt/de_2025_faktenblatt_pv_schweiz_sws.pdf>).
