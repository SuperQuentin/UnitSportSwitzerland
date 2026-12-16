using Godot;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Adventure.Story;

/// <summary>
/// The story's layer on the adventure map (#2445, an <see cref="IMapOverlay"/>): each chain's next point as a glacier-blue
/// diamond with its title, and the running mission's area as a ring. Nothing else of the story is marked (plan 3.1). Drawn
/// only when the map redraws; a click on the point tracks nothing (it is the tracked target whenever nothing else is).
/// </summary>
public sealed class StoryMapOverlay : IMapOverlay
{
    public static StoryMapOverlay Instance { get; } = new();

    /// <summary>Hooks the overlay into the map (the client world, once per story service): an open map redraws when the points change.</summary>
    public static void Register(StoryService story)
    {
        AdventureMap.AddOverlay(Instance);
        story.Changed += Redraw;
    }

    private static void Redraw()
    {
        if (GameShell.Instance?.Top is AdventureMap open) open.Redraw();
    }

    public void Draw(EarthMapView view, CanvasItem on)
    {
        if (StoryService.Instance is not { } story || AdventureService.Instance is not { } svc) return;
        var font = UiTheme.Font;
        // the running mission's area
        var q = svc.Mine.Get(QuestsProgress.Section);
        if (svc.Quests.RunningStory(q) is { } running && svc.Quests.Resolve(running)?.Story?.Area is { } area
            && svc.Quests.Locate(area) is (var ae, var an, var ar))
        {
            var c = view.ToScreen(ae, an);
            float r = (float)(ar * view.Ppm);
            on.DrawArc(c, r, 0, Mathf.Tau, 64, new Color(UiTheme.Story, 0.85f), 2f);
            on.DrawCircle(c, r, new Color(UiTheme.Story, 0.08f));
        }
        foreach (var p in story.Points)
        {
            var at = view.ToScreen(p.StartE, p.StartN);
            if (at.X < -20 || at.Y < -20 || at.X > view.Size.X + 20 || at.Y > view.Size.Y + 20) continue;
            DrawDiamond(on, at, 9f);
            on.DrawString(font, at + new Vector2(13, 5), p.MapLabel, HorizontalAlignment.Left, -1, 12, new Color(0, 0, 0, 0.8f));
            on.DrawString(font, at + new Vector2(12, 4), p.MapLabel, HorizontalAlignment.Left, -1, 12, UiTheme.Story);
        }
    }

    private static void DrawDiamond(CanvasItem on, Vector2 at, float r)
    {
        Vector2[] outer = [at + new Vector2(0, -r - 2), at + new Vector2(r + 2, 0), at + new Vector2(0, r + 2), at + new Vector2(-r - 2, 0)];
        Vector2[] inner = [at + new Vector2(0, -r), at + new Vector2(r, 0), at + new Vector2(0, r), at + new Vector2(-r, 0)];
        on.DrawColoredPolygon(outer, new Color(0, 0, 0, 0.7f));
        on.DrawColoredPolygon(inner, UiTheme.Story);
        on.DrawCircle(at, r * 0.28f, new Color(0.05f, 0.08f, 0.12f));
    }

    public bool Click(Vector2 lv95, MouseButton button) => false;
}
