// #2061: a signal group's aspect at a time, as tools/TerrainFormat/SignalPlan.cs's State(group, t): the plan's clock is
// (t + offset) mod cycle, the aspect the last interval starting at or before it. The plan's numbers are floats in .NET; the JSON
// writes them as their shortest round-trip text, so Math.fround gives back the very value and the double maths below is C#'s.

import type { Aspect, Signal } from "./region.ts";

export function stateAt(signal: Signal, group: number, t: number): Aspect {
  const list = signal.groups[group].intervals;
  const cycle = Math.fround(signal.cycle);
  if (list.length === 0 || cycle <= 0) return "off";
  let c = (t + Math.fround(signal.offset)) % cycle;
  if (c < 0) c += cycle;
  let lo = 0, hi = list.length - 1;
  while (lo < hi) {
    const mid = (lo + hi + 1) >> 1;
    if (Math.fround(list[mid][1]) <= c) lo = mid; else hi = mid - 1;
  }
  return list[lo][0];
}

/** Seconds into the plan's cycle at time t (the clock the intervals are on). */
export function cycleTime(signal: Signal, t: number): number {
  const cycle = Math.fround(signal.cycle);
  if (cycle <= 0) return 0;
  let c = (t + Math.fround(signal.offset)) % cycle;
  if (c < 0) c += cycle;
  return c;
}

/** The colour a lane on a group with this aspect is drawn in. */
export function aspectColour(a: Aspect): string {
  switch (a) {
    case "green": return "#1f9d55";
    case "amber": return "#f0a500";
    case "flashingAmber": return "#f7c948";
    case "redAmber": return "#e8590c";
    case "red": return "#d62828";
    default: return "#8a8f98";
  }
}
