# Sept Portes, part 1: "Elle s'appelle Mila" (#3121)

A 51 s vertical film (1080x1920, for social networks), the first part of a manhwa-style serial set in
French-speaking Switzerland. Everything the viewer reads or hears is **French**. Shots in
`src/Trailer/SevenGatesScript.cs`, pieces in `src/Trailer/SevenGates/`, the cast in
`src/Avatar/HumanMeshBuilder.SevenGates.cs`; filmed with `FILM=sevengates tools/trailer.sh`.

- **Story**: two hundred years ago the Devil was cheated of his price; seven Gates (Portes) open to collect. The
  Collectors (Huissiers) do not kill, they seize. Kai, a rescuer, once let go of his sister Mila's hand. The Ledger
  (Registre) lends him one blow; the price is a memory: her face. He pays, wins, and no longer knows who she is.
- **Song**: "Broken Music Box", generated with Suno by the owner (check that the plan's licence covers the publication), cut by hand
  to 51 s and kept outside the repository, `<main checkout>/test_output/trailer/sept_portes.mp3`. The bars are 1.5 s (160 BPM, bar *k* starts at
  `(k - 1) x 1.5` s); the song runs at about 167 BPM, so its parts are slowed to 0.958 without changing the pitch. Source times: 1.8 s
  the music box and the build (film 0-9 s), 51.7 s the drop (9-19.5), 24.1 s the music box alone (19.5-22.5), 188.4 s the blow (22.5-25.5), silence
  (bar 18), 160.5 s the riser and the final drop (27-42, the drop on the blade at 33), 179.0 s the music box (42-51). Deep hits are added at 0.4, 33 and 35 s.
- **Look**: Cartoon; the fixed sun at 18.4 h (a violet dusk), a red light from over the lake (`Glow`).
- **Stage**: Geneva's right bank, LV95 (2500707.7, 1118461.2), looking 137.3° at the Jet d'Eau (2501006, 1118138), 440 m
  off. The script counts in metres from there: +x right, −z to the lake, y above the ground (`W`). The kiosk just
  west of it blocks the view: do not move the stage back.
- **Ground**: the nationwide build (`CHUNKS`), the Geneva tiles.

The text is written for someone who has seen nothing else: whole sentences, who Mila is, what the monsters do, what the
sword costs. The first cut's clipped lines ("Ils saisissent", "Prends-le") were not understood.

| # | Bars | Shot | Text |
|---|---|---|---|
| 1 | 1–2 | the inked arm; the Gate tears open | J'écris le nom de ma sœur pour ne pas l'oublier. |
| 2 | 3–6 | the crowd films the Gate | Il y a 200 ans, mon village a trompé le Diable. / Ce soir, il revient se faire payer. |
| 3 | 7–10 | the Collectors land | Ses monstres enlèvent les gens. |
| 4 | 11–13 | Kai runs against the crowd | Il y a deux ans, ils ont pris ma sœur Mila… |
| 5 | 14 | the hands slip | …parce que j'ai lâché sa main. |
| 6 | 15–18 | Kai shields Noé, falls to a knee, his phone drops from his pocket; bar 18 frozen | |
| 7 | 19–21 | the Ledger's page | POUR UNE ÉPÉE, TU DOIS SACRIFIER TON SOUVENIR DU VISAGE DE MILA. |
| 8 | 22 | he accepts | J'accepte. |
| 9 | 23 | the blade | |
| 10 | 24–26 | the blow cuts the Collectors, the Jet and the Gate | Cette fois, je ne lâche pas ! |
| 11 | 27–28 | they burn like paper | |
| 12 | 29–31 | Noé gives Kai his phone back | « Monsieur, vous avez perdu votre téléphone ! » |
| 13 | 32–33 | the photo | C'est qui, cette fille ? |
| 14 | 34 | the arm is written; loops into shot 1 | |
