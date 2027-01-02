# The "to be tested by a human" list

`tests/TO-TEST-BY-HUMAN.md`: what a change could not verify by itself, kept where the owner finds it.

## Rule

- A PR that leaves something unverified adds lines to the list **in the same PR**, under a heading for its feature with the PR link. That covers:
  - a click no check drives;
  - a real pad or a headset;
  - a real-size region (the dev region, a first boot without caches);
  - a look or a feel to judge.
- Each line is `- [ ] what to do → what should happen`, with any launch flags needed to get there.
- The PR's "Not verified" section points at those lines rather than repeating them.
- When a line is tested: delete it. If it failed, open an issue and leave the line with the link until the fix lands.
- A heading with no lines left goes too.
- A check that should run again after every change is a playtest scenario (`general/playtest`), not a line here.

## Why

The owner asked for one place for these follow-ups (#1277, Oct 2026): until then they lived only in PR bodies and chat replies, and were lost once the PR merged.

## Going through it: `tools/human-review.sh` (#3572)

A local web page that shows one point at a time (Python 3 only; `GODOT` as for `tools/playtest.sh`).

```
tools/human-review.sh          # start the server (127.0.0.1) and open the page
tools/human-review.sh apply    # write the verdicts into the list
tools/human-review.sh report   # the failures: test_output/human-review/report.md
tools/human-review.sh list     # counts
```

- **Verdicts** (`P` pass, `F` fail with a note, `L` later, `X` no longer relevant, `U` undo, `?` every key) are saved at
  once in `test_output/human-review/verdicts.json`. The list does not change until **apply**: passed and obsolete points
  go (with the headings left empty, and into `history.jsonl`), failed ones stay with ` — FAILED date: note`. Commit it yourself.
- **Filters**: by what is needed (PC alone by default; pad, VR, phone, second player are guessed from the words), status,
  search. "Group by launch" puts the points of one launch together, so one game start covers many.
- **Launch** (`G`) builds once, then starts the game with the flags found in the point and its section; edit them first
  if needed. "Always add these flags" is for what this PC needs (`--chunks ...`). One game at a time.
- After failing points, tell Claude Code "read the human review report and fix it"; each failure also has a prefilled
  "Open issue" link.
- Write points so they work here: `what to do → what should happen`, launch flags in backticks (`--flag value`), and name
  the device ("pad", "in VR", "on a phone", "two players").
- Tests: `python tools/test_human_review.py`.
