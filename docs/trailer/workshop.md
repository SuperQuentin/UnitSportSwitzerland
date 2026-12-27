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

Copy `src/Trailer/WorkshopScript.cs`. Each shot builds the set, `WorkshopSet.Build(night, table, onTable, board)`, takes its
camera keys from `WorkshopSet.Close`, `TableTop`, `BoardView` or `Wide` (`.Keys(length, push)`), and stands the host
(`Cast.InSet`) on `Mark`, `TableHost` or `BoardHost`, facing the camera (`Heading = 180`). `Cues` sets its face and emote
over time. `board` is any `Control` drawn at 1300x850; it is rendered again only when it redraws.
`Cast.Lines` gives the host's lips a caption's text and time (about 14 characters a second, ending before the caption leaves).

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

- `FILM=workshop`: the host introduces the studio, the format's first test (15 s, one shot per camera, silent):
  `FILM=workshop tools/trailer.sh stills` or `render` (1080x1920; needs no terrain).
- Next: episode 1, "How does a solar home work at night?". Its parts have to be made as game objects first: solar module, inverter,
  home battery, meter, charger, the cutaway house and its flow lines. Battery power reaches the lamp **through the inverter**; the
  grid line stays off until the battery is empty.

### Episode 1's lines

1. This house runs on sunshine. So how is the light still on at midnight?
2. Four parts. The panel makes power. The inverter turns it into the kind your plugs use. The battery keeps some. The meter counts.
3. At noon the roof makes more than the house needs. The house takes its share first. The rest fills the battery.
4. After sunset the roof stops. The battery takes over: lamp, fridge, TV. When it is empty, the grid steps in.
5. How big a battery? About half a day of use. For 6,000 kilowatt hours a year, that is around eight.
6. Noon power, night light. What should I open up next?

Beat 5: Swissolar's rule, yearly use / (2 x 365) (<https://www.swissolar.ch/de/wissen/solarenergie-kombiniert/batteriespeicher>).
