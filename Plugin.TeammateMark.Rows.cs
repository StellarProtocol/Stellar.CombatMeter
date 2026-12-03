using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;

namespace Stellar.CombatMeter;

// Teammate head mark on the meter rows (approved prototype combatmeter-teammate-mark.html, "Mark badge on meter rows"):
// each player's current symbol sits in a fixed 18 px slot right after their name (fw 2.39.0 MeterRowElement.ReserveNameBadge
// + MeterRowData.NameBadge), so names never shift. Shown to EVERYONE, not only the leader. Marks only exist in dungeons, so
// outside one the slot is simply empty. Look › Row › "Show teammate marks on rows" (per view, default on); off = no slot.
//
// Cost: the marks are read with the once-compiled Lua poll (Plugin.TeammateMark.cs PollTeammateMarks — one tiny DoString +
// one number read; the six holder globals are read only when the Lua-side version moved) every OTHER snapshot tick (~5 Hz),
// only while the meter window is shown and the shown view has the toggle on. Per row: a 6-entry array scan, no allocation.
// The symbol sprites come from IGameAssets.LoadByPath (cached by path; null while loading → retried on the next row build)
// and are kept here, so a steady row hands the framework the same texture reference and the framework re-binds nothing.
public sealed partial class Plugin
{
    private readonly object?[] _markBadgeTex = new object?[TeammateMarkCount + 1];
    private readonly UvRect[] _markBadgeUv = new UvRect[TeammateMarkCount + 1];
    private bool _markRowPollSkip;   // halves the ~10 Hz snapshot tick to the ~5 Hz mark poll

    // Called from RebuildSnapshots while the meter window is shown, BEFORE the rows are rebuilt (so a fresh mark shows the
    // same tick it is read).
    private void TickRowMarks()
    {
        if (!ActiveToggles().TeammateMark) return;   // the shown view reserves no slot → nothing to read
        _markRowPollSkip = !_markRowPollSkip;
        if (_markRowPollSkip) return;
        PollTeammateMarks();
    }

    // ReserveNameBadge polls (fw, per row per refresh): one field read each. List rows follow the List look; party rows the
    // party view in use (5 or 20), as BuildRowData picks its toggles.
    private bool ListMarkSlot() => ListToggles.TeammateMark;
    private bool PartyMarkSlot() => (IsRaid20View ? Party20Toggles : Party5Toggles).TeammateMark;

    // Fills the row's name-side badge with the player's current symbol, or leaves it empty.
    private void ApplyRowMark(EntityId id, MeterElementToggles toggles, ref MeterRowData row)
    {
        if (!toggles.TeammateMark || !_markInDungeon || !id.IsPlayer) return;
        int t = MarkTypeOf(id.Value >> 16, _markHolder);   // same charId mapping as the row menu (Plugin.TeammateMark.cs)
        if (t == 0) return;
        var tex = _markBadgeTex[t] ??= _services.GameAssets.LoadByPath(MarkSpritePaths[t], out _markBadgeUv[t]);
        if (tex == null) return;   // still loading: the slot stays empty until a later row build finds it
        row.NameBadge = tex;
        row.NameBadgeUv = _markBadgeUv[t];
    }
}
