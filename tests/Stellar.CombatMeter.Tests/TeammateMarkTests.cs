using Xunit;

namespace Stellar.CombatMeter.Tests;

// Teammate head markers (Plugin.TeammateMark.cs / .Ui.cs): holder lookup, the click rule (own symbol again = remove,
// anything else = plain set, which the server turns into a move — the game's setMark never removes first), the Lua
// chunks (the ';' before a '(' statement, the TogglePunctuate bug class) and the row menu height with the MARK strip.
public class TeammateMarkTests
{
    private static long[] Holders(params (int type, long charId)[] marks)
    {
        var a = new long[Plugin.TeammateMarkCount + 1];
        foreach (var (t, c) in marks) a[t] = c;
        return a;
    }

    [Fact]
    public void MarkTypeOf_FindsTheHeldSymbol()
    {
        var h = Holders((2, 111L), (5, 222L));
        Assert.Equal(2, Plugin.MarkTypeOf(111L, h));
        Assert.Equal(5, Plugin.MarkTypeOf(222L, h));
        Assert.Equal(0, Plugin.MarkTypeOf(333L, h));
    }

    [Fact]
    public void MarkTypeOf_ZeroCharId_IsNeverAMatchForUnusedSlots()
        => Assert.Equal(0, Plugin.MarkTypeOf(0L, Holders()));

    [Theory]
    [InlineData(3, 3, true)]    // own symbol clicked again → toggle off
    [InlineData(3, 4, false)]   // another symbol → set (replaces own)
    [InlineData(0, 1, false)]   // no mark yet → set
    public void ClickRemovesMark_OnlyForTheTargetsOwnSymbol(int current, int clicked, bool removes)
        => Assert.Equal(removes, Plugin.ClickRemovesMark(current, clicked));

    [Fact]
    public void SetMarkChunk_CallsTheVmWithCharIdAndType_AndGuardsTheParenStatement()
    {
        var s = Plugin.SetMarkChunk(281474976710655L, 4);
        Assert.Contains("vm.AsyncSetTeammateMark(281474976710655,4,cs:CreateToken())", s);
        Assert.Contains("GetVM('scene_mark')", s);
        Assert.Contains("Rent(); (Z.CoroUtil).create_coro_xpcall(", s);   // ';' REQUIRED before a '(' statement
        Assert.DoesNotContain("RemoveTeammateMark", s);
    }

    [Fact]
    public void RemoveMarkChunk_CallsRemoveWithCharId()
    {
        var s = Plugin.RemoveMarkChunk(42L);
        Assert.Contains("vm.AsyncRemoveTeammateMark(42,cs:CreateToken())", s);
        Assert.Contains("Rent(); (Z.CoroUtil)", s);
    }

    [Fact]
    public void RowMenuHeight_WithoutStrip_IsUnchangedFormula()
    {
        // 2*(12+8) + 24 + 2 + 3*(28+2) = 156
        Assert.Equal(156f, Plugin.RowMenuHeight(3, markStrip: false));
    }

    [Fact]
    public void RowMenuHeight_StripAtTop_AddsBlockAndTrailingRuleWhenItemsFollow()
    {
        // The strip sits under the caption; any item after it (destructive or not) gets the trailing rule.
        float baseH = Plugin.RowMenuHeight(3, false);
        Assert.Equal(baseH + Plugin.MarkBlockH + 2f + Plugin.MarkTrailSepH, Plugin.RowMenuHeight(3, true));
        float oneH = Plugin.RowMenuHeight(1, false);
        Assert.Equal(oneH + Plugin.MarkBlockH + 2f + Plugin.MarkTrailSepH, Plugin.RowMenuHeight(1, true));
    }

    [Fact]
    public void RowMenuHeight_StripOnly_NoItems_NoTrailingRule()
        => Assert.Equal(2f * 20f + 24f + 2f + Plugin.MarkBlockH + 2f, Plugin.RowMenuHeight(0, true));
}
