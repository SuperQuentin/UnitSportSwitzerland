using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The dealers' hall as it looks (#2342, phase 5): a backdrop and wares behind each stall that has a dealer (the Halloween corner only on a Halloween
/// edition), and a card and the goods on each player table, rebuilt only when that table's lines change. Hung in the hall's interior node by
/// <see cref="AddTo"/> (also buildable in any node from a plan, for a check). Nothing here moves: every mesh is built once per item and shared.
/// </summary>
public partial class FurconDenDress : Node3D
{
    public const string NodeName = "FurconDenDress";

    private readonly InteriorLayout _layout;
    private readonly (int Stall, Node3D Node)[] _stalls;
    private readonly (int Table, Node3D Root, Label3D Card, Node3D Goods)[] _tables;
    private readonly string[] _sig = new string[DenRules.Tables];
    private bool _halloween;
    private double _since;
    private static ArrayMesh? _parcel;
    private static readonly Dictionary<ItemId, ArrayMesh> Meshes = [];

    /// <summary>The goods node of table <paramref name="i"/> (checks): how many wares stand on it.</summary>
    public int WaresOn(int i) => _tables.FirstOrDefault(t => t.Table == i).Goods?.GetChildCount() ?? 0;

    /// <summary>The card text of table <paramref name="i"/> (checks).</summary>
    public string CardOf(int i) => _tables.FirstOrDefault(t => t.Table == i).Card?.Text ?? "";

    /// <summary>Whether stall <paramref name="i"/>'s backdrop is shown (checks).</summary>
    public bool StallShown(int i) => _stalls.FirstOrDefault(s => s.Stall == i).Node is { Visible: true };

    public static FurconDenDress? Instance { get; private set; }

    /// <summary>Dresses the hall of a convention plan, or nothing for a plan without a dealers' hall.</summary>
    public static FurconDenDress? AddTo(Node3D interior, InteriorLayout layout)
    {
        var spots = ConPlaces.Of(layout);
        if (!spots.Any(s => s.Place.StartsWith(FurconPlace.StallPrefix, StringComparison.Ordinal))) return null;
        var d = new FurconDenDress(layout, spots);
        interior.AddChild(d);
        return d;
    }

    private FurconDenDress(InteriorLayout layout, List<ConSpot> spots)
    {
        Name = NodeName;
        _layout = layout;
        var frame = FurconModels.FrameMaterial();
        var figures = Avatar.HumanMeshBuilder.FigureMaterial();
        var stalls = new List<(int, Node3D)>();
        var tables = new List<(int, Node3D, Label3D, Node3D)>();
        for (int i = 0; i < DenRules.Stalls; i++)
        {
            if (!DenGoods.Has(i) || Spot(spots, FurconPlace.Stall(i)) is not { } sp || Piece(sp, FurnitureType.ConDesk) is not { } piece) continue;
            var stall = DenGoods.Stalls[i];
            var node = FurconDenModels.Stall(stall.Sign, stall.Wares.Select(w => w.Item), piece.Lift + piece.H);
            node.Position = new Vector3(sp.X, layout.FloorY(sp.Floor) + piece.Lift, sp.Z);
            node.Basis = new Basis(Vector3.Up, piece.Turns * Mathf.Pi / 2);
            // the dealer, in the middle of the seller's strip, facing the aisle over the desk (the desk keeps everyone out: no body)
            node.AddChild(InteriorNode.StaffFigure("Dealer", InteriorNode.StaffSeed(piece), figures, new Transform3D(Basis.Identity, new Vector3(0, 0, DealerZ(piece.D)))));
            AddChild(node);
            stalls.Add((i, node));
        }
        for (int i = 0; i < DenRules.Tables; i++)
        {
            if (Spot(spots, FurconPlace.Table(i)) is not { } sp || Piece(sp, FurnitureType.Table) is not { } piece) continue;
            var root = new Node3D { Name = "DenTable" + (i + 1), Position = new Vector3(sp.X, layout.FloorY(sp.Floor) + piece.Lift + piece.H, sp.Z), Basis = new Basis(Vector3.Up, piece.Turns * Mathf.Pi / 2) };
            var card = new Label3D
            {
                Name = "Card", FontSize = 40, PixelSize = 0.0022f, Modulate = new Color(0.98f, 0.94f, 0.85f), OutlineSize = 6, OutlineModulate = new Color(0.05f, 0.30f, 0.33f),
                Position = new Vector3(0, 0.42f, 0), Billboard = BaseMaterial3D.BillboardModeEnum.FixedY, Shaded = false, Visible = false,
            };
            var goods = new Node3D { Name = "Goods" };
            root.AddChild(card);
            root.AddChild(goods);
            AddChild(root);
            tables.Add((i, root, card, goods));
        }
        _stalls = stalls.ToArray();
        _tables = tables.ToArray();
        _ = frame;
    }

