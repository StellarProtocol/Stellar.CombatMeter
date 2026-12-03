using System.Globalization;
using Stellar.Abstractions.Domain;

namespace Stellar.CombatMeter;

// Season-4 teammate head markers (approved prototype combatmeter-teammate-mark.html, option A, 2026-12-03): the leader
// right-clicks a party row → the row menu's MARK strip sets / toggles off one of the game's 6 head symbols on that player.
// Mirrors the game's own panel (release_4.7 ui/view/main_copy_punctuate_teammate_view.lua):
//   • allowed only for the party LEADER inside a DUNGEON stage (the game closes its panel otherwise — onTeamRefresh);
//   • target = yourself or a member of the team (isSelectableChar);
//   • a "move" (a symbol already on someone else, picked for this player) is a PLAIN AsyncSetTeammateMark — setMark never
//     removes the old holder first; the server moves the symbol. Removing = AsyncRemoveTeammateMark(charId).
// Our one addition (user design): clicking the target's CURRENT symbol again removes it (the game's setMark just no-ops).
//
// State comes from scene_mark VM GetTeammateMarks() (charId → {markType 1..6}) through ONE compiled `_G` function
// (KB Lua-Injection "compile once"): it writes the holder charId per symbol into numeric globals + an in-dungeon flag and
// bumps a version number only when something changed, so a read is one number unless the marks moved. Today it runs once
// per menu open (the menu is the only consumer).
public sealed partial class Plugin
{
    internal const int TeammateMarkCount = 6;

    // index 1..6 → charId currently holding that symbol (0 = unused); index 0 unused. Main thread only.
    private readonly long[] _markHolder = new long[TeammateMarkCount + 1];
    private bool _markInDungeon;
    private double _markVer = -1;

    private const string MarkVerKey   = "__stellar_cm_tm_ver";
    private const string MarkDngKey   = "__stellar_cm_tm_dng";
    private static readonly string[] MarkHolderKeys =
        { "", "__stellar_cm_tm1", "__stellar_cm_tm2", "__stellar_cm_tm3", "__stellar_cm_tm4", "__stellar_cm_tm5", "__stellar_cm_tm6" };

    // Poll = one tiny chunk calling the compiled function (rawget: the game's strict _G would error on a missing global).
    private const string MarkPollChunk = "local f=rawget(_G,'__stellar_cm_tmpoll') if f then f() end";

    // Defines the poll function once. `cur`/`prev` and `scan` are created here, never per poll (no Lua garbage per
    // call). Every global is rawset: the game's _G.__newindex silently drops plain new globals (KB Lua-Injection §3).
    // No statement starts with '(' (the "continues the previous call" trap). GetTeammateMarks / IsDungeonStage are
    // dot-calls, as the game's own view makes them.
    private const string MarkDefineChunk =
        "pcall(function()" +
        " local cur={0,0,0,0,0,0,0} local prev={-1,-1,-1,-1,-1,-1,-1}" +
        " local function scan()" +
        "  local vm=Z.VMMgr.GetVM('scene_mark')" +
        "  if vm then for cid,mi in pairs(vm.GetTeammateMarks() or {}) do" +
        "   local t=mi and mi.markType if type(t)=='number' and t>=1 and t<=6 then cur[t]=cid end end end" +
        "  if Z.StageMgr.IsDungeonStage() then cur[7]=1 end" +
        " end" +
        " rawset(_G,'__stellar_cm_tm_ver',0)" +
        " rawset(_G,'__stellar_cm_tmpoll',function()" +
        "  for i=1,7 do cur[i]=0 end" +
        "  pcall(scan)" +
        "  local ch=false for i=1,7 do if cur[i]~=prev[i] then ch=true prev[i]=cur[i] end end" +
        "  if ch then for i=1,6 do rawset(_G,'__stellar_cm_tm'..i,cur[i]) end" +
        "   rawset(_G,'__stellar_cm_tm_dng',cur[7]==1)" +
        "   rawset(_G,'__stellar_cm_tm_ver',(rawget(_G,'__stellar_cm_tm_ver') or 0)+1) end" +
        " end)" +
        " end)";

