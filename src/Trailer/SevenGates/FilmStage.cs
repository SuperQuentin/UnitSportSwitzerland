using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Avatar;
using UnitSport.Avatar.Face;
using UnitSport.Cinema;
using Key = UnitSport.Cinema.Key;

namespace UnitSport.Trailer;

/// <summary>
/// The frame one part of "Sept Portes" plays in (#3150): metres from <paramref name="origin"/>, x to the right, -Z ahead along
/// <paramref name="ahead"/> degrees, y over the ground, or over <see cref="Deck"/> where the scene stands on a bridge or in the air.
/// </summary>
public sealed partial class FilmStage(int part, Spot origin, float ahead, double hour)
{
    private readonly Song _song = new($"Sept Portes {part}", 160.0, 0.0, 51.0, "", "");

    /// <summary>Altitude (metres above the sea) of a flat floor; null stands everything on the terrain.</summary>
    public float? Deck { get; init; }
    /// <summary>The red light from the Gate and the warm light on the faces.</summary>
    public (float Red, float Gold) Light { get; init; } = (0.22f, 0.42f);

    public Spot W(float x, float y, float z)
    {
        var at = origin.Toward(ahead + 90f, x).Toward(ahead, -z);
        return Deck is { } deck ? at with { H = deck + y, Agl = false } : at.Up(y);
    }

    /// <summary>A piece at a place of the stage, its front to -Z, turned clockwise by <paramref name="turn"/>.</summary>
    public FilmPiece On(float x, float y, float z, Func<Node3D> make, float turn = 0f) =>
        new(W(x, y, z), ahead + turn, Deck is null ? make : () => new Level(make()));

    /// <summary>A piece that places itself in the stage's frame.</summary>
    public FilmPiece All(Func<Node3D> make) => On(0f, 0f, 0f, make);

    public FilmPiece Figure(string cast, params Beat[] beats) => All(() => Person(cast, 0, beats));

    internal static HumanMeshBuilder.GateRole Role(string name) => HumanMeshBuilder.GateCast().First(r => r.Name == name);
    public static FilmFigure Person(string cast, int white, params Beat[] beats) => new(Role(cast) with { White = white }) { Beats = beats };
    public static FilmFigure Titan(float scale, params Beat[] beats) => new(Role("Collector") with { Scale = scale }) { Beats = beats };

    public static Beat At(double t, float x, float z, float heading, Move move, FaceExpression? face = null, float blend = 0.25f, float lift = 0f) =>
        new(t, new Vector2(x, z), heading, move, face, blend, lift);

    /// <summary>Passers-by, each with its own beats.</summary>
    public IEnumerable<FilmPiece> People(int n, int seed, Func<int, Beat[]> beats) => Enumerable.Range(0, n).Select(i => All(() =>
    {
        var one = FilmFigure.Crowd(1, seed + i)[0];
        one.Beats = beats(i);
        return one;
    }));

    /// <summary>-1..1, the same for the same numbers.</summary>
    public static float Vary(int i, int salt)
    {
        uint h = (uint)(i * 374761393 + salt * 668265263);
        h = (h ^ (h >> 13)) * 1274126177;
        return ((h ^ (h >> 16)) & 0xffff) / 32767.5f - 1f;
    }

    public FilmPiece Ash(int count, float z = -8f) => On(0f, 0f, z, () => new AshFall(new Vector3(14f, 8f, 14f), count));

    private FilmPiece Glow() => On(0f, 5f, 0f, () =>
    {
        var lights = new Node3D();
        lights.AddChild(new DirectionalLight3D { SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly, LightColor = new Color(1f, 0.2f, 0.14f), LightEnergy = Light.Red, RotationDegrees = new Vector3(-24f, 165f, 0f) });
        lights.AddChild(new DirectionalLight3D { SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly, LightColor = new Color(1f, 0.84f, 0.66f), LightEnergy = Light.Gold, RotationDegrees = new Vector3(-24f, 28f, 0f) });
        return lights;
    });

    public Shot Cut(int number, string name, int bar, int bars, IEnumerable<FilmPiece> pieces, params Key[] keys) => new()
    {
        Number = number, Name = name, FromBar = bar, Bars = bars, Song = _song, Hour = hour, Style = "cartoon", Traffic = 0,
        Near = 0.03f, Occasion = "none", Preroll = 0.5, Pieces = [Glow(), .. pieces], Keys = keys,
    };

    // a flat floor for what plays over a void
    private sealed partial class Level : Node3D, IFilmPiece
    {
        private readonly IFilmPiece? _piece;

        public Func<Vector3, float>? Floor { get; set; }

        public Level(Node3D piece)
        {
            AddChild(piece);
            _piece = piece as IFilmPiece;
            if (_piece is not null) _piece.Floor = _ => 0f;
        }

        public void Show(double t) => _piece?.Show(t);
    }
}
