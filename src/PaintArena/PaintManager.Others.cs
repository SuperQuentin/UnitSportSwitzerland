using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>
/// The others' bodies in a match (#2408 phase 2, step 13): each remote seat gets a <see cref="PaintBodyView"/> fed every frame from its replicated pose, the server's word on
/// whether a hidden swimmer is really in paint (the exposed mask), the downs and ups of the event stream and the spawn protection. What a swimmer hides in paint (the figure,
/// its tag, steps, bubble, compass pip) is switched on the body itself (<c>FootPlayer.PaintConcealed</c>), so the audit is the body's own: one flag every consumer reads.
/// </summary>
public partial class PaintManager
{
    private sealed class Other
    {
        public FootPlayer Body = null!;
        public PaintBodyView View = null!;
        public Vector3 Last, Velocity;
        public bool HasLast, WasDiving, WasSwimming, WasAlive = true;
        public double UpAt = -99;
        /// <summary>When a shot of this body last arrived: it is shown up (not hidden in paint) for <see cref="PaintRemote.ShotShowSeconds"/> after it, as the pose that says so may be on its way.</summary>
        public double ShotAt = -99;
        public Vector3 Spawn;
        public bool Waiting;   // splatted or just brought back, and still to be settled at its spawn
        public float Aim;
    }

    private readonly Other?[] _others = new Other?[PaintWire.MaxPlayers];
    private int _exposed;

    /// <summary>The server's word: this seat says it is hiding in paint where there is none, so it is a marmot in plain view and a target.</summary>
    public bool Exposed(int slot) => (_exposed >> slot & 1) != 0;

    /// <summary>What the last frame drew of a seat, for the probes: null while there is no view of it.</summary>
    public PaintShown? ShownOf(int slot) => (uint)slot < (uint)_others.Length ? _otherShown[slot] : null;
    /// <summary>The view of another seat (for the probes), null while it has none.</summary>
    public PaintBodyView? ViewOf(int slot) => (uint)slot < (uint)_others.Length ? _others[slot]?.View : null;
    private readonly PaintShown?[] _otherShown = new PaintShown?[PaintWire.MaxPlayers];

    private void OtherDown(int victim, int attacker)
    {
        if ((uint)victim >= (uint)_others.Length || _others[victim] is not { } o) return;
        o.Waiting = true;
        o.UpAt = double.MaxValue;
        _otherShown[victim] = null;   // nothing is shown from this very moment, not from the next tick
        var team = (uint)attacker < (uint)_teamAt.Length && _teamAt[attacker] != PaintTeam.None ? _teamAt[attacker] : (_teamAt[victim] == PaintTeam.A ? PaintTeam.B : PaintTeam.A);
        if (Arena != null) o.View.Burst(Arena.ToLocal(o.Body.GlobalPosition), team);
    }

    private void OtherUp(int victim, int spawn)
    {
        if ((uint)victim >= (uint)_others.Length || _others[victim] is not { } o || Arena == null) return;
        var list = _teamAt[victim] == PaintTeam.B ? Arena.Layout.SpawnsB : Arena.Layout.SpawnsA;
        if (list.Count > 0) o.Spawn = list[spawn % list.Count].Position;
        o.UpAt = Now;
        o.Waiting = true;
    }

    private void OthersTick(float dt, double now)
    {
        var arena = Arena;
        var play = Play;
        if (arena == null || play == null || Mine == null) return;
        for (int i = 0; i < _others.Length; i++)
        {
            var body = i == MySlot ? null : _bodies[i];
            var o = _others[i];
            if (body == null || !IsInstanceValid(body) || _teamAt[i] == PaintTeam.None || !PaintPose.TryUnpack(body.PaintPoseBits, out var pose) || pose.Team == PaintTeam.None)
            {
                if (o != null && (body == null || !IsInstanceValid(body))) DropOther(i);
                continue;
            }
            if (o == null || o.Body != body)
            {
                if (o != null) DropOther(i);
                o = _others[i] = new Other { Body = body };
                o.View = PaintBodyView.Attach(body, arena, pose.Team);
                o.View.Remote = true;
                o.View.Debris = (at, team, n) => play.Shots.Debris(at, team, n);
            }
            if (o.View.Team != pose.Team) o.View.SetTeam(pose.Team);

            var feet = arena.ToLocal(body.GlobalPosition);
            if (o.HasLast && dt > 1e-4f)
            {
                var v = (feet - o.Last) / dt;
                o.Velocity = v.LengthSquared() > 900f ? Vector3.Zero : o.Velocity.Lerp(v, MathX.Damp(14f, dt));   // a teleport is no speed
            }
            o.Last = feet;
            o.HasLast = true;
            float speed = o.Velocity.Length();

            bool exposed = Exposed(i);
            bool alive = _alive[i] && pose.Alive;
            if (o.Waiting)
            {
                // splatted: hidden until the server's Up, then until it has settled on its spawn (the body copy glides from where it fell)
                if (alive && o.UpAt < double.MaxValue && PaintRemote.Settled(now, o.UpAt, feet.DistanceTo(o.Spawn))) o.Waiting = false;
                else alive = false;
            }
            if (pose.Dive && now - o.ShotAt < PaintRemote.ShotShowSeconds) pose = pose with { Dive = false, InPaint = false, Climbing = false };   // a shot out of nothing is never seen
            bool teammate = pose.Team == _myTeam;
            var shown = PaintRemote.Of(pose, alive, exposed, speed, teammate);
            _otherShown[i] = shown;
            body.PaintConcealed = shown.Concealed;
            body.PaintTagHidden = !shown.Tag || Screen != null;   // the reveal looks from above: a tag there is a smudge over the arena
            body.PaintSilent = !shown.Steps;
            o.Aim = Mathf.Lerp(o.Aim, PaintRemote.DecodeAim(PaintPose.AimOf(body.PaintPoseBits)), MathX.Damp(18f, dt));
            body.PaintAimShown = o.Aim;

            // the transitions: going under in paint is silent, going under off paint and coming up are seen
            bool swimming = pose.Dive && pose.InPaint && !exposed;
            if (alive && pose.Dive && !o.WasDiving) { if (swimming) o.View.BeginDive(); else o.View.Dived(feet); }
            else if (alive && !pose.Dive && o.WasDiving && o.WasAlive) o.View.Popped(feet);
            o.WasDiving = pose.Dive;
            o.WasSwimming = swimming;
            o.WasAlive = alive;

            bool prot = _protectUntil[i] > now;
            o.View.Show(new PaintLook(alive, pose.Dive, swimming, pose.Climbing, feet, o.Velocity, PaintRemote.WallNormal(pose.WallDir), o.Aim, 1f, pose.Charging, 0.6f, prot && alive), dt);
        }
    }

    private void DropOther(int i)
    {
        if (_others[i] is not { } o) return;
        if (IsInstanceValid(o.Body)) { o.Body.PaintConcealed = o.Body.PaintTagHidden = o.Body.PaintSilent = false; o.Body.PaintAimShown = 0f; }
        if (IsInstanceValid(o.View)) o.View.QueueFree();
        _others[i] = null;
        _otherShown[i] = null;
    }

    private void OthersEnd()
    {
        for (int i = 0; i < _others.Length; i++) DropOther(i);
    }
}
