using System;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
// Disambiguate from UnityEngine.Resolution if a sibling partial's usings ever leak in (same as Plugin.RowMenu.cs).
using Resolution = Stellar.Abstractions.Domain.Resolution;

namespace Stellar.CombatMeter;

// Hide the main meter while a game marker panel is open AND overlaps it (S4). The game opens its marker panels at the right
// screen edge, where players keep the meter, and mod windows draw ABOVE game UI — so the panel ended up under the meter and
// was hard to use. Watched views (Z.UIMgr keys): 'main_place_window' (ground/scene markers — the Leader "Mark" pill and the
// game's team panel open it, Plugin.Lua.cs TogglePunctuate) and 'main_copy_punctuate_teammate' (teammate head markers).
//
// Mechanism: a TRANSIENT flag (_markPanelCovers) AND-ed into the main window's ShouldRender (Plugin.cs). It never touches
// SetVisible/SetVisiblePersist, SetRect or any pref, so the user's saved visibility, position, size and settings are exactly
// as they were when the panel closes. A ShouldRender hide deactivates the window root: uGUI raycasts skip it, and the
// framework's FrontWindowBlocks / drag hit-tests skip inactive windows (fw ff57b6c), so the hidden meter can't eat clicks
// meant for the panel. IsShown stays true (Visible + mounted), so the meter's own tick and Rect keep working while hidden.
//
// Cost (Plugin-Performance-Rules §7): 4 Hz, World phase only, only while the meter is shown. Closed panels = one tiny
// DoString of a once-compiled _G function (two IsActive calls) + one number read; no managed allocation. While a panel is
// open the Lua side measures ~10 nodes and bumps a version only when a rect changed; the four packed rect numbers are read
// only on a version change.
//
// Panel rect (screen px, BOTTOM-LEFT origin): the view's uiBinder nodes, each mapped local rect corners (rect.x/y/width/
// height, pivot-relative) → world (Transform:TransformPoint(Vector3), as map_area_default_sub_view.lua:161 does) → screen via the UI camera (Z.UIRoot.UICam:WorldToScreenPoint — the game's own UI→screen
// conversion, dungeon_settlement_pos_comp.lua:61; the game UI canvas is ScreenSpaceCamera, so world ≠ screen). The prefab
// isn't in our extracted resources, so two candidates are measured: A = 'node_punctuate' (the CanvasGroup both views toggle
// as "the panel" while placing), B = the union of known content widgets (close/delete buttons, the symbol grid / plan list).
// A full-screen-wide candidate is a container, not the panel, and is rejected (TryPanelScreenRect) — so a bad read never
// turns into "hide whenever the panel is open". Turn on the 'markpanel' diag switch (Plugin.Diag.cs) to log the rects.
public sealed partial class Plugin
{
    private const float MarkPanelPollS = 0.25f;   // ~4 Hz
    private float _markPanelAccum;
    private bool _markPanelCovers;                // read by the main window's ShouldRender (Plugin.cs)
    private double _markPanelVer = -1;            // last Lua-side rect version read
    private double _mpALo = -1, _mpAHi = -1, _mpBLo = -1, _mpBHi = -1;   // packed screen boxes (see PackBox in the chunk)

    private const string MpVerKey = "__stellar_cm_mp";
    private const string MpALoKey = "__stellar_cm_mp_alo", MpAHiKey = "__stellar_cm_mp_ahi";
    private const string MpBLoKey = "__stellar_cm_mp_blo", MpBHiKey = "__stellar_cm_mp_bhi";

    // Poll = one tiny chunk calling the compiled function (rawget: the game's strict _G would error on a missing global).
    private const string MarkPanelPollChunk = "local f=rawget(_G,'__stellar_cm_mppoll') if f then f() end";

