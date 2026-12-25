# Realistic people (#309): a sculpted body under the same bones and outfits

- **What**: in Realistic− and Realistic+ a figure's look is built from a sculpted body (MakeHuman's CC0 base mesh, `assets/ASSETS.md`)
  fitted offline to the standing rest rig, instead of the tubes and boxes. Same `SkinnedFigure`, same bones, same poses; Cartoon
  and PS1 keep today's mesh.
- **Why this and not a rigged glTF human**: an outfit is lengths along the body (`BodyLook`: spine 0-4, arm 0-2, leg 0-2) plus parts laid on
  `Torso.Surface`, `LimbBand` and `Head.Point`. Every vertex of the sculpted body carries those same parameters, so a sleeve, a hem or a boot's
  top is cut out of the body at the same place and pushed out as cloth: every garment, colour and finish works, and a new one needs nothing here.
  A finished human with its own clothes would show one outfit.
- **Hitboxes, seats, hand anchors** keep coming from the rig and today's mesh (`hitboxes-measured-never-typed`), never from this body.
- **Adults only**: a street child keeps today's figure. A body is never drawn without clothes: the default jersey, shorts and shoes are the floor.
