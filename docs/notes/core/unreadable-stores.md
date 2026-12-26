# A saved file that does not read is kept, never overwritten (#2679)

## Rule

- Read a persisted JSON file **only** with `JsonStore.Load<T>(path, options)` (the file as a `T`, else a new one) or
  `JsonStore.Read(path, json => ...)` (own parsing, migrations, applying it). Code without Godot, and OS paths: `StoreFile.Read`.
  Never `File.ReadAllText` / `FileAccess` with a `catch` that starts empty.
- **Throw inside the lambda for anything the store cannot use**: another shape, `null`, a version this game does not know.
  A parser that swallows errors and returns an empty value hides the loss: give it a way to say so (`FursuitDesigns.Parse(out ok)`,
  `RangeZeroBook.Parse` beside the lenient `FromJson`). A bad *row* may still be skipped.
- Assign to the live state at the end of the lambda where it is easy, so a throw half way leaves nothing half loaded.
- Write only through `JsonStore.Save` / `SaveAsync` / `SaveText` (or `SaveQueue.WriteAtomic`): that is where the refusal below
  lives. Deleting such a file: `StoreFile.BeforeReplace(path)` first (`ContainerFileDisk`).

## What happens (`Core/StoreFile`, plain .NET, `StoreFileTests`)

- The bad file is copied to `<file>.unreadable`; when that exists with other bytes, `.unreadable.2`, `.3`... An earlier copy
  is never replaced, and the same bad file at every start makes one copy. The copy is written whole under a `.part` name first.
- An error (`[store] <path> does not read: <why>. Kept as <copy>`) goes to the log, `GD.PushError` in the game.
- **No copy could be made** (full disk, no rights, a lock): the path is held in memory, and every write over it throws an
  `IOException` that the store's own save error reports. Each save tries the copy again, so a passing lock costs nothing. The
  session plays on, unsaved, rather than the data being lost. A later read that succeeds lifts the hold.
- To get data back: stop the game, mend the copy, put it back under the store's name.

## Why

Writes were atomic (`json-store`), so half files are rare, but any parse failure, a format change included, loaded as empty and
the next save made that permanent: accounts, structures, containers. The inventory was worst: a file that did not read got the
starter kit, saved over it in the same call.

## Not covered

- Caches the game rebuilds (interior plans, door locks, flights, news, tiles, lyrics), `ConfigFile`s (`radio.cfg`, `cinema.cfg`,
  `world_clock.cfg`) and the cinema's `.txt` lists.
- A file that parses but means less to this build: an unknown item or piece kind is still skipped row by row, and gone at the next
  save. Only the adventure progress keeps what it does not know (`adventure/progress-store`).
- A file is held per process: a hosted server and its client each find out for themselves.