    // Defines the poll once. __stellar_cm_mp: 0 = neither panel active; -1 = active but not measurable this poll (still
    // loading, binder missing, a node threw); >0 = version, bumped when a packed rect changed. Box packing (integers, exact
    // in a double): lo = x0*65536 + y0, hi = x1*65536 + y1, each clamped to 0..65535; -1 = nothing measured.
    // Every global is rawset (_G.__newindex drops plain new globals); no statement starts with '(' (KB Lua-Injection).
    // Binder entries are Lua tables for sub-binders (.Trans) and component userdata otherwise (.transform); each node is
    // measured under its own pcall so one unknown/odd node is skipped instead of failing the whole read.
    private const string MarkPanelDefineChunk =
        "pcall(function()" +
        " local L={main_place_window={'btn_close','group_num','group_list'}," +
        "  main_copy_punctuate_teammate={'btn_close','btn_del','btn_punctuate1','btn_punctuate2','btn_punctuate3'," +
        "   'btn_punctuate4','btn_punctuate5','btn_punctuate6'}}" +
        " local cur={-1,-1,-1,-1} local prev={-2,-2,-2,-2} local ver=0" +
        " local cam,x0,y0,x1,y1,p" +
        " local function q(v) v=math.floor(v+0.5) if v<0 then v=0 elseif v>65535 then v=65535 end return v end" +
        " local function ext(b,nm)" +
        "  local n=b[nm] if n==nil then return end" +
        "  local t if type(n)=='table' then t=n.Trans end if t==nil then t=n.transform end" +
        "  if t==nil or not t.gameObject.activeInHierarchy then return end" +
        "  local r=t.rect local rx,ry,rw,rh=r.x,r.y,r.width,r.height" +
        "  p.x=rx p.y=ry p.z=0 local a=cam:WorldToScreenPoint(t:TransformPoint(p))" +
        "  p.x=rx+rw p.y=ry+rh local c=cam:WorldToScreenPoint(t:TransformPoint(p))" +
        "  local ax,bx,ay,by=a.x,c.x,a.y,c.y" +
        "  if ax>bx then ax,bx=bx,ax end if ay>by then ay,by=by,ay end" +
        "  if x0==nil then x0,y0,x1,y1=ax,ay,bx,by else" +
        "   if ax<x0 then x0=ax end if ay<y0 then y0=ay end if bx>x1 then x1=bx end if by>y1 then y1=by end end" +
        " end" +
        " local function pk(i) if x0==nil then cur[i]=-1 cur[i+1]=-1 else" +
        "  cur[i]=q(x0)*65536+q(y0) cur[i+1]=q(x1)*65536+q(y1) end end" +
        " local function scan(k,v)" +
        "  cam=Z.UIRoot.UICam local b=v.uiBinder if p==nil then p=Vector3.New(0,0,0) end" +
        "  if cam==nil or b==nil then return false end" +
        "  x0=nil pcall(ext,b,'node_punctuate') pk(1)" +
        "  x0=nil for _,nm in ipairs(L[k]) do pcall(ext,b,nm) end pk(3)" +
        "  return true" +
        " end" +
        " rawset(_G,'__stellar_cm_mp',0)" +
        " rawset(_G,'__stellar_cm_mppoll',function()" +
        "  local m=Z.UIMgr local k='main_place_window'" +
        "  if not m:IsActive(k) then k='main_copy_punctuate_teammate'" +
        "   if not m:IsActive(k) then rawset(_G,'__stellar_cm_mp',0) return end end" +
        "  local v=m:GetView(k)" +
        "  local ok,good=false,false if v then ok,good=pcall(scan,k,v) end" +
        "  if not ok or not good then rawset(_G,'__stellar_cm_mp',-1) return end" +
        "  local ch=false for i=1,4 do if cur[i]~=prev[i] then ch=true prev[i]=cur[i] end end" +
        "  if ch then ver=ver+1" +
        "   rawset(_G,'__stellar_cm_mp_alo',cur[1]) rawset(_G,'__stellar_cm_mp_ahi',cur[2])" +
        "   rawset(_G,'__stellar_cm_mp_blo',cur[3]) rawset(_G,'__stellar_cm_mp_bhi',cur[4]) end" +
        "  rawset(_G,'__stellar_cm_mp',ver)" +
        " end)" +
        " end)";

    // Plugin.Tick.cs OnUpdate (every frame; does real work at ~4 Hz).
    private void TickMarkPanelOverlap(float dt)
    {
        _markPanelAccum += dt;
        if (_markPanelAccum < MarkPanelPollS) return;
        _markPanelAccum = 0f;

        // Only in the world, only while the meter is shown (a hidden meter can't cover anything), and only once its rect
        // is the real saved layout, not the (20,20) mount placeholder (Plugin.ModeGeometry.cs settle gate).
        if (_services.ClientState.Phase != GamePhase.World || !_mainWindow.IsShown || !_geomSettled || !_services.Lua.Ready)
        {
            SetMarkPanelCovers(false);
            return;
        }

        var lua = _services.Lua;
        lua.DoString(MarkPanelPollChunk);
        if (!lua.TryReadGlobalNumber(MpVerKey, out var ver))
        {
            // First use, or the globals were lost (Lua reset): (re)define, poll once more.
            lua.DoString(MarkPanelDefineChunk);
            lua.DoString(MarkPanelPollChunk);
            _markPanelVer = -1;
            if (!lua.TryReadGlobalNumber(MpVerKey, out ver)) { SetMarkPanelCovers(false); return; }
        }
        if (ver == 0) { _markPanelVer = -1; SetMarkPanelCovers(false); return; }   // no marker panel open
        if (ver < 0) return;   // open but not measurable this poll: keep the last verdict (never hide on a guess)

        if (ver != _markPanelVer)
        {
            _markPanelVer = ver;
            _mpALo = lua.TryReadGlobalNumber(MpALoKey, out var v1) ? v1 : -1;
            _mpAHi = lua.TryReadGlobalNumber(MpAHiKey, out var v2) ? v2 : -1;
            _mpBLo = lua.TryReadGlobalNumber(MpBLoKey, out var v3) ? v3 : -1;
            _mpBHi = lua.TryReadGlobalNumber(MpBHiKey, out var v4) ? v4 : -1;
            if (CmDiag.MarkPanel)
                _services.Log.Info($"[CombatMeter] [MarkPanel] v{ver} A={_mpALo}/{_mpAHi} B={_mpBLo}/{_mpBHi} screen={_services.Framework.ScreenWidth}x{_services.Framework.ScreenHeight}");
        }

        var fw = _services.Framework;
        if (!TryPanelScreenRect(_mpALo, _mpAHi, _mpBLo, _mpBHi, fw.ScreenWidth, fw.ScreenHeight, out var box))
        {
            SetMarkPanelCovers(false);   // no plausible rect → never hide just because a panel is open
            return;
        }
        var panel = ScreenBoxToCanvas(box, new Resolution(fw.ScreenWidth, fw.ScreenHeight),
            new Resolution(fw.CanvasWidth, fw.CanvasHeight));
        SetMarkPanelCovers(RectsOverlap(panel, _mainWindow.Rect));
    }

