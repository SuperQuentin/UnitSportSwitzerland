namespace UnitSport.Avatar;

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests), like AppearanceCode.

/// <summary>
/// The fursuit's head (#2178). <b>Append only</b>, like every enum that is packed in a replicated or
/// saved code: a value must mean the same part on every peer.
/// </summary>
public enum FursuitHead : byte { Kemono, Toonie, SemiReal }

/// <summary>
/// Ear shapes. Append only. Pointed is the canine's, Round the bear's, Long the rabbit's (upright), Floppy the lop's
/// (hanging), Wolf a broad wolf ear, Tall a tall elf-like point; Fox (big), Mouse (big and round), Horse, Fin and Horns are appended; Ibex (big ridged horns swept back) and Hooked (a chamois's short hooked horns) after them,
/// then Marmot (tiny round, low and wide).
/// </summary>
public enum FursuitEars : byte { None, Pointed, Round, Long, Floppy, Cat, Wolf, Tall, Fox, Mouse, Horse, Fin, Horns, Ibex, Hooked, Marmot }

/// <summary>Muzzle kinds. Append only. Short is the kemono's button; Bear, Reptile (dragon), None and Marmot (short, blunt, two front teeth) are appended.</summary>
public enum FursuitMuzzle : byte { Short, Cat, Fox, Dog, Wolf, Horse, Bunny, Beak, Bear, Reptile, None, Marmot }

/// <summary>Tail kinds (a chain of five bones each). Append only. Lizard is the dragon's; Raccoon (ringed by paint), Squirrel and Marmot (short and bushy) are appended.</summary>
public enum FursuitTail : byte { None, Fox, Cat, Dog, Wolf, Bunny, Lizard, Horse, Raccoon, Squirrel, Marmot }

/// <summary>
/// Hair tufts. Cheeks is the cheek fluff (also drawn on any suit whose <see cref="Fursuit.CheekFluff"/> tune is raised), Crest the
/// mohawk, Forelock the fringe, Mane the neck mane; Mullet is appended. Append only.
/// </summary>
public enum FursuitTufts : byte { None, Cheeks, Crest, Forelock, Mane, Mullet }

/// <summary>Paw styles. Append only. Mitten and Round are the plain paws, Clawed has small rounded claws, Bare shows its pads (toe beans), Hooves is appended.</summary>
public enum FursuitPaws : byte { Mitten, Round, Clawed, Bare, Hooves }

/// <summary>Plantigrade is a plain fur leg and a flat foot; digitigrade pads the same skeleton to the reversed-knee line.</summary>
public enum FursuitLegs : byte { Plantigrade, Digitigrade }

/// <summary>The body under the fur, as an inflation of the chosen appearance build. Append only. Round is pear-shaped: wide belly and hips, thick thighs and arms.</summary>
public enum FursuitBuild : byte { Standard, Padded, Chubby, Slim, Round }

/// <summary>Where a paint layer applies. Append only.</summary>
public enum FursuitRegion : byte
{
    WholeBody, Head, Muzzle, Cheeks, EyePatch, InnerEars, EarTips, HairTufts, NeckChest, Belly, Back,
    Arms, HandsPaws, Pads, Legs, Feet, Tail, TailTip, HeadTop, Chin,
}

/// <summary>How a paint layer is drawn. Append only.</summary>
public enum FursuitPattern : byte
{
    Solid, Stripes, Spots, Rosettes, Gradient, Tips, Patch, Mask, Tabby, Speckles, Hearts, Stars,
}

/// <summary>An 8-bit RGB colour, free (not a palette index).</summary>
public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>
/// One paint layer (6 bytes in the code): a pattern in a colour over a region. <see cref="Size"/> 0-15
/// (4 bits), <see cref="Offset"/> 0-7 (3 bits), <see cref="Mirror"/> (1 bit: both sides, or left only).
/// </summary>
public readonly record struct PaintLayer(FursuitRegion Region, FursuitPattern Pattern, Rgb Colour, byte Size, byte Offset, bool Mirror);

