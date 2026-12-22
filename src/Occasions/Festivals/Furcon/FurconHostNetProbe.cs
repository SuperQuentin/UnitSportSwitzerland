using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furconhostnet A|B --hostscene bar</c> with <c>--connect</c> (driven by <c>tools/furconhostnetcheck.sh</c>, #2342 playtest note 9): a dedicated server on the
/// flat fixture with <c>--furconhostroom bar</c> (<see cref="InstallRoom"/>: it has no interior manager, so the synthetic hotel's room stands round the world's
/// origin, the counter's front before it), and two clients with the same hosts in a holder there. What A asks of the barman, B sees: the drink handed over at A's
/// place, his line; what is A's alone (the wait, a refusal) stays A's.
/// </summary>
public partial class FurconHostNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--furconhostnet");

    private static string Scene => CmdArgs.Value("--hostscene") ?? "bar";

    public FurconHostNetProbe(ItemController items) : base(items, "furconhostnet", "FH") { }
    public FurconHostNetProbe() : this(null!) { }

    /// <summary>The hotel, the host's counter, and the plan point a metre before it that stands at the world's origin; the same on the server and the clients.</summary>
    private static (InteriorLayout Hotel, FurniturePlan Piece, Vector3 Front, int Room)? Plan(string scene)
    {
        var type = scene == "bar" ? FurnitureType.BarCounter : FurnitureType.DjBooth;
        if (FurconInsideProbe.Synthetic(Landmarks.Con[0], 50, 32, 21) is not { } hotel || hotel.Furniture.FirstOrDefault(f => f.Type == type) is not { } p) return null;
        var front = new Vector3(p.X, hotel.FloorY(p.Floor), p.Z) + new Basis(Vector3.Up, p.Turns * Mathf.Pi / 2) * new Vector3(0, 0, p.D / 2 + 1f);
        int room = InteriorNav.RoomAt(hotel.Floors[p.Floor], new Vector2(front.X, front.Z));
        return room < 0 ? null : (hotel, p, front, room);
    }

    /// <summary>Server (<c>--furconhostroom bar|dj</c>): every peer stands in the host's room at its world offset from the counter's front, or nowhere outside it.</summary>
    public static void InstallRoom(FurconService svc, string scene)
    {
        if (Plan(scene) is not { } p) { GD.PushWarning("[furconhost] no synthetic hotel"); return; }
        var r = p.Hotel.Floors[p.Piece.Floor].Rooms[p.Room];
        FurconInteriors.Override = peer =>
        {
            if (svc.BodyOf?.Invoke(peer) is not { } b || !GodotObject.IsInstanceValid(b)) return null;
            float x = b.GlobalPosition.X + p.Front.X, z = b.GlobalPosition.Z + p.Front.Z;
            return r.Holds(x, z) ? new InsideAt(p.Hotel, p.Piece.Floor, p.Room, new Vector3(x, p.Front.Y + 0.9f, z)) : null;
        };
        GD.Print($"[furconhost] the server's {scene} stands before the origin");
    }

    private Vector3 _along;
    private float _ground;

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150, () => FurconService.Instance != null)) return;
        await Until(() => Me!.Down == 0 && !Me.KnockedOut, 30);
        try
        {
            if (Plan(Scene) is not { } p) { Fail("no synthetic hotel"); return; }
            _ground = Me!.GlobalPosition.Y;
            var holder = new Node3D { Name = "HostHolder", Position = new Vector3(-p.Front.X, _ground - p.Front.Y, -p.Front.Z) };
            GetParent().AddChild(holder);
            FurconHost.AddTo(holder, p.Hotel);
            _along = new Basis(Vector3.Up, p.Piece.Turns * Mathf.Pi / 2) * Vector3.Right;
            Stand(_role == "A" ? -0.5f : 0.6f);
            Expect(await Until(() => Other() != null, 120), "the other client is here");
            Say("here");
            Expect(await Heard(Peer, "here", 120), "both stand at the counter");
            await Bar();
        }
        catch (Exception e) { Expect(false, $"threw: {e.Message}\n{e.StackTrace}"); }
        await Finish(1.5);
    }

    private string Peer => _role == "A" ? "B" : "A";

    private void Stand(float along)
    {
        Me!.GlobalPosition = _along * along + Vector3.Up * (_ground + 0.3f);
        Me.Velocity = Vector3.Zero;
    }

    private FootPlayer? Other()
    {
        var own = Multiplayer.GetUniqueId().ToString();
        foreach (var child in GetParent().GetNodeOrNull("Players")?.GetChildren() ?? new Godot.Collections.Array<Node>())
            if (child is FootPlayer { Npc: false } p && p.Name != own) return p;
        return null;
    }

    private async Task Bar()
    {
        var svc = FurconService.Instance!;
        Expect(await Until(() => svc.State.Now.Any(i => i.Activity == FurconActivity.Bar), 60), "the bar is open (the server's 22:30)");
        var man = FurconHost.Barman;
        Expect(man is { Figure.Mesh: not null }, "the barman stands behind his counter here");
        if (man == null) return;
        if (_role == "A")
        {
            svc.AskDrink(1);
            Expect(await Until(() => svc.DrinksSeen == 1, 20), "the server serves the berry fizz");
            Expect(man.Now == HostMove.Serve && man.Line.Contains("berry fizz") && svc.MyDrinkWait > 1100, $"he pours it, the next one is {svc.MyDrinkWait:F0} s off ({man.Line})");
            Say("served");
            Expect(await Heard("B", "saw it", 30), "B saw it");
            svc.AskDrink(0);
            Expect(await Until(() => man.Now == HostMove.No, 20) && man.Line.StartsWith("One drink every 20 minutes"), $"a second one is refused by his own word ({man.Line})");
            Say("refused");
            Expect(await Until(() => svc.DrinksSeen == 2, 30) && man.Line.Contains("alpine spritz"), $"B's drink is seen here ({man.Line})");
        }
        else
        {
            Expect(await Until(() => svc.DrinksSeen == 1, 60), "A's drink is seen here");
            Expect(man.Now == HostMove.Serve && man.Line.Contains("berry fizz") && svc.MyDrinkWait == 0, $"handed over with his line, and B's own is not used up ({man.Line})");
            Expect(await Until(() => man.GlassOut, 5), "the glass is out");
            Say("saw it");
            Expect(await Heard("A", "refused", 40), "A asked again");
            Expect(man.Now != HostMove.No && !man.Line.StartsWith("One drink"), "A's refusal is not B's");
            svc.AskDrink(0);
            Expect(await Until(() => svc.DrinksSeen == 2 && svc.MyDrinkWait > 1100, 20), "B is served too");
        }
    }
}
