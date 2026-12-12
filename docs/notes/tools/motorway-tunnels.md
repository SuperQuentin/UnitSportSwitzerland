# Motorway tunnels after ASTRA (#2193)

What a Swiss Nationalstrassen tube looks like, the rules behind each piece, and what the game draws from
them (`src/Terrain/TunnelBoreBuilder.cs`; the portal in `TerrainMeshBuilder.AppendPortalWall`). Applies to
motorway, expressway and ramp bores (`TunnelBoreBuilder.IsNational`); other road and rail tunnels keep the
plain arch (`RoadMeshBuilder.BoreProfile`).

## Sources

ASTRA (OFROU, FEDRO) publishes its directives on astra.admin.ch (Betriebs- und Sicherheitsausrüstungen, Trassee).
The Fachhandbuch Tunnel/Geotechnik (FHB T/G, **ASTRA 24001**) is one zip of sheets ("Merkblätter"):
`astra_24001_fachhandbuchtunnelgeotechnikfhbtgzip.zip`. **ASTRA 74001** (2010) adopts EU directive 2004/54/EC
and allows no deviation for SOS niches, lay-bys, exits or safety signs (§5.5). Spacings left to **SIA 197/2**
and zone lengths left to **SN 640551** are paywalled: not read; where the game needs one, it says so below.

## Cross-section (`TubeProfile`)

| Rule | Value | Source |
|---|---|---|
| Roadway between kerbs, 2 lanes | 8.00 m (2 x 4.00 m) | FHB 24 001-10201 "Verkehrstechnischer Nutzraum", V2.08 2024, p.1-2, fig. 1 |
| Roadway between kerbs, 3 lanes | 11.25 m | same sheet, p.3 |
| Lane | 3.75 m (3.50 m overtaking lanes of 3-4 lane roadways) | ASTRA 11001 "Normalprofile", 2022 V4.00, p.17 |
| Breakdown lane | none in tunnels as a rule (3.20 m if there is one) | 11001 p.18; 10201 |
| Walkway (Bankett) | >= 1.00 m each side, raised, 2 % fall toward the road | 11001 p.19-20; 10201 |
| Kerb | 18 cm over the road; light cement-grey polymer concrete or stone; 150 mm wide | 10201; FHB 24 001-10402 "Bankette", 2023, p.2 fig. 1 |
| Clearance | 4.50 m (+0.30 m safety margin; drawn traffic space 5.20 m at the axis) | 11001 p.21; 10201 |
| Wall coating | RAL 9010 pure white or lighter, >= 4 m over the walkway; the first 150 m may differ; never orange or green (those mark SOS and exits) | FHB 24 001-10303, 2021 |
| Drainage | a slotted gutter is the walkway's road edge | FHB 24 001-10602, 2023, p.1 |
| Vault shape and radius | not in the directives read | - |

**In game**: the kerbs stand at the ribbon's edges (the network stage's carriageway width; at least 4 m a side
for a motorway, the ASTRA 8 m; at most the envelope less the walkway and 0.25 m). The Geneva A1 tubes carry a
10.5 m ribbon (two lanes and a shoulder), so their kerbs stand 5.25 m out and the walls 6.25 m: ASTRA's 8 m is the
least, not what each tube has. Walkways 1.00 m out to a near-vertical wall, coated white to 4.0 m over the
walkway, then a grey shotcrete vault to the class's crown (`RoadFormat.TunnelHeight`, 6.0 m: kept, the blend keeps
ground over it, and the carve built the mouths for it). The bore's envelope (`RoadTunnels.HalfWidth`, the
carve's width) is unchanged: the profile lies inside it, the portal face closes the rest.

## Lighting (`Lamps`, `GuideLights`)

| Rule | Value | Source |
|---|---|---|
| Interior lighting | whole roadway and the walls up to 2 m | ASTRA 13015 "Beleuchtungsanlagen", 2024 V1.14, p.20 |
| Entrance (adaptation) lighting | counter-beam | 13015 p.22 |
| Zone lengths and luminances | SN 640551-1/-2 (paywalled, not read) | - |
| Luminaire rows and spacing | not specified | - |
| LED guide lights | in the kerb, both sides, always on; 12.5 m apart in the adaptation zones and in tunnels under 300 m, 25 m in the interior; 4-6 white diodes, >= 4000 K | 13015 p.25, p.29; ASTRA 13010 §3.6 p.17 |
| Fire-emergency lights | every 50 m, ~0.5 m over the walkway, off in normal running | 13015 p.24 (not drawn: off) |

