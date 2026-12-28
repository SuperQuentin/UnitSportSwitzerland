using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Build;

public partial class BuildProbe
{
    /// <summary>A view toward a world point, from wherever the camera then is.</summary>
    private async Task LookAtPoint(FootPlayer me, Vector3 target)
    {
        for (int i = 0; i < 4; i++)
        {
            var to = target - me.Camera.GlobalPosition;
            me.LookYaw = Mathf.Atan2(-to.X, -to.Z);
            me.LookPitch = Mathf.Atan2(to.Y, new Vector2(to.X, to.Z).Length());
            await Seconds(0.25);
        }
    }

    /// <summary>A piece that is no floor is offered on the storey stood on (#3092), on a platform and a two-storey one.</summary>
    private async Task StoreyChecks(FootPlayer me, Structures structures)
    {
        var tool = _items.BuildTool;
        const float S = BuildGrid.Cell, H = BuildGrid.Storey;
        _items.Inventory.Select(Inventory.HotbarSize - 1);
        _items.Inventory.SetHolstered(false);
        var home = me.GlobalPosition;
        foreach (int top in new[] { 1, 2 })
        {
            long id = await Raise(structures, home + new Vector3(top == 1 ? 60f : -60f, 0f, 0f), true);
            var s = structures.All[id];
            if (top == 2)
            {
                for (int x = 0; x < 2; x++) await Build(s, new Piece(Slot.Edge(x, 1, 0, 0), PieceKind.Wall, 0, BuildMaterial.Wood, false), null);
                for (int x = 0; x < 2; x++) await Build(s, new Piece(Slot.Floor(x, 2, 0), PieceKind.Floor, 0, BuildMaterial.Wood, false), null);
            }
            await Seconds(2.0);
            var deck = s.WorldTransform(structures.Origin);
            float y = top * H;
            foreach (bool first in new[] { false, true })
            {
                if (me.IsFirstPerson != first) { Act(PlayerInput.CameraToggle, true); Act(PlayerInput.CameraToggle, false); }
                string where = $"storey {top}, {(first ? "1st" : "3rd")}";
                async Task<(int X, int Level)> Look(float feetX, Vector3 at)
                {
                    await Stand(me, deck * new Vector3(feetX, y + 0.15f, S / 2), -Mathf.Pi / 2, -0.5f);
                    await LookAtPoint(me, deck * at);
                    var slot = tool.Last.Piece.Slot;
                    return tool.Last.World == default ? (-9, -9) : (slot.X, slot.Y);
                }
                tool.Select(PieceKind.Stairs, BuildMaterial.Wood);
                var own = await Look(S / 2, new Vector3(S * 1.5f, y, S / 2));
                Expect(own.Level == top, $"{where}: stairs, looking at the floor: {own}");
                var edge = await Look(S * 1.5f, new Vector3(2 * S - 0.03f, y, S / 2));
                Expect(edge.Level == top, $"{where}: stairs, looking at its edge: {edge}");
                var past = await Look(S * 1.5f, new Vector3(2 * S + 0.6f, y, S / 2));
                Expect(past == (2, top), $"{where}: stairs, just past the edge: {past}");
                var level = await Look(S * 1.5f, new Vector3(2 * S + 20f, y + 1.6f, S / 2));
                Expect(level == (2, top), $"{where}: stairs, level into the air: {level}");
                var below = await Look(2 * S - 0.2f, new Vector3(2 * S + 0.7f, 0f, S / 2));
                Expect(below.Level < top, $"{where}: stairs, steeply down past the edge offers below: {below}");
                tool.Select(PieceKind.Wall, BuildMaterial.Wood);
                var wall = await Look(S * 1.5f, new Vector3(2 * S + 0.6f, y, S / 2));
                Expect(wall.Level == top, $"{where}: a wall, just past the edge: {wall}");
                // corner stairs (#3109): from the floor's level too, on it and at its edge, all three cells judged
                foreach (var corner in new[] { PieceKind.CornerLeft, PieceKind.CornerRight })
                {
                    tool.Select(corner, BuildMaterial.Wood);
                    var on = await Look(S / 2, new Vector3(S * 1.5f, y, S / 2));
                    Expect(on.Level == top && tool.Last.Valid, $"{where}: {corner} on the floor: {on} {tool.Last.Reason}");
                    var at = await Look(S * 1.5f, new Vector3(2 * S + 0.6f, y, S / 2));
                    Expect(at.Level == top && tool.Last.Valid, $"{where}: {corner} at its edge: {at} {tool.Last.Reason}");
                }
            }
            if (me.IsFirstPerson) { Act(PlayerInput.CameraToggle, true); Act(PlayerInput.CameraToggle, false); }
            // Use builds what is shown
            tool.Select(PieceKind.Stairs, BuildMaterial.Wood);
            await Stand(me, deck * new Vector3(S * 1.5f, y + 0.15f, S / 2), -Mathf.Pi / 2, -0.5f);
            await LookAtPoint(me, deck * new Vector3(2 * S + 0.6f, y, S / 2));
            var shown = tool.Last;
            var had = s.Pieces.Keys.ToHashSet();
            await WallWait(300);
            Act(PlayerInput.UseItem, true); Act(PlayerInput.UseItem, false);
            await Until(() => s.Pieces.Count > had.Count, 3);
            var built = s.Pieces.Values.Where(p => !had.Contains(p.Piece.Slot)).Select(p => p.Piece).ToList();
            Expect(shown.Valid && built.Count == 1 && built[0].Slot == shown.Piece.Slot && built[0].Dir == shown.Piece.Dir,
                $"storey {top}: Use builds the stairs shown ({shown.Piece.Slot} {shown.Reason}; built {built.FirstOrDefault().Slot})");
            me.GlobalPosition = home + Vector3.Up * 0.3f;
            foreach (var slot in s.Pieces.Keys.ToList())
                if (structures.All.ContainsKey(id) && s.Pieces.ContainsKey(slot)) structures.RequestRemove(id, slot, _ => { });
            await Seconds(0.5);
        }
    }
}
