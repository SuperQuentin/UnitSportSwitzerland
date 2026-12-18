/**
 * Turn-taking at an unlit junction (#2228): the web sim's copy of the game's `src/World/Rules/JunctionTurns.cs` (keep them the same).
 * All-way stops (HTA s. 135(2)-(3), OTM Book 5 Ra-1 + Ra-11) and minor four-ways with no sign where the profile says first to arrive
 * (HTA s. 135(2)): the first at the line goes first, on a tie (within `TIE` s) the one on the right; movers whose ways do not cross go
 * together (opposite throughs); between opposite arms at the same time the one turning left yields.
 */
export const TIE = 1.0;
const RIGHT_SINE = 0.5;
export const STALE = 3.0;

/** a mover's move: through, right, left (the lane's move bits: left 1, through 2, right 4) */
export const TurnMove = { Through: 0, Right: 1, Left: 2 } as const;
export type TurnMove = typeof TurnMove[keyof typeof TurnMove];

export function moveOf(bits: number): TurnMove {
  return (bits & 4) !== 0 && (bits & 2) === 0 ? TurnMove.Right : (bits & 1) !== 0 && (bits & 2) === 0 ? TurnMove.Left : TurnMove.Through;
}

interface Mover { id: number; path: number; dx: number; dy: number; move: TurnMove; arrived: number; seen: number; inside: boolean }

export class JunctionTurns {
  private movers: Mover[] = [];
  private order: Mover[] = [];

  /** `crosses(pathA, pathB)`: whether the two ways meet (a zone between them, or the same exit) */
  private crosses: (a: number, b: number) => boolean;
  constructor(crosses: (a: number, b: number) => boolean) { this.crosses = crosses; }

  get count(): number { return this.movers.length; }
  knows(id: number): boolean { return this.find(id) !== undefined; }

  /** mover `id` at the line for `path`, driving along (dx, dy) (x east, y north); a repeat keeps its first arrival */
  arrive(id: number, path: number, dx: number, dy: number, move: TurnMove, now: number): void {
    const known = this.find(id);
    if (known) { known.path = path; known.move = move; known.seen = now; return; }
    let len = Math.hypot(dx, dy);
    if (len < 1e-9) { dx = 0; dy = 1; len = 1; }
    this.movers.push({ id, path, dx: dx / len, dy: dy / len, move, arrived: now, seen: now, inside: false });
  }

  enter(id: number): void { const m = this.find(id); if (m) m.inside = true; }
  seen(id: number, now: number): void { const m = this.find(id); if (m) m.seen = now; }
  leave(id: number): void { const i = this.movers.findIndex(m => m.id === id); if (i >= 0) this.movers.splice(i, 1); }
  /** drops movers not seen for `STALE` s (a car rerouted or gone) */
  forget(now: number): void { this.movers = this.movers.filter(m => now - m.seen <= STALE); }

  /** pairs inside together whose ways cross (0 when the rule holds) */
  insideClashes(): number {
    let n = 0;
    for (let i = 0; i < this.movers.length; i++)
      for (let j = i + 1; j < this.movers.length; j++)
        if (this.movers[i].inside && this.movers[j].inside && this.cross(this.movers[i], this.movers[j])) n++;
    return n;
  }

  mayGo(id: number): boolean { return this.blocker(id) === null; }

  /** the mover `id` waits for: one inside whose way crosses its, else the first ahead of it in turn whose way does; null none */
  blocker(id: number): number | null {
    const me = this.find(id);
    if (!me || me.inside) return null;
    for (const o of this.movers) if (o !== me && o.inside && this.cross(me, o)) return o.id;
    this.sort();
    for (const o of this.order) {
      if (o === me) return null;
      if (this.cross(me, o)) return o.id;
    }
    return null;
  }

  /** the waiting movers in turn: repeatedly the earliest none crossing it is before (a total order, so never a ring) */
  private sort(): void {
    const left = this.movers.filter(m => !m.inside);
    this.order = [];
    while (left.length > 0) {
      let pick: Mover | undefined, first: Mover | undefined;
      for (const a of left) {
        if (!first || earlier(a, first)) first = a;
        if (pick && !earlier(a, pick)) continue;
        if (left.every(b => b === a || !this.cross(a, b) || !before(b, a))) pick = a;
      }
      pick ??= first!;
      this.order.push(pick);
      left.splice(left.indexOf(pick), 1);
    }
  }

  private cross(a: Mover, b: Mover): boolean { return this.crosses(a.path, b.path); }
  private find(id: number): Mover | undefined { return this.movers.find(m => m.id === id); }
}

function earlier(a: Mover, b: Mover): boolean { return a.arrived < b.arrived || a.arrived === b.arrived && a.id < b.id; }

/** whether `a` goes before `b` */
function before(a: Mover, b: Mover): boolean {
  const dt = a.arrived - b.arrived;
  if (dt < -TIE) return true;
  if (dt > TIE) return false;
  if (onRightOf(a, b)) return true;
  if (onRightOf(b, a)) return false;
  if (a.move !== TurnMove.Left && b.move === TurnMove.Left) return true;
  if (a.move === TurnMove.Left && b.move !== TurnMove.Left) return false;
  return earlier(a, b);
}

/** `a` comes from `b`'s right */
function onRightOf(a: Mover, b: Mover): boolean { return b.dx * a.dy - b.dy * a.dx > RIGHT_SINE; }