    private void SetMarkPanelCovers(bool covers)
    {
        if (covers)
        {
            // The meter's popovers are anchored to it — close them rather than leave them floating over the panel.
            // (Nothing can re-open them while the meter is hidden: their triggers live on the meter.)
            if (_rowMenuOpen) CloseRowMenu();
            if (_moreOpen) CloseMorePopover();
            if (_tipOpen) CloseDebuffTip();
        }
        if (covers == _markPanelCovers) return;
        _markPanelCovers = covers;
        if (CmDiag.MarkPanel) _services.Log.Info($"[CombatMeter] [MarkPanel] meter {(covers ? "hidden" : "restored")}");
    }

    // ---- pure geometry (unit-tested in MarkPanelOverlapTests) ----

    /// <summary>A screen-pixel box, BOTTOM-LEFT origin (Unity screen space), min/max corners.</summary>
    internal readonly record struct ScreenBox(float X0, float Y0, float X1, float Y1)
    {
        public float Width => X1 - X0;
        public float Height => Y1 - Y0;
    }

    /// <summary>A candidate wider than this share of the screen is a full-screen container, not the panel.</summary>
    internal const float MaxPanelScreenShare = 0.6f;

    /// <summary>Decodes a Lua-packed box (lo = x0*65536+y0, hi = x1*65536+y1). False for "nothing measured" (negative)
    /// or a degenerate box.</summary>
    internal static bool TryUnpackBox(double lo, double hi, out ScreenBox box)
    {
        box = default;
        if (lo < 0 || hi < 0 || double.IsNaN(lo) || double.IsNaN(hi)) return false;
        long l = (long)lo, h = (long)hi;
        box = new ScreenBox(l >> 16, l & 0xFFFF, h >> 16, h & 0xFFFF);
        return box.Width > 0f && box.Height > 0f;
    }

    /// <summary>True for a box that can be the panel itself: non-empty and not (near) full-screen wide.</summary>
    internal static bool PlausiblePanel(ScreenBox b, int screenW)
        => b.Width > 0f && b.Height > 0f && (screenW <= 0 || b.Width <= screenW * MaxPanelScreenShare);

    /// <summary>Picks the panel's screen box from the two candidates: A (the panel node) unioned with B (the content
    /// widgets) when A is plausible; else B alone when plausible; else false (unknown — the caller must not hide).</summary>
    internal static bool TryPanelScreenRect(double aLo, double aHi, double bLo, double bHi, int screenW, int screenH,
        out ScreenBox panel)
    {
        bool hasA = TryUnpackBox(aLo, aHi, out var a) && PlausiblePanel(a, screenW);
        bool hasB = TryUnpackBox(bLo, bHi, out var b) && PlausiblePanel(b, screenW);
        if (hasA && hasB)
            panel = new ScreenBox(Math.Min(a.X0, b.X0), Math.Min(a.Y0, b.Y0), Math.Max(a.X1, b.X1), Math.Max(a.Y1, b.Y1));
        else if (hasA) panel = a;
        else if (hasB) panel = b;
        else { panel = default; return false; }
        return true;
    }

    /// <summary>Screen px (bottom-left origin) → CANVAS UNITS (top-left origin, the space WindowRect uses), via the same
    /// conversion as the row menu (ScreenPointToCanvas: canvas units per screen px = canvas / screen).</summary>
    internal static WindowRect ScreenBoxToCanvas(ScreenBox b, Resolution screen, Resolution canvas)
    {
        var (left, top) = ScreenPointToCanvas(b.X0, b.Y1, screen, canvas);       // top-left = min X, max (bottom-up) Y
        var (right, bottom) = ScreenPointToCanvas(b.X1, b.Y0, screen, canvas);
        return new WindowRect(left, top, right - left, bottom - top);
    }

    /// <summary>True when the two rects share a positive area (edges that only touch don't count).</summary>
    internal static bool RectsOverlap(WindowRect a, WindowRect b)
        => a.Width > 0f && a.Height > 0f && b.Width > 0f && b.Height > 0f
        && a.X < b.X + b.Width && b.X < a.X + a.Width
        && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
}