    /// <summary>Where the dealer of a desk <paramref name="deskDepth"/> deep stands, in the desk's frame (front +Z): a little off it, inside the strip <see cref="LodgeDen.Seller"/> deep.</summary>
    public static float DealerZ(float deskDepth) => -(deskDepth / 2 + LodgeDen.Seller * 0.45f);

    private static ConSpot? Spot(List<ConSpot> spots, string place) => spots.Cast<ConSpot?>().FirstOrDefault(s => s!.Value.Place == place);

    private FurniturePlan? Piece(ConSpot sp, FurnitureType type) =>
        _layout.Furniture.FirstOrDefault(p => p.Floor == sp.Floor && p.Type == type && p.X == sp.X && p.Z == sp.Z);

    public override void _EnterTree()
    {
        Instance = this;
        if (FurconService.Instance is { } svc) svc.DenChanged += Refresh;
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        if (FurconService.Instance is { } svc) svc.DenChanged -= Refresh;
    }

    public override void _Ready() => Refresh();

    public override void _Process(double delta)
    {
        _since += delta;
        if (_since < 1) return;
        _since = 0;
        if (FurconService.Instance?.State.Halloween == true != _halloween) Refresh();
    }

    /// <summary>Sets what shows from the service's tables: the season's stalls and each table's card and goods (only those that changed are rebuilt).</summary>
    public void Refresh()
    {
        var svc = FurconService.Instance;
        _halloween = svc?.State.Halloween == true;
        foreach (var (i, node) in _stalls) node.Visible = DenGoods.Sold(i, _halloween).Length > 0;
        var view = svc?.Den ?? DenView.Closed;
        foreach (var (i, root, card, goods) in _tables)
        {
            long owner = i < view.Owners.Length ? view.Owners[i] : 0;
            var lines = view.LinesOf(i).ToArray();
            string sig = owner == 0 ? "" : owner + ":" + string.Join(",", lines.Select(l => $"{(int)l.Item}x{l.Count}@{l.Price}"));
            if (sig == _sig[i]) continue;
            _sig[i] = sig;
            card.Visible = owner != 0;
            if (owner != 0) card.Text = $"{view.Names[i]}'s table";
            foreach (var c in goods.GetChildren()) { goods.RemoveChild(c); c.QueueFree(); }
            var frame = FurconModels.FrameMaterial();
            for (int n = 0; n < lines.Length; n++)
            {
                var id = lines[n].Item;
                if (!Meshes.TryGetValue(id, out var mesh)) Meshes[id] = mesh = id is ItemId.ConShirt or ItemId.HalloweenShirt or ItemId.PlushMarmot or ItemId.ConBadge or ItemId.ArtPrint
                    ? FurconDenModels.WareMesh(id) : Parcel();
                bool flat = id is ItemId.ConShirt or ItemId.HalloweenShirt;
                float x = (n % 3 - 1) * 0.5f, z = n < 3 ? -0.18f : 0.18f;
                var mi = FurconStageModels.Mount("Ware" + n, mesh, frame, new Vector3(x, flat || mesh == _parcel ? 0.002f : 0.14f, z));
                if (!flat && mesh != _parcel) mi.Scale = Vector3.One * 1.6f;
                goods.AddChild(mi);
            }
        }
    }