/// <summary>
/// A fursuit (#2178, docs/plans/fursuits.md): a costume worn over the figure, one value for the whole
/// suit. Immutable; equality is by its encoded bytes, so it can sit inside <c>HumanPalette</c> (the skin
/// cache key). The code is a <b>versioned byte string</b>: byte 0 is the format version (0 or empty = no
/// suit); a later version only appends bytes, and a reader skips what it does not know.
/// <para>
/// Layout, version 1: 0 version; 1-9 head, ears, muzzle, tail, tufts, paws, legs, build, eye shape;
/// 10 eye colour (index into the game's eye colours); 11-22 main, secondary, accent, pads (RGB);
/// 23-34 tune (<see cref="Tune"/> names them); 35 layer count; then 6 bytes a layer.
/// </para>
/// </summary>
public sealed class Fursuit : IEquatable<Fursuit>
{
    public const byte Version = 1;
    public const int MaxLayers = 8;
    public const int TuneCount = 12;
    /// <summary>The longest code <see cref="Decode"/> reads (a full suit is about 112 characters): what a peer sends is never trusted to be short.</summary>
    public const int MaxCodeLength = 256;
    private const int HeaderLength = 36, LayerLength = 6;

    /// <summary>The tune slots, in code order. 128 is neutral.</summary>
    public enum Tune { HeadSize, MuzzleLength, MuzzleWidth, EarSize, EarTilt, TailLength, TailFluff, EyeSize, CheekFluff, PawSize, DigiPad, Belly }

    public FursuitHead Head { get; init; }
    public FursuitEars Ears { get; init; }
    public FursuitMuzzle Muzzle { get; init; }
    public FursuitTail Tail { get; init; }
    public FursuitTufts Tufts { get; init; }
    public FursuitPaws Paws { get; init; }
    public FursuitLegs Legs { get; init; }
    public FursuitBuild Build { get; init; }
    /// <summary>The face: 0 is the head type's own eyes, 1-3 the three fursuit eyes, 4 up the older <c>FaceGenome</c> presets from 0 (<c>Fursuits.FaceOf</c>).</summary>
    public byte EyeShape { get; init; }
    public byte EyeColour { get; init; }

    public Rgb Main { get; init; } = new(200, 120, 60);
    public Rgb Secondary { get; init; } = new(240, 230, 210);
    public Rgb Accent { get; init; } = new(60, 40, 30);
    public Rgb Pads { get; init; } = new(60, 40, 40);

    private byte[] _tune = NeutralTune();
    private PaintLayer[] _layers = [];
    private byte[]? _bytes;

    private static byte[] NeutralTune() { var t = new byte[TuneCount]; Array.Fill(t, (byte)128); return t; }

    /// <summary>The 12 tune bytes (a copy). A <c>with</c>-style setter: <see cref="WithTune"/>.</summary>
    public byte[] TuneBytes => (byte[])_tune.Clone();

    public byte Get(Tune t) => _tune[(int)t];
    /// <summary>The tune as a factor: 128 is 1, 0 is 1 - <paramref name="range"/>, 255 is about 1 + <paramref name="range"/>.</summary>
    public float Factor(Tune t, float range = 0.4f) => 1f + (_tune[(int)t] - 128) / 128f * range;

    public byte HeadSize => Get(Tune.HeadSize);
    public byte MuzzleLength => Get(Tune.MuzzleLength);
    public byte MuzzleWidth => Get(Tune.MuzzleWidth);
    public byte EarSize => Get(Tune.EarSize);
    public byte EarTilt => Get(Tune.EarTilt);
    public byte TailLength => Get(Tune.TailLength);
    public byte TailFluff => Get(Tune.TailFluff);
    public byte EyeSize => Get(Tune.EyeSize);
    public byte CheekFluff => Get(Tune.CheekFluff);
    public byte PawSize => Get(Tune.PawSize);
    public byte DigiPad => Get(Tune.DigiPad);
    public byte Belly => Get(Tune.Belly);

