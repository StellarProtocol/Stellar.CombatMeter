using System;
using Stellar.Abstractions.Domain;
using Xunit;

namespace Stellar.CombatMeter.Tests;

// Marker-panel overlap (Plugin.MarkPanelOverlap.cs): the game's S4 marker panels open at the right screen edge under the
// meter; the meter hides only while a panel rect it can TRUST overlaps it. These pin the Lua box unpacking, the candidate
// pick (a full-screen container is never taken as the panel — no "hide whenever open" fallback), the screen px (bottom-left)
// → canvas units (top-left) conversion, and the overlap test.
public class MarkPanelOverlapTests
{
    private static double Lo(int x0, int y0) => x0 * 65536.0 + y0;
    private static double Hi(int x1, int y1) => x1 * 65536.0 + y1;

    private static void Close(float expected, float actual)
        => Assert.True(Math.Abs(expected - actual) < 0.05f, $"expected {expected}, got {actual}");

    // ---- unpack ----

    [Fact]
    public void TryUnpackBox_DecodesPackedCorners()
    {
        Assert.True(Plugin.TryUnpackBox(Lo(2000, 300), Hi(2500, 1100), out var b));
        Assert.Equal(2000f, b.X0); Assert.Equal(300f, b.Y0);
        Assert.Equal(2500f, b.X1); Assert.Equal(1100f, b.Y1);
    }

    [Theory]
    [InlineData(-1, -1)]
    [InlineData(-1, 100)]
    public void TryUnpackBox_NothingMeasured_IsFalse(double lo, double hi)
        => Assert.False(Plugin.TryUnpackBox(lo, hi, out _));

    [Fact]
    public void TryUnpackBox_DegenerateBox_IsFalse()
        => Assert.False(Plugin.TryUnpackBox(Lo(100, 100), Hi(100, 400), out _));   // zero width

    // ---- candidate pick ----

    [Fact]
    public void TryPanelScreenRect_UnionsPanelNodeAndContent()
    {
        Assert.True(Plugin.TryPanelScreenRect(Lo(2100, 400), Hi(2500, 1000), Lo(2080, 420), Hi(2520, 1050),
            2560, 1440, out var p));
        Assert.Equal(2080f, p.X0); Assert.Equal(400f, p.Y0);
        Assert.Equal(2520f, p.X1); Assert.Equal(1050f, p.Y1);
    }

    [Fact]
    public void TryPanelScreenRect_FullScreenPanelNode_FallsBackToContent()
    {
        // node_punctuate turned out to be a full-screen container → use the content widgets only.
        Assert.True(Plugin.TryPanelScreenRect(Lo(0, 0), Hi(2560, 1440), Lo(2080, 420), Hi(2520, 1050),
            2560, 1440, out var p));
        Assert.Equal(2080f, p.X0); Assert.Equal(2520f, p.X1);
    }

    [Fact]
    public void TryPanelScreenRect_ContentMissing_UsesPanelNode()
    {
        Assert.True(Plugin.TryPanelScreenRect(Lo(2100, 400), Hi(2500, 1000), -1, -1, 2560, 1440, out var p));
        Assert.Equal(2100f, p.X0); Assert.Equal(2500f, p.X1);
    }

    [Fact]
    public void TryPanelScreenRect_NothingPlausible_IsFalse()
    {
        // Both full-screen wide (or missing) → unknown; the caller must NOT hide.
        Assert.False(Plugin.TryPanelScreenRect(Lo(0, 0), Hi(2560, 1440), Lo(0, 0), Hi(2000, 1440), 2560, 1440, out _));
        Assert.False(Plugin.TryPanelScreenRect(-1, -1, -1, -1, 2560, 1440, out _));
    }

    // ---- screen px (bottom-left) → canvas units (top-left) ----

    [Fact]
    public void ScreenBoxToCanvas_AtReference_FlipsYOnly()
    {
        var r = Plugin.ScreenBoxToCanvas(new Plugin.ScreenBox(2000f, 300f, 2500f, 1100f),
            new Resolution(2560, 1440), new Resolution(2560, 1440));
        Close(2000f, r.X); Close(340f, r.Y);       // top = 1440 - 1100
        Close(500f, r.Width); Close(800f, r.Height);
    }

    [Fact]
    public void ScreenBoxToCanvas_BelowReference_ScalesToCanvasUnits()
    {
        // 1920x1080 screen, 2560x1440 canvas (scaleFactor 0.75) → 4/3 canvas units per screen px.
        var r = Plugin.ScreenBoxToCanvas(new Plugin.ScreenBox(1500f, 225f, 1875f, 825f),
            new Resolution(1920, 1080), new Resolution(2560, 1440));
        Close(2000f, r.X); Close(340f, r.Y);
        Close(500f, r.Width); Close(800f, r.Height);
    }

    // ---- overlap ----

    [Fact]
    public void RectsOverlap_Intersecting_IsTrue()
        => Assert.True(Plugin.RectsOverlap(new WindowRect(2000, 340, 500, 800), new WindowRect(2099, 664, 460, 360)));

    [Fact]
    public void RectsOverlap_Separate_IsFalse()
        => Assert.False(Plugin.RectsOverlap(new WindowRect(2000, 340, 500, 300), new WindowRect(100, 664, 460, 360)));

    [Fact]
    public void RectsOverlap_TouchingEdges_IsFalse()
        => Assert.False(Plugin.RectsOverlap(new WindowRect(0, 0, 100, 100), new WindowRect(100, 0, 100, 100)));

    [Fact]
    public void RectsOverlap_EmptyMeterRect_IsFalse()
        => Assert.False(Plugin.RectsOverlap(new WindowRect(0, 0, 100, 100), default));
}
