using System.Collections.Generic;
using Godot;
using UnitSport.Avatar.Face;
using UnitSport.Items;

namespace UnitSport.Trailer;

/// <summary>
/// <c>FILM=workshop</c> (#3123, docs/trailer/workshop.md): the host introduces the studio, one shot per camera of
/// <see cref="WorkshopSet"/>. Silent, made for a phone: <c>SIZE=1080x1920</c>, the default of <c>tools/trailer.sh</c>.
/// </summary>
public static class WorkshopScript
{
    /// <summary>A silent bar clock: two bars at 128 BPM make a 3.75 s shot.</summary>
    private static readonly Song Silence = new("Workshop", 128.0, 0.0, 15.0, "", "");
    private const double Length = 3.75;
    private static Cast Host(Vector3 at, FaceExpression face, string? emote) => Explainer.Host(at, face, emote);

    private static Shot Shot(int number, string name, CameraSetup camera, float push, Cast host, string caption,
        bool night = false, bool table = false) => Explainer.Shot(Silence, number, name, 2 * number - 1, 2, camera, push,
        host with { Lines = [new(0.15, caption.Length / SpeechTiming.CharsPerSecond, caption)] },
        [new(0.15, Length - 0.2, caption)],
        () => WorkshopSet.Build(night, table, table ? RadioOnTable : null));

    /// <summary>Beside the table, so the drawing shows past the host in the wide shot.</summary>
    private static readonly Vector3 WideSpot = new(0.9f, 0f, -0.3f);

    private static Node3D RadioOnTable() => WorkshopSet.Item(ItemId.Radio, new Vector3(-0.45f, 0f, 0.08f), 1.05f, Mathf.Pi + 0.2f);

    public static readonly IReadOnlyList<Shot> Shots =
    [
        Shot(1, "Hello", WorkshopSet.Close, 0.1f, Host(WorkshopSet.Mark, FaceExpression.Happy, "Wave"),
            "Hi! I'm Murmel."),
        Shot(2, "The table", WorkshopSet.TableTop, 0.2f, Host(WorkshopSet.TableHost, FaceExpression.Happy, "Present"),
            "Every week, we take one thing apart.", table: true),
        Shot(3, "The board", WorkshopSet.BoardView, 0.1f, Host(WorkshopSet.BoardHost, FaceExpression.Happy, "Point up"),
            "One drawing. Five words at most."),
        Shot(4, "Why", WorkshopSet.Wide, 0.15f, Host(WideSpot, FaceExpression.Happy, null),
            "And we always find out why.", night: true, table: true),
    ];
}
