# The Workshop: short explainers with Murmel (#3123)

A series of vertical shorts (1080x1920, about 45 s) that explain how something works, filmed in the game with the trailer
director. The host, the room, the cameras and the six beats never change; an episode brings its props, its board drawings and its lines.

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
and the shot is as long as that. Each sentence is one caption and one `SpokenLine`. `TimedLine.At("word")` is when a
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

The cut brings the sound to -16 LUFS with one plain gain (less where the true peak would pass -2 dBFS). An explainer
episode whose peaks would hold it under takes the full gain through a look-ahead limiter (`alimiter`, -2.5 dBFS) instead.

**Disclosure:** the model's licence (OpenRAIL-M) asks that machine-made speech is said to be so. The text of every post
that carries the film needs a short "AI voice" note; nothing is burnt into the picture.

## The six beats

| Seconds | Beat | Rule | Camera |
|---|---|---|---|
| 0-5 | Hook | a question the viewer wants answered | Close |
| 5-14 | Parts | name the pieces, four at most | Table |
| 14-23 | How it runs | follow the flow through the model | Table |
| 23-32 | The switch | change one thing and watch | Table, night light if it fits |
| 32-40 | One number | the single figure worth remembering | Board |
| 40-45 | Recap | one line to repeat, one question back | Wide |

- About 110 spoken words. Captions are burnt in; the subtitle files carry the other languages.
- The top 12 % and the bottom 22 % of the frame are the phone apps' own: nothing essential there.
- Every figure said or shown has a source, written in the episode's notes.
- Flow colours keep their meaning in every episode: amber solar, green stored, grey-blue grid.

## Films

- `FILM=workshop`: the host introduces the studio, the format's first test (15 s, one shot per camera, his voice):
  `FILM=workshop tools/trailer.sh stills` or `render` (1080x1920; needs no terrain).
- `FILM=solar`: episode 1, "How does a solar home work at night?" (about 36 s, six shots, `SolarScript.cs`, boards in
  `SolarBoards.cs`). `FILM=solar tools/trailer.sh voice`, then `render`. Its parts are the game objects of
  `src/World/Energy` (`docs/notes/world/solar-home.md`). Battery power reaches the lamp **through the inverter**; the
  grid line stays off until the battery is empty.

### Episode 1's lines

1. This house runs on sunshine. So how is the light still on at midnight?
2. Four parts. The panel makes power. The inverter turns it into the kind your plugs use. The battery keeps some. The meter counts.
3. At noon the roof makes more than the house needs. The house takes its share first. The rest fills the battery.
4. After sunset the roof stops. The battery takes over: lamp, fridge, TV. When it is empty, the grid steps in.
5. How big a battery? About half a day of use. For 6,000 kilowatt hours a year, that is around eight.
6. Noon power, night light. What should I open up next?

Beat 5: Swissolar's rule, yearly use / (2 x 365) (<https://www.swissolar.ch/de/wissen/solarenergie-kombiniert/batteriespeicher>).
