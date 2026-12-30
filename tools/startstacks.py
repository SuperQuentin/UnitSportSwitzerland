"""What the main thread did, second by second, from a dotnet-trace Speedscope file (tools/startcheck.sh with TRACE=1, #3399).

    python tools/startstacks.py <trace>.speedscope.json [min ms, default 300] [levels, default 6]

The main thread is the one whose stacks hold the world's _Ready. Every call of the game's own code that lasted at least that
long is printed with its start, its length and, at the end of its line, the runtime's call it ended in most (a wait, a file's
read, the compiler): the tree of what stood. A second table sums those last calls over all of it.
"""
import collections, json, sys

path = sys.argv[1]
least = float(sys.argv[2]) if len(sys.argv) > 2 else 300
levels = int(sys.argv[3]) if len(sys.argv) > 3 else 6
data = json.load(open(path, encoding="utf-8"))
names = [f["name"] for f in data["shared"]["frames"]]


def score(profile):
    return sum(1 for e in profile["events"] if e["type"] == "O" and ("ClientWorld" in names[e["frame"]] or "ServerWorld" in names[e["frame"]] or "GodotSynchronizationContext" in names[e["frame"]]))


main = max((p for p in data["profiles"] if p["type"] == "evented"), key=score)
print("thread", main["name"], "from", round(main["startValue"]), "to", round(main["endValue"]), main["unit"])
stack, last, leaves = [], None, collections.Counter()   # stack: [frame, start, depth of own code, Counter of leaves]
done = []
for e in main["events"]:
    at = e["at"]
    if stack and last is not None and at > last:
        leaf = next((names[s[0]] for s in reversed(stack) if names[s[0]] not in ("CPU_TIME", "UNMANAGED_CODE_TIME")), "?")
        for s in stack:
            s[3][leaf] += at - last
        if any("UnitSport" in names[s[0]] for s in stack):
            leaves[leaf] += at - last
    last = at
    if e["type"] == "O":
        own = "UnitSport" in names[e["frame"]]
        stack.append([e["frame"], at, (stack[-1][2] if stack else 0) + own, collections.Counter(), own])
    else:
        f, start, depth, ends, own = stack.pop()
        if own and at - start >= least and depth <= levels:
            done.append((start, depth, at - start, names[f], ends.most_common(2)))
for start, depth, ms, name, ends in sorted(done, key=lambda d: (d[0], d[1])):
    print(f"{start:9.0f} {'  ' * depth}{ms:7.0f} ms {name[:150]}   <- " + "; ".join(f"{t:.0f} {n[:90]}" for n, t in ends))
print("\nended in, over the game's own calls:")
for n, t in leaves.most_common(40):
    print(f"{t:9.0f} ms {n[:170]}")
