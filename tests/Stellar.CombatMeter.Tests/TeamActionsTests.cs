using Xunit;

namespace Stellar.CombatMeter.Tests;

public class TeamActionsTests
{
    private const long Leader = 1001, Member = 2002;

    [Fact]
    public void RequestLeader_ShowsOnLeaderRow_WhenInPartyAndNotLeader()
        => Assert.True(Plugin.CanRequestLeader(Leader, selfInParty: true, selfIsLeader: false, leaderCharId: Leader));

    [Fact]
    public void RequestLeader_HiddenOnNonLeaderRow()
        => Assert.False(Plugin.CanRequestLeader(Member, selfInParty: true, selfIsLeader: false, leaderCharId: Leader));

    [Fact]
    public void RequestLeader_HiddenWhenIAmTheLeader()
        => Assert.False(Plugin.CanRequestLeader(Leader, selfInParty: true, selfIsLeader: true, leaderCharId: Leader));

    [Fact]
    public void RequestLeader_HiddenWhenNotInParty()
        => Assert.False(Plugin.CanRequestLeader(Leader, selfInParty: false, selfIsLeader: false, leaderCharId: Leader));

    [Fact]
    public void RequestLeader_HiddenWhileLeaderUnknown()
        => Assert.False(Plugin.CanRequestLeader(0, selfInParty: true, selfIsLeader: false, leaderCharId: 0));

    [Fact]
    public void RequestLeaderChunk_DrivesAsyncApplyBeLeaderInsideCoroShell()
    {
        var s = Plugin.RequestLeaderChunk;
        Assert.StartsWith("pcall(function() (Z.CoroUtil).create_coro_xpcall(function()", s);
        Assert.Contains("vm.AsyncApplyBeLeader(cs:CreateToken())", s);
        Assert.Contains("(Z.CancelSource).Rent()", s);
        Assert.DoesNotContain("team_data", s);   // the ID card's DataMgr pre-check is a poisoning hazard
        Assert.EndsWith("end, function() end)() end)", s);
    }
}