    // Runs the poll and refreshes _markHolder / _markInDungeon when the Lua-side version moved. Cost when unchanged:
    // one DoString of a one-liner + one number read, no managed allocation.
    private void PollTeammateMarks()
    {
        var lua = _services.Lua;
        if (!lua.Ready) { ClearTeammateMarks(); return; }
        lua.DoString(MarkPollChunk);
        if (!lua.TryReadGlobalNumber(MarkVerKey, out var ver))
        {
            // First use, or the globals were lost (Lua reset): (re)define, poll once more.
            lua.DoString(MarkDefineChunk);
            lua.DoString(MarkPollChunk);
            _markVer = -1;
            if (!lua.TryReadGlobalNumber(MarkVerKey, out ver)) { ClearTeammateMarks(); return; }
        }
        if (ver == _markVer) return;
        _markVer = ver;
        for (int t = 1; t <= TeammateMarkCount; t++)
            _markHolder[t] = lua.TryReadGlobalNumber(MarkHolderKeys[t], out var cid) ? (long)cid : 0L;
        _markInDungeon = lua.TryReadGlobalBool(MarkDngKey, out var dng) && dng;
    }

    private void ClearTeammateMarks()
    {
        for (int t = 0; t < _markHolder.Length; t++) _markHolder[t] = 0;
        _markInDungeon = false;
        _markVer = -1;
    }

    // charId a leader may mark from this row, else 0. Same charId mapping as the row menu's Kick / Transfer Leader
    // (Plugin.TeamActions.cs: EntityId.Value >> 16), and the game's isSelectableChar (self or a team member).
    private long MarkableCharId(EntityId e)
    {
        if (!e.IsPlayer || !_services.PartySnapshot.IsLeader) return 0;
        PollTeammateMarks();   // fresh marks + dungeon flag for this open (synchronous, cheap)
        if (!_markInDungeon) return 0;
        bool self = e == _services.CombatSnapshot.LocalEntityId;
        return self || IsInParty(e) ? e.Value >> 16 : 0;
    }

    // Symbol button click: the target's own symbol again → remove (toggle off); anything else → plain set (moves it).
    private void OnMarkSymbolClick(int markType)
    {
        long charId = _rowMenuMarkCharId;
        CloseRowMenu();
        if (charId == 0) return;
        _services.Lua.DoString(ClickRemovesMark(MarkTypeOf(charId, _markHolder), markType)
            ? RemoveMarkChunk(charId) : SetMarkChunk(charId, markType));
    }

    // ---- pure helpers (unit-tested in TeammateMarkTests) ----

    /// <summary>The symbol (1..6) <paramref name="charId"/> currently holds, or 0.</summary>
    internal static int MarkTypeOf(long charId, long[] holderByType)
    {
        if (charId == 0) return 0;
        for (int t = 1; t < holderByType.Length; t++) if (holderByType[t] == charId) return t;
        return 0;
    }

    /// <summary>Clicking the symbol the target already has removes it; any other symbol sets (or moves) it.</summary>
    internal static bool ClickRemovesMark(int targetCurrent, int clicked) => targetCurrent != 0 && targetCurrent == clicked;

    // Fire-and-forget async VM calls, shaped like LeaderConvene (create_coro_xpcall(...)() driver) plus the KB rule to
    // recycle the CancelSource exactly once. ⚠️ The ';' after Rent() is REQUIRED: the next statement starts with '(' and
    // would otherwise be parsed as a call on Rent()'s result (the bug that shipped in TogglePunctuate).
    internal static string SetMarkChunk(long charId, int markType)
        => MarkCallChunk("vm.AsyncSetTeammateMark(" + Num(charId) + "," + markType.ToString(CultureInfo.InvariantCulture) + ",cs:CreateToken())");

    internal static string RemoveMarkChunk(long charId)
        => MarkCallChunk("vm.AsyncRemoveTeammateMark(" + Num(charId) + ",cs:CreateToken())");

    private static string MarkCallChunk(string call)
        => "pcall(function() local vm=(Z.VMMgr).GetVM('scene_mark') if not vm then return end" +
           " local cs=(Z.CancelSource).Rent();" +
           " (Z.CoroUtil).create_coro_xpcall(function() " + call + " cs:Recycle() end, function() cs:Recycle() end)() end)";

    private static string Num(long v) => v.ToString(CultureInfo.InvariantCulture);
}
