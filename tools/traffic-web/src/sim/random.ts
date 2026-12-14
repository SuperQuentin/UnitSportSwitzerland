// #2085: a small seeded random generator (mulberry32): the same seed gives the same numbers in any JavaScript engine, so the same
// seed gives the same run.

export class Random {
  private state: number;

  constructor(seed: number) {
    this.state = (seed >>> 0) || 0x9e3779b9;
  }

  /** A number in [0, 1). */
  next(): number {
    let t = (this.state = (this.state + 0x6d2b79f5) >>> 0);
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  }

  /** A number in [lo, hi). */
  range(lo: number, hi: number): number {
    return lo + (hi - lo) * this.next();
  }

  /** The time to the next event of a Poisson stream at `perSecond` (exponential), s. */
  exponential(perSecond: number): number {
    return perSecond > 0 ? -Math.log(1 - this.next()) / perSecond : Infinity;
  }

  /** An index picked with probability proportional to its weight; -1 if no weight is positive. */
  weighted(weights: number[]): number {
    let total = 0;
    for (const w of weights) if (w > 0) total += w;
    if (total <= 0) return -1;
    let x = this.next() * total;
    for (let i = 0; i < weights.length; i++) {
      if (weights[i] <= 0) continue;
      x -= weights[i];
      if (x < 0) return i;
    }
    for (let i = weights.length - 1; i >= 0; i--) if (weights[i] > 0) return i;
    return -1;
  }
}
