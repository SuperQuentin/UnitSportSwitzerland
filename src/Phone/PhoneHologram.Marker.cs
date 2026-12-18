using Godot;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Phone;

public sealed partial class PhoneHologram
{
    /// <summary>
    /// One marker on the relief (#1827, the owner's M03): a thin stem from the ground and a head, its shape by kind (you: an
    /// amber arrow; a player: a blue ball with the name; a pin: its colour with its note; an event: an amber-orange diamond;
    /// a travel point: a blue cube). Made once and reused; its look is set only when what it marks changes.
    /// </summary>
    internal sealed partial class Marker : Node3D
    {
        private const float Stem = 0.022f;
        private static readonly Dictionary<Color, StandardMaterial3D> Materials = new();
        private static Mesh? _stem, _ball, _cube, _diamond, _arrow;

        private readonly MeshInstance3D _head, _stick;
        private readonly Label3D _label;
        private Color _colour = new(-1, 0, 0);

        public MapMarkerKind Kind { get; private set; }
        public bool IsMe { get; }
        public GlobalPos At { get; private set; }
        public string Label { get; private set; } = "";
        /// <summary>No data for it at the moment (the pool is larger than the markers).</summary>
        public bool Hidden { get; set; }
        /// <summary>The head's place in the relief's turned frame (checks).</summary>
        public Vector3 HeadPosition => Position + _head.Position;

        public Marker(MapMarkerKind kind, bool isMe)
        {
            IsMe = isMe;
            Kind = kind;
            Name = isMe ? "You" : "Marker";
            _stem ??= new CylinderMesh { TopRadius = 0.0006f, BottomRadius = 0.0006f, Height = Stem, RadialSegments = 4, Rings = 1 };
            _ball ??= new SphereMesh { Radius = 0.0045f, Height = 0.009f, RadialSegments = 10, Rings = 5 };
            _cube ??= new BoxMesh { Size = new Vector3(0.0075f, 0.0075f, 0.0075f) };
            _diamond ??= new PrismMesh { Size = new Vector3(0.008f, 0.01f, 0.004f) };
            _arrow ??= new CylinderMesh { TopRadius = 0f, BottomRadius = 0.0055f, Height = 0.014f, RadialSegments = 3, Rings = 1 };
            _stick = new MeshInstance3D { Mesh = _stem, Position = new Vector3(0f, Stem * 0.5f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(_stick);
            _head = new MeshInstance3D { Position = new Vector3(0f, Stem, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(_head);
            _label = new Label3D
            {
                FontSize = 36, PixelSize = 0.00045f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true,
                OutlineSize = 10, OutlineModulate = new Color(0.02f, 0.05f, 0.08f, 0.85f), Position = new Vector3(0f, Stem + 0.009f, 0f),
                VerticalAlignment = VerticalAlignment.Bottom,
                Modulate = new Color(0.92f, 0.97f, 1f), Visible = false,
            };
            AddChild(_label);
        }

        public static StandardMaterial3D Flat(Color c)
        {
            if (Materials.TryGetValue(c, out var m)) return m;
            m = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = c, DisableFog = true };
            Materials[c] = m;
            return m;
        }

        /// <summary>What it marks: the look changes only when the kind, label or colour do.</summary>
        public void Set(MapMarkerKind kind, GlobalPos at, string label, Color colour)
        {
            At = at;
            if (kind == Kind && label == Label && colour == _colour && _head.Mesh != null) return;
            Kind = kind;
            Label = label;
            _colour = colour;
            var mat = Flat(colour);
            _head.Mesh = IsMe ? _arrow : kind switch
            {
                MapMarkerKind.Friend => _ball, MapMarkerKind.Quest => _diamond, MapMarkerKind.Travel => _cube, _ => _ball,
            };
            // the arrow lies flat, pointing ahead (-Z): the body's way
            _head.Rotation = IsMe ? new Vector3(-Mathf.Pi / 2f, 0f, 0f) : Vector3.Zero;
            _head.MaterialOverride = mat;
            _stick.MaterialOverride = Flat(new Color(colour, 0.9f).Lerp(Colors.White, 0.3f));
            // names for the players, the pins and the events; the travel points are too many to name
            bool named = label.Length > 0 && kind != MapMarkerKind.Travel;
            _label.Visible = named;
            if (named) _label.Text = label;
            if (IsMe) _label.Modulate = UiTheme.Amber;
        }
    }
}
