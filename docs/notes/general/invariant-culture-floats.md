# invariant culture floats

- French locale machine: never parse/format floats without InvariantCulture (preprocessor
  sets InvariantGlobalization).
- **An interpolation inside another is formatted first, by the PC's culture**: `FormattableString.Invariant($"{(x ? $"{at:R}" : "")}")` writes
  a comma on a French PC (#3139, the jet bridges' orders). Give the inner one its own `Invariant`.
- **A PC with a decimal point never shows such a fault** (#3148). Nothing forces a culture on the game, on its check scripts or on the main unit
  test project; only the tools and `MapCore.Tests` are invariant (`InvariantGlobalization`), and `GripCheck` and `GroundCheck` set it for themselves.
  "English (Switzerland)" has a decimal point. On Windows no environment variable changes it, so ask for the other language:
  - unit tests: `UNITSPORT_TEST_CULTURE=fr-FR dotnet test tests/UnitSportSwitzerland.Tests --filter ...` (`TestCulture`). Directly, not through
    `tools/test.sh`: it skips a suite that already passed on the same files, whatever the culture was;
  - the game: `--culture fr-FR` after the `--`, on any check.
- What the airports write or read is compared in three languages by `AirportCultureTests`: a new wire or file format of theirs gets a line there.