**In game**: no real lights. The bore's surfaces carry their own light (road shader style 9, the glow in UV2.y:
any road surface with a glow takes no sun or sky, only emission = colour x glow, a little more on facets facing up
or down, the same by day and night), brighter in the entrance zone. The styles draw no shadows, so without this the
sun lit the walls underground. The glow is the surface's brightness: about 0.85-0.9 for the walls, kerbs and
painted panels, 2.4 for the darker asphalt and its paint, more for lit signs and lamps. A headset's lite road (no
emission) keeps the scene's light, scaled by the glow. Luminaires
are emissive boxes in two rows at the springing of the vault, 6 m apart; the entrance zone (the first 150 m in
from a mouth where traffic enters, our choice in place of SN 640551's lengths) has a third, near-continuous
counter-beam row over the axis and the rows 2 m apart. Guide lights are white emissive studs on both kerbs at the
ASTRA spacing.

## Safety equipment (`Niches`, `Exits`, `Signs`)

| Rule | Value | Source |
|---|---|---|
| SOS niche | every 150 m, on the right in one-way tubes; a door with a window; door and a 1.0-1.5 m surround orange (RAL 2004) | ASTRA 13010 "Signalisation der Sicherheitseinrichtungen in Strassentunneln", 2011 V2.08, §3.2.1-3 p.10-11 |
| SOS niche size | 1.80 m wide, 2.10 m deep, 2.40 m clear | FHB 24 001-10703, 2025 |
| SOS signs | "Telefon" SSV 4.81 over "Feuerlöscher" SSV 4.92, white square on blue, lit from inside, at right angles to the road, lower edge 2.35 m over the walkway, 50 x 70 cm | 13010 p.11-12, §4.6 p.20 |
| Emergency exits | every 300 m (SIA 197/2, quoted); passages >= 1.50 x 2.20 m; EU maximum 500 m | FHB 24 001-10706, 2024, p.1; 2004/54/EC annex I 2.3.8 |
| Exit door | green RAL 6029 with a white and green surround 1.0-1.5 m; green lit triangular bars both sides, floor to ~2 m, ~30 cm out, three white strobes each; sign SSV 4.95 over the door | 13010 §3.3.4 p.15-16 |
| Exit-distance signs | SSV 4.94, afterglow white on green, both nearest exits and their distances, every 25 m, centre 0.80-1.20 m over the walkway | 13010 §3.3.2 p.14 |
| SOS niche vs exit | at least 3 m apart | 10703 |
| Lay-bys | 3.20 m wide, >= 30 m long; one-way spacing not found (EU: two-way tubes over 1.5 km) | FHB 24 001-10704, 2024 (not drawn) |

**In game**: niches on the travel direction's right every 150 m, exits on the left (toward the other tube of a
twin) every 300 m, half a spacing out of step so they never meet; distance signs on both walls every 25 m
(skipped within 4 m of a niche or an exit). The spacing runs from the piece's own start (a tile seam restarts it:
a piece does not know its neighbour's chainage).

## Over the lanes (`Gantries`, `JetFans`)

| Rule | Value | Source |
|---|---|---|
| Lane-signal gantries | 300 m apart on average, 600 m at most | ASTRA 85012, 2021, p.17 |
| Speed signs | about every 1000 m | 85012 p.8 (not drawn) |
| Ventilation | longitudinal with jet fans over the roadway where no smoke extraction; >= 100 m between fans, >= 80 m from a portal, >= 30 cm from the clearance profile and the ceiling | ASTRA 13001 "Lüftung der Strassentunnel", 2021 V3.01, §6.4.2 p.20, §3.3.2, annex IV.3 p.59-60 |
| Jet fan size | 0.8-1.5 m diameter | FHB 24 001-11002 |
| Geneva | Vernier and Confignon: twin tubes, 2 lanes each, longitudinal ventilation (renewed 2016-18), 12 new exits | OFROU presentation to residents, 7 Dec 2016 (a1-chantier-bernex.ofrou.ch) |

**In game**: a gantry every 300 m with one signal box per lane (green arrow down); a pair of 0.9 m jet fans every
250 m in a piece at least 400 m long, none within 80 m of a mouth (pairs are our choice: the directive does not
group them).

## Portal (`AppendPortalWall`)

FHB 24 001-10805 "Tunnelportalgestaltung" (2025 V3.00) is about crash protection (no head-on face, guard rails or
guide walls led into the portal, H2, the 100 m either side assessed together), not looks. **In game**: the face
rings the tube's own profile (so it meets the bore exactly), a 0.5 m concrete collar stands 1.2 m out of it,
and splayed wing walls step down along the approach cut. A guardrail reaching the mouth stops on the collar's front, 1.2 m out, at
full height with no terminal (ASTRA 11005 §5.2.2; `RoadRailing.PortalCollar`, #2197): change it with `CollarOut`.

## Checking it

- `TunnelBoreBuilderTests` (tier 0): ring, spacings, entrance zone, twin box, collision chamfer.
- Model viewer, `Terrain` / `Motorway tunnel`: entrance zone, niche, exit, signs, gantry, fans, covered cut.
- `--tunnelshots,<dir>` with `--frame flat --origin E,N --at E,N` on real tiles: finds the motorway bore mouth
  nearest `--at` (an unshared end not on a tile edge), chains the pieces behind it and saves `portal_drive`,
  `portal_wide`, `entrance`, `niche` (50 m in, right), `interior` (`--tunnelshotsin <m>`) and `outward`, each once the tiles
  round the eye have settled. Vernier's north-east mouth: `--at 2496215,1119090` (the south-west mouth's tile
  2494_1117 is outside the Geneva region). The Bachet covered cut (tile 2498_1114, lines about 3 m apart) shows
  the box profile.

## Not done (follow-ups)

Tunnel sign SSV 4.07 with name and length before the portal and the radio sign SSV 4.90 (the tiles carry no
tunnel names); lay-bys; speed signs; lighting by the hour; spinning fans.
