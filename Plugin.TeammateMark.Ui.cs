using System;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;

namespace Stellar.CombatMeter;

// The row menu's MARK strip (approved prototype combatmeter-teammate-mark.html, option A; "Clear mark" line dropped by the
// user 2026-12-03 — the target's highlighted symbol toggles off instead). Shown only while _rowMenuMarkCharId != 0 (leader,
// in a dungeon, party row — Plugin.TeammateMark.cs MarkableCharId). Layout: separator, caption row (bold UPPERCASE "MARK"
// left, muted "head marker" right), then six 28 px round symbol buttons; a second separator follows when destructive
// items (Kick) come after it, so they stay last.
// Symbol states: the target's own symbol = accent wash + 1.5 px accent ring; a symbol on ANOTHER player = the game's green
// tick at its top-right (overlay layer, click-through); hover = lighter fill. The symbols are the game's REAL sprites
// (Z.Global.SceneTeamMarkIconList, loaded through IGameAssets.LoadByPath — cached by path, null while loading).
public sealed partial class Plugin
{
    private const float RowMenuMarkW   = 224f;   // the prototype's popover width while the strip shows (6×28 + 5×4 + pads)
    private const float MarkSymbolSide = 28f;
    private const float MarkGlyph      = 18f;
    private const float MarkStripGap   = 4f;
    private const float MarkCaptionH   = 16f;
    private const float MarkTickW      = 8f, MarkTickH = 10f;
    // Vertical budget of the strip block (one Column child of the menu): 2 pad + 1 rule + 4 + caption + 4 + strip + 2 pad.
    internal const float MarkBlockH    = 2f + 1f + 4f + MarkCaptionH + 4f + MarkSymbolSide + 2f;
    // The separator under the strip when destructive items follow (inside the same block, so no extra column gap).
    internal const float MarkTrailSepH = 2f + 1f + 2f;

    private static readonly string[] MarkSpritePaths =
    {
        "",
        "ui/atlas/hud/base/punctuate/img_punctuate_symbol01", "ui/atlas/hud/base/punctuate/img_punctuate_symbol02",
        "ui/atlas/hud/base/punctuate/img_punctuate_symbol03", "ui/atlas/hud/base/punctuate/img_punctuate_symbol04",
        "ui/atlas/hud/base/punctuate/img_punctuate_symbol05", "ui/atlas/hud/base/punctuate/img_punctuate_symbol06",
    };
    // The game panel's dark round symbol well, and its hover (prototype .sym / .sym.hov). Fixed: they frame fixed-colour art.
    private static readonly ColorRgba MarkWellFill  = Rgb(0x0b0d0f);
    private static readonly ColorRgba MarkWellHover = Rgb(0x2a3136);

    // Pre-drawn tick heights (tools/icons/gen-mark-tick.py HEIGHTS) for the 10-unit slot at 0.75 / 1 / 1.5 px per unit + 2x.
    private static readonly int[] MarkTickHeights = { 8, 10, 15, 20 };
    private readonly byte[]?[] _markTickPng = new byte[]?[MarkTickHeights.Length];
    private byte[]? _markTickNow;   // the size picked for this open (reference-stable → no re-bake)

    private long _rowMenuMarkCharId;   // the row's charId when the strip shows, else 0
    private int _rowMenuMarkOwn;       // the symbol that player holds at open (0 = none)
    private int _rowMenuSplit;         // items [0, split) above the strip, [split, count) (destructive) below
    private readonly UvRect[] _markUv = new UvRect[TeammateMarkCount + 1];
    private readonly HoverFlag[] _markHover = NewHoverFlags(TeammateMarkCount + 1);

    private bool RowMenuMarkOn => _rowMenuMarkCharId != 0;
    private float RowMenuShellW => RowMenuMarkOn ? RowMenuMarkW : RowMenuW;

    // Snapshot the strip state for this open (never per refresh): the target's own symbol, hovers reset, tick size picked.
    private void PrepareRowMenuMark(long charId)
    {
        _rowMenuMarkCharId = charId;
        _rowMenuMarkOwn = MarkTypeOf(charId, _markHolder);
        for (int t = 0; t < _markHover.Length; t++) _markHover[t].On = false;
        if (charId == 0) return;
        var fw = _services.Framework;
        float pxPerUnit = fw.CanvasWidth > 0 && fw.ScreenWidth > 0 ? (float)fw.ScreenWidth / fw.CanvasWidth : 1f;
        int idx = PickIconSizeIndex(MarkTickH * pxPerUnit, MarkTickHeights);
        _markTickNow = _markTickPng[idx] ??= ReadRowMenuIcon($"mark-tick_{MarkTickHeights[idx]}.png");
    }

    // A symbol held by someone other than this row's player → the green "in use" tick.
    private bool MarkUsedElsewhere(int t) => _markHolder[t] != 0 && _markHolder[t] != _rowMenuMarkCharId;