    /// <summary>What stands for an item with no model of its own: a small cream parcel with a rose ribbon.</summary>
    private static ArrayMesh Parcel()
    {
        if (_parcel != null) return _parcel;
        var s = new MeshScratch();
        s.Box(new Vector3(0, 0.07f, 0), new Vector3(0.16f, 0.14f, 0.16f), PropColors.Matte(0.96f, 0.9f, 0.76f));
        s.Box(new Vector3(0, 0.07f, 0), new Vector3(0.18f, 0.16f, 0.03f), PropColors.Matte(0.91f, 0.47f, 0.6f));
        s.Box(new Vector3(0, 0.07f, 0), new Vector3(0.03f, 0.16f, 0.18f), PropColors.Matte(0.91f, 0.47f, 0.6f));
        return _parcel = s.Build();
    }
}

/// <summary>
/// The local player's side of the dealers' hall (#2342, phase 5): at a stall E buys its ware; at a free table E claims it (one each); at someone's table
/// E buys the line picked (Use steps to the next line); at your own table E puts the item in your hand on it at the price picked (Use steps the
/// price), or, empty-handed, takes the newest line back, and with nothing left on it, gives the table up. A small list of what the place offers and your
/// Batzen shows while you stand there; every action is a request to the server, which decides (<see cref="FurconService.ServeDen"/>). <b>Your pack is
/// yours</b>: a listing takes the item from it here first and, if the server refuses, puts it back; what comes back from a table (a purchase, a line
/// taken back, the den closing) arrives as the server's item grant.
/// </summary>
public partial class FurconDen : CanvasLayer
{
    public const string NodeName = "FurconDen";

    private const double LookEvery = 0.15;

    public static FurconDen? Instance { get; private set; }

    /// <summary>Check only: says where the player stands (kind 1 stall, 2 table; index) in place of the interior plan, which a probe world has no manager for.</summary>
    public static Func<(int Kind, int Index)>? LocateOverride { get; set; }

    private readonly Func<FootPlayer?> _player;
    private readonly ItemController? _items;
    private Control _menu = null!;
    private Label _head = null!, _body = null!;
    private int _kind, _index = -1;   // 0 nothing, 1 stall, 2 table
    private int _lineSel, _priceIdx = 4;
    private double _since = LookEvery;
    private bool _useWas = true;
    private string _shown = "", _promptBody = "";
    private (InputDevice, string) _promptKey;
    private string _prompt = "";
    private int _pieceFor = -1;
    private int _piece = -1;
    private List<ConSpot>? _spots;
    private InteriorLayout? _spotsOf;
    private readonly Dictionary<int, (ItemId Item, int Count)> _pending = [];

    /// <summary>The picker has Use while the local player stands at a stall or table (the item controller lets go of it).</summary>
    public static bool TakesUse => Instance is { _kind: not 0 };

    /// <summary>The list as drawn (checks), "" when hidden.</summary>
    public string MenuText => _menu is { Visible: true } ? _head.Text + "\n" + _body.Text : "";

    /// <summary>What E does here (checks).</summary>
    public string PromptBody => _promptBody;

    /// <summary>Where the player stands: 0 nothing, 1 a stall, 2 a table, and which (checks).</summary>
    public (int Kind, int Index) At => (_kind, _index);

    /// <summary>The price the next listing goes up at (checks).</summary>
    public int Price => DenRules.PriceLadder[_priceIdx];

    public FurconDen(Func<FootPlayer?> player, ItemController? items)
    {
        _player = player;
        _items = items;
        Name = NodeName;
        Layer = 5;
    }