    /// <summary>A copy with one tune slot set.</summary>
    public Fursuit WithTune(Tune t, byte value)
    {
        var tune = (byte[])_tune.Clone();
        tune[(int)t] = value;
        return new Fursuit(this) { _tune = tune };
    }

    /// <summary>
    /// The suit as its mesh sees it: its colours and paint layers do not change what is built, they reach the shader through the
    /// suit's paint texture (<c>FursuitPaint</c>), so two suits that differ only in them share one skinned mesh. Colours are set to
    /// fixed values here, the layers dropped.
    /// </summary>
    public Fursuit ShapeKey() => new(this)
    {
        Main = new(200, 120, 60), Secondary = new(240, 230, 210), Accent = new(60, 40, 30), Pads = new(60, 40, 40), _layers = [], _bytes = null,
    };

    /// <summary>A copy with some of its species parts changed.</summary>
    public Fursuit With(FursuitEars? ears = null, FursuitMuzzle? muzzle = null, FursuitTail? tail = null, FursuitTufts? tufts = null, FursuitPaws? paws = null) =>
        new(this) { Ears = ears ?? Ears, Muzzle = muzzle ?? Muzzle, Tail = tail ?? Tail, Tufts = tufts ?? Tufts, Paws = paws ?? Paws };

    /// <summary>A copy with another eye colour.</summary>
    public Fursuit WithEyeColour(byte colour) => new(this) { EyeColour = colour };

    /// <summary>The paint layers, bottom first (at most <see cref="MaxLayers"/>).</summary>
    public IReadOnlyList<PaintLayer> Layers => _layers;

    /// <summary>A copy with these layers (more than <see cref="MaxLayers"/> are cut).</summary>
    public Fursuit WithLayers(IEnumerable<PaintLayer> layers) =>
        new(this) { _layers = layers.Take(MaxLayers).Select(Clean).ToArray() };

    private static PaintLayer Clean(PaintLayer l) => l with { Size = (byte)(l.Size & 15), Offset = (byte)(l.Offset & 7) };

    public Fursuit() { }
    /// <summary>A copy to change with an object initialiser (<c>new Fursuit(suit) { Head = ... }</c>): its tune and layers are kept.</summary>
    public Fursuit(Fursuit o)
    {
        Head = o.Head; Ears = o.Ears; Muzzle = o.Muzzle; Tail = o.Tail; Tufts = o.Tufts; Paws = o.Paws;
        Legs = o.Legs; Build = o.Build; EyeShape = o.EyeShape; EyeColour = o.EyeColour;
        Main = o.Main; Secondary = o.Secondary; Accent = o.Accent; Pads = o.Pads;
        _tune = o._tune; _layers = o._layers;
    }

    // ---- code ----

    /// <summary>The code's bytes (version 1). Cached: the suit is immutable.</summary>
    public byte[] ToBytes() => (byte[])(_bytes ??= Build_()).Clone();

    private byte[] Build_()
    {
        int n = Math.Min(_layers.Length, MaxLayers);
        var b = new byte[HeaderLength + n * LayerLength];
        b[0] = Version;
        b[1] = (byte)Head; b[2] = (byte)Ears; b[3] = (byte)Muzzle; b[4] = (byte)Tail; b[5] = (byte)Tufts;
        b[6] = (byte)Paws; b[7] = (byte)Legs; b[8] = (byte)Build; b[9] = EyeShape; b[10] = EyeColour;
        PutRgb(b, 11, Main); PutRgb(b, 14, Secondary); PutRgb(b, 17, Accent); PutRgb(b, 20, Pads);
        Array.Copy(_tune, 0, b, 23, TuneCount);
        b[35] = (byte)n;
        for (int i = 0; i < n; i++)
        {
            var l = _layers[i];
            int o = HeaderLength + i * LayerLength;
            b[o] = (byte)l.Region; b[o + 1] = (byte)l.Pattern;
            PutRgb(b, o + 2, l.Colour);
            b[o + 5] = (byte)((l.Size & 15) | (l.Offset & 7) << 4 | (l.Mirror ? 1 << 7 : 0));
        }
        return b;
    }