    /// <summary>Popover height (canvas units, window margins included) for the row menu's content. Pure — RowMenuHeightTests.</summary>
    internal static float RowMenuHeight(int itemCount, bool markStrip, int dangerCount)
    {
        float h = 2f * (PopoverMargin + RowMenuPad) + RowMenuCaptionH + RowMenuItemGap
                  + itemCount * (RowMenuItemH + RowMenuItemGap);
        if (markStrip) h += MarkBlockH + RowMenuItemGap + (dangerCount > 0 ? MarkTrailSepH : 0f);
        return h;
    }

    private HudElement BuildMarkBlock()
    {
        var symbols = new HudElement[1 + TeammateMarkCount];
        symbols[0] = new SpacerElement(2f, MarkSymbolSide);   // + the row gap = the prototype's 6 px left inset
        for (int t = 1; t <= TeammateMarkCount; t++)
        {
            int type = t;   // capture a copy per closure
            // Ring width is an init-only property → the "this player's symbol" look is its own variant (SDL §6: swap the
            // whole control, never a Conditional inside a bubble). Hover flag shared: only one variant is ever shown.
            symbols[t] = new ConditionalElement(() => _rowMenuMarkOwn == type, MarkSymbolButton(type, own: true), MarkSymbolButton(type, own: false));
        }
        return new ColumnElement(new HudElement[]
        {
            new SpacerElement(0f, 2f),
            MarkRule(),
            new SpacerElement(0f, 4f),
            new RowElement(new HudElement[]
            {
                new SpacerElement(8f, MarkCaptionH),
                new TextElement(MarkCaption, Color: () => TextColor(), NoWrap: true, FontSize: 11) { Bold = true },
                new SpacerElement(0f),   // flexible: pushes the hint to the right edge
                new TextElement(() => _loc.T("menu.markHint"), Color: () => MutedColor(), NoWrap: true, FontSize: 11) { RichEmoji = true },
                new SpacerElement(8f, MarkCaptionH),
            }, Gap: 0.01f),
            new SpacerElement(0f, 4f),
            new RowElement(symbols, Gap: MarkStripGap),
            new SpacerElement(0f, 2f),
            new ConditionalElement(() => _rowMenuSplit < _rowMenuItems.Count, new ColumnElement(new HudElement[]
            {
                new SpacerElement(0f, 2f), MarkRule(), new SpacerElement(0f, 2f),
            }, Gap: 0.01f)),
        }, Gap: 0.01f);
    }

    // The prototype's .sep: a 1 px faint rule inset 2 px each side.
    private static HudElement MarkRule() => new RowElement(new HudElement[]
    {
        new SpacerElement(2f, 1f), new CellElement(new SeparatorElement(), Weight: 1f), new SpacerElement(2f, 1f),
    }, Gap: 0.01f);

    // One 28 px round symbol button: Cell(28) → round Bubble (r13) → Bare Selectable → LayerStack [centred 18 px game
    // sprite | click-through tick overlay at the top-right]. Same shell as the house IconButton (Plugin.Style.Controls.cs).
    private HudElement MarkSymbolButton(int t, bool own)
    {
        var hover = _markHover[t];
        var glyph = new LayerStackElement(
            new RowElement(new HudElement[]
            {
                new SpacerElement(0f, MarkSymbolSide),
                new GameTextureElement(() => _services.GameAssets.LoadByPath(MarkSpritePaths[t], out _markUv[t]),
                    (int)MarkGlyph, (int)MarkGlyph, () => _markUv[t]),
            }, Gap: 0.01f, Justify: RowJustify.Center),
            new StackLayer(new ColumnElement(new HudElement[]
            {
                new RowElement(new HudElement[]
                {
                    new SpacerElement(MarkSymbolSide - MarkTickW - 1f, MarkTickH),   // right: 1 px, top: 0 (prototype)
                    new ImageElement(() => _markTickNow, (int)MarkTickW, (int)MarkTickH) { Live = true },
                }, Gap: 0.01f),
            }, Gap: 0.01f)) { Visible = () => MarkUsedElsewhere(t) });
        return new CellElement(new BubbleElement(new SelectableElement(glyph, OnClick: () => OnMarkSymbolClick(t))
            { Bare = true, OnHover = over => hover.On = over })
        {
            FillColorFn = own ? () => Fade(Over(AccentColor() with { A = SelectedWashMix }, Menu.MenuBackground))
                              : () => Fade(hover.On ? MarkWellHover : MarkWellFill),
            OutlineColorFn = own ? () => Fade(AccentColor()) : () => Fade(TextColor() with { A = 0.18f }),
            OutlineWidth = own ? 1.5f : 0f,
            CornerRadius = RoundRadius(MarkSymbolSide), PaddingX = 0f, PaddingY = 0f, MaxWidth = MarkSymbolSide,
        }, Width: MarkSymbolSide);
    }

    // "MARK" — upper-cased once per language (the catalog holds the sentence-case word), like LeaderCaption.
    private string _markCaption = "";
    private string? _markCaptionLang;

    private string MarkCaption()
    {
        string lang = _loc.Language;
        if (!ReferenceEquals(lang, _markCaptionLang))
        {
            _markCaptionLang = lang;
            _markCaption = _loc.T("menu.mark").ToUpperInvariant();
        }
        return _markCaption;
    }
}