    public FurconDen() : this(() => null, null) { }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        if (FurconService.Instance is { } svc) { svc.DenAnswered -= OnAnswer; svc.DenChanged -= OnChanged; }
    }

    public override void _Ready()
    {
        var theme = UiTheme.Get();
        var panel = new PanelContainer { Theme = theme };
        panel.AddThemeStyleboxOverride("panel", UiTheme.GlassPanel());
        _menu = panel;
        _menu.Visible = false;
        _menu.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _menu.GrowHorizontal = Control.GrowDirection.Both;
        _menu.GrowVertical = Control.GrowDirection.Begin;
        _menu.OffsetBottom = -150;
        _menu.MouseFilter = Control.MouseFilterEnum.Ignore;
        var box = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 4);
        _head = new Label { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        _head.AddThemeFontSizeOverride("font_size", UiTheme.FontBody);
        _head.AddThemeColorOverride("font_color", UiTheme.Text);   // amber marks only the selected line (the "> "), not the title
        _body = new Label { HorizontalAlignment = HorizontalAlignment.Left, MouseFilter = Control.MouseFilterEnum.Ignore };
        _body.AddThemeFontSizeOverride("font_size", UiTheme.FontBody);
        _body.AddThemeColorOverride("font_color", UiTheme.Text);
        box.AddChild(_head);
        box.AddChild(_body);
        panel.AddChild(box);
        AddChild(panel);
        if (FurconService.Instance is { } svc) { svc.DenAnswered += OnAnswer; svc.DenChanged += OnChanged; }
    }

    private void OnChanged() => _since = LookEvery;

    private void OnAnswer(int nonce, bool ok, string text)
    {
        if (_pending.Remove(nonce, out var p) && !ok && _items != null)
            _items.Give(new ItemStack(p.Item, p.Count));   // the server refused the listing: the goods go back to the pack they came from
        if (!string.IsNullOrEmpty(text)) FurconService.Instance?.Toast?.Invoke(text);
    }

    // ---- where the player is -----------------------------------------------------------------------

    /// <summary>The stall or table the player stands at, from the interior plan: (kind, index), (0, -1) for none.</summary>
    private (int, int) Locate(FootPlayer p)
    {
        if (!p.Indoors || InteriorManager.Instance is not { Current: { } layout, CurrentNode: { } node } || !InteriorGenerator.IsCon(layout.Type)) return (0, -1);
        if (!ReferenceEquals(_spotsOf, layout)) { _spotsOf = layout; _spots = ConPlaces.Of(layout); }
        var local = node.ToLocal(p.GlobalPosition);
        int bestKind = 0, best = -1;
        float bestD = DenRules.PromptReach * DenRules.PromptReach;
        foreach (var s in _spots!)
        {
            int kind = s.Place.StartsWith(FurconPlace.StallPrefix, StringComparison.Ordinal) ? 1 : s.Place.StartsWith(FurconPlace.TablePrefix, StringComparison.Ordinal) ? 2 : 0;
            if (kind == 0 || local.Y < layout.FloorY(s.Floor) - 0.5f || local.Y > layout.FloorY(s.Floor) + layout.StoreyHeight - 0.5f) continue;
            float d = new Vector2(local.X - s.X, local.Z - s.Z).LengthSquared();
            if (d > bestD) continue;
            if (!int.TryParse(s.Place.AsSpan(kind == 1 ? FurconPlace.StallPrefix.Length : FurconPlace.TablePrefix.Length), out int n)) continue;
            // in sight (#2342 note 5): a stall behind the hall's wall is not at hand
            if (PieceAt(layout, s, kind) is { } piece && !Items.InteractAim.SeesPiece(p, layout, node, piece)) continue;
            bestD = d;
            bestKind = kind;
            best = n - 1;
        }
        return (bestKind, best);
    }

    /// <summary>The desk or table a stall's or table's spot stands on (the spot is its middle), or null.</summary>
    private static FurniturePlan? PieceAt(InteriorLayout l, ConSpot s, int kind)
    {
        var type = kind == 1 ? FurnitureType.ConDesk : FurnitureType.Table;
        foreach (var f in l.Furniture)
            if (f.Floor == s.Floor && f.Type == type && f.X == s.X && f.Z == s.Z) return f;
        return null;
    }

    private int PieceOf(int kind, int index)
    {
        int key = kind * 100 + index;
        if (_pieceFor == key) return _piece;
        _pieceFor = key;
        _piece = -1;
        if (_spots == null || _spotsOf == null) return -1;
        string place = kind == 1 ? FurconPlace.Stall(index) : FurconPlace.Table(index);
        if (_spots.FirstOrDefault(s => s.Place == place) is not { Place: not null } sp) return -1;
        var type = kind == 1 ? FurnitureType.ConDesk : FurnitureType.Table;
        for (int i = 0; i < _spotsOf.Furniture.Count; i++)
            if (_spotsOf.Furniture[i] is var f && f.Floor == sp.Floor && f.Type == type && f.X == sp.X && f.Z == sp.Z) return _piece = i;
        return -1;
    }

    // ---- what E does -------------------------------------------------------------------------------

    private enum Act { None, BuyStall, Claim, BuyLine, Put, TakeBack, Free }

    private Act _act;

    private ItemStack Hand()
    {
        if (_items == null) return default;
        var inv = _items.Inventory;
        var h = inv.Held;
        return inv.Holstered || h.IsEmpty || !Inventory.IsPlain(h) || !DenRules.Sellable(h.Id) ? default : h;
    }

    /// <summary>Works out what the place offers and what E would do, and the list's text. Called four times a second at most.</summary>
    private void Plan(FurconService svc)
    {
        var view = svc.Den;
        bool open = svc.DenOpen;
        string head;
        string body = "";
        _act = Act.None;
        _promptBody = "";
        if (_kind == 1)
        {
            var wares = DenGoods.Sold(_index, svc.State.Halloween);
            head = DenGoods.Has(_index) ? DenGoods.Stalls[_index].Sign : "An empty stall";
            if (!open) body = "Closed: the dealers' den opens in the programme";
            else if (wares.Length == 0) body = DenGoods.Has(_index) ? "Nothing in season" : "No dealer here this year";
            else
            {
                var w = wares[0];
                body = $"{ItemDefs.Get(w.Item)?.Name ?? "Ware"}: {w.Price} Batzen\nYou hold {svc.DenBatzen} Batzen";
                _act = Act.BuyStall;
                _promptBody = $"Buy {ItemDefs.Get(w.Item)?.Name} ({w.Price} Batzen)";
            }
        }
        else
        {
            long owner = _index < view.Owners.Length ? view.Owners[_index] : 0;
            bool mine = view.MyTable == _index;
            var lines = view.LinesOf(_index).ToArray();
            head = owner == 0 ? $"Table {_index + 1}: free" : mine ? $"Your table {_index + 1}" : $"{view.Names[_index]}'s table";
            _lineSel = lines.Length == 0 ? 0 : _lineSel % lines.Length;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                var l = lines[i];
                sb.Append(i == _lineSel && !(mine && !Hand().IsEmpty) ? "> " : "  ").Append(ItemDefs.Get(l.Item)?.Name ?? "?").Append(" x").Append(l.Count).Append(": ").Append(l.Price).Append(" Batzen\n");
            }
            if (!open) { body = "Closed: the dealers' den opens in the programme"; }
            else if (owner == 0)
            {
                if (view.MyTable >= 0) body = $"You already run table {view.MyTable + 1}";
                else { body = "Free: claim it to sell your things"; _act = Act.Claim; _promptBody = "Claim this table"; }
            }
            else if (mine)
            {
                var hand = Hand();
                if (!hand.IsEmpty)
                {
                    _act = Act.Put;
                    int price = Price;
                    _promptBody = $"Put {ItemDefs.Get(hand.Id)?.Name} on the table for {price} Batzen";
                    sb.Append("Price: ").Append(price).Append(" Batzen (Use changes it)");
                }
                else if (lines.Length > 0) { _act = Act.TakeBack; _promptBody = "Take the last line back"; sb.Append("Hold an item to put it up"); }
                else { _act = Act.Free; _promptBody = "Give the table up"; sb.Append("Hold an item to put it up"); }
                body = sb.ToString().TrimEnd();
            }
            else if (lines.Length == 0) body = "Nothing on this table";
            else
            {
                var l = lines[_lineSel];
                _act = Act.BuyLine;
                _promptBody = $"Buy {ItemDefs.Get(l.Item)?.Name} ({l.Price} Batzen)";
                body = sb + $"You hold {svc.DenBatzen} Batzen";
            }
            if (mine && owner != 0 && _act != Act.Put && lines.Length == 0 && body.Length == 0) body = "Empty";
        }
        string text = head + "\n" + body;
        if (text == _shown) return;
        _shown = text;
        _head.Text = head;
        _body.Text = body;
    }

    public static Interaction? InteractionFor(FootPlayer p)
    {
        var d = Instance;
        if (d == null || d._kind == 0 || d._act == Act.None || d._promptBody.Length == 0) return null;
        var key = (PlayerInput.HintDevice, d._promptBody);
        if (key != d._promptKey || d._prompt.Length == 0)
        {
            d._promptKey = key;
            d._prompt = InputHints.Prompt(PlayerInput.InteractMount, d._promptBody) + (d._act is Act.BuyLine or Act.Put ? $"   {InputHints.Tag(PlayerInput.UseItem)} next" : "");
        }
        int piece = d.PieceOf(d._kind, d._index);
        return new Interaction(d._prompt, piece >= 0 && InteriorManager.Instance?.CurrentNode is { } node ? Outline.Piece(node, piece) : default);
    }

    public static bool TryUse(FootPlayer p)
    {
        var d = Instance;
        if (d == null || d._kind == 0 || FurconService.Instance is not { } svc) return false;
        d.Do(svc);
        return true;
    }

    private void Do(FurconService svc)
    {
        var view = svc.Den;
        switch (_act)
        {
            case Act.BuyStall:
            {
                var w = DenGoods.Sold(_index, svc.State.Halloween)[0];
                if (_items != null && _items.Inventory.Room(w.Item) < 1) { svc.Toast?.Invoke("Your pack is full."); return; }
                svc.AskDen(FurconService.DenBuyStall, _index, (int)w.Item, w.Price);
                break;
            }
            case Act.Claim: svc.AskDen(FurconService.DenClaim, _index); break;
            case Act.BuyLine:
            {
                var lines = view.LinesOf(_index).ToArray();
                if (lines.Length == 0) return;
                var l = lines[_lineSel % lines.Length];
                if (_items != null && _items.Inventory.Room(l.Item) < 1) { svc.Toast?.Invoke("Your pack is full."); return; }
                svc.AskDen(FurconService.DenBuy, _index, l.Id, l.Price);   // the price this player saw: a changed price refuses the buy
                break;
            }
            case Act.Put:
            {
                var hand = Hand();
                if (hand.IsEmpty || _items == null) return;
                int nonce = svc.NextDenNonce;
                if (_items.Inventory.TakePlain(hand.Id, 1) < 1) return;
                _pending[nonce] = (hand.Id, 1);
                svc.AskDen(FurconService.DenPut, _index, (int)hand.Id, 1, Price);
                break;
            }
            case Act.TakeBack:
            {
                var lines = view.LinesOf(_index).ToArray();
                if (lines.Length > 0) svc.AskDen(FurconService.DenTake, _index, lines[^1].Id);
                break;
            }
            case Act.Free: svc.AskDen(FurconService.DenFree, _index); break;
        }
        _since = LookEvery;
    }

    // ---- looking -----------------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        if (_kind != 0)
        {
            // Use steps: the next line on someone's table, the next price on your own
            bool use = PlayerInput.Held(PlayerInput.UseItem);
            if (use && !_useWas)
            {
                if (_act == Act.BuyLine) _lineSel++;
                else if (_act == Act.Put) _priceIdx = Array.IndexOf(DenRules.PriceLadder, DenRules.NextPrice(Price)) is var n and >= 0 ? n : 0;
                _since = LookEvery;
            }
            _useWas = use;
        }
        else _useWas = true;
        _since += delta;
        if (_since < LookEvery) return;
        _since = 0;
        Look();
    }

    private void Look()
    {
        var svc = FurconService.Instance;
        if (svc == null || _player() is not { } me || !IsInstanceValid(me) || !svc.State.On)
        {
            _kind = 0;
            _index = -1;
            _menu.Visible = false;
            return;
        }
        bool onSite = svc.Site is { } site && site.DistanceTo(me.Global) <= site.RadiusM;
        (int kind, int index) = LocateOverride?.Invoke() ?? (onSite ? Locate(me) : (0, -1));
        if (kind != _kind || index != _index) { _lineSel = 0; _pieceFor = -1; }
        _kind = kind;
        _index = index;
        _menu.Visible = kind != 0;
        if (kind == 0) { _act = Act.None; _promptBody = ""; return; }
        Plan(svc);
    }
}