    private static void PutRgb(byte[] b, int o, Rgb c) { b[o] = c.R; b[o + 1] = c.G; b[o + 2] = c.B; }
    private static Rgb GetRgb(ReadOnlySpan<byte> b, int o) => new(b[o], b[o + 1], b[o + 2]);

    /// <summary>The code as URL-safe base64 without padding (the string that is saved, replicated and shared).</summary>
    public string Encode() => Convert.ToBase64String(_bytes ?? Build_()).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>A suit from a code, or null: empty, version 0, too short, or not base64. Never throws.</summary>
    public static Fursuit? Decode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > MaxCodeLength) return null;
        string s = code.Trim().Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        try { return FromBytes(Convert.FromBase64String(s)); }
        catch (FormatException) { return null; }
    }

    /// <summary>A suit from bytes, or null (see <see cref="Decode"/>). Bytes past what this version knows are ignored.</summary>
    public static Fursuit? FromBytes(ReadOnlySpan<byte> b)
    {
        if (b.Length < HeaderLength || b[0] == 0) return null;
        // a future version only appends: its known prefix is read as it is
        var tune = new byte[TuneCount];
        b.Slice(23, TuneCount).CopyTo(tune);
        int n = Math.Min((int)b[35], MaxLayers);
        n = Math.Min(n, (b.Length - HeaderLength) / LayerLength);
        var layers = new PaintLayer[n];
        for (int i = 0; i < n; i++)
        {
            int o = HeaderLength + i * LayerLength;
            byte f = b[o + 5];
            layers[i] = new(Clamp<FursuitRegion>(b[o], (int)FursuitRegion.Chin), Clamp<FursuitPattern>(b[o + 1], (int)FursuitPattern.Stars),
                GetRgb(b, o + 2), (byte)(f & 15), (byte)(f >> 4 & 7), (f & 1 << 7) != 0);
        }
        return new Fursuit
        {
            Head = Clamp<FursuitHead>(b[1], (int)FursuitHead.SemiReal),
            Ears = Clamp<FursuitEars>(b[2], (int)FursuitEars.Marmot),
            Muzzle = Clamp<FursuitMuzzle>(b[3], (int)FursuitMuzzle.Marmot),
            Tail = Clamp<FursuitTail>(b[4], (int)FursuitTail.Marmot),
            Tufts = Clamp<FursuitTufts>(b[5], (int)FursuitTufts.Mullet),
            Paws = Clamp<FursuitPaws>(b[6], (int)FursuitPaws.Hooves),
            Legs = Clamp<FursuitLegs>(b[7], (int)FursuitLegs.Digitigrade),
            Build = Clamp<FursuitBuild>(b[8], (int)FursuitBuild.Round),
            EyeShape = b[9], EyeColour = b[10],
            Main = GetRgb(b, 11), Secondary = GetRgb(b, 14), Accent = GetRgb(b, 17), Pads = GetRgb(b, 20),
            _tune = tune, _layers = layers,
        };
    }

    /// <summary>An enum value from a byte; one this build does not know is its first member (0).</summary>
    private static T Clamp<T>(byte v, int max) where T : struct, Enum => (T)Enum.ToObject(typeof(T), v > max ? 0 : v);

    // ---- value equality, by the encoded bytes ----

    public bool Equals(Fursuit? other) => other is not null && (ReferenceEquals(this, other) || (_bytes ?? Build_()).AsSpan().SequenceEqual(other._bytes ?? other.Build_()));
    public override bool Equals(object? obj) => Equals(obj as Fursuit);
    public override int GetHashCode()
    {
        var h = new HashCode();
        h.AddBytes(_bytes ??= Build_());
        return h.ToHashCode();
    }
    public override string ToString() => $"Fursuit({Head}, {Legs}, {Build}, {Encode()})";
}
