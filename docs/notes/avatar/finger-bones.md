# Fingers that open and close

`FigureLook { Fingers = true }` gives a figure two bones in each finger and one in each thumb (18, after all its other bones), in
`HumanMeshBuilder.Fingers.cs`. `SkinnedFigure.SetFingers(left, right)` says how open each hand is from the next pose on: 0 a fist,
`RelaxedHand` (0.75) the hand every other figure has, 1 straight and spread. L is the rig's (x < 0, the person's own right).

- Bones only, no mesh is rebuilt. The mesh is built at `RelaxedHand`, so a figure with finger bones looks like one without until its hands move.
- **Bare hands and gloves only** (`CanBendFingers`): a grip, a paw, a fursuit, a pointing hand or a carried bag keep their own hand, and the flag does nothing.
- **Not in the realistic styles** (`realistic-people`): that hand is one skin on the hand bone, so it hangs as it was built. Cartoon and PS1 only.
- Off by default: 18 bones more for one figure is nothing, for a crowd it is not. Today only a concert's lead has it (`concert/tracked-performance`).
- Pictures: viewer, "Hands that open and close". Checks: `--concertmotioncheck` (fingertips to the wrist in a fist and open), `--skincheck`.
