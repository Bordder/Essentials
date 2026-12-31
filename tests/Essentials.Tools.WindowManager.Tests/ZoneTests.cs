using Essentials.Tools.WindowManager.Logic;

namespace Essentials.Tools.WindowManager.Tests;

public class ZoneTests
{
    private static readonly PixelRect Screen = new(0, 0, 1920, 1040);

    private static ZoneNode Thirds()
    {
        var root = new ZoneNode();
        root.SplitZone(0, SplitKind.Columns, 1 / 3d);
        root.SplitZone(1, SplitKind.Columns, 0.5);
        return root;
    }

    [Fact]
    public void Splitting_makes_zones_in_reading_order()
    {
        var root = new ZoneNode();
        Assert.True(root.SplitZone(0, SplitKind.Columns, 0.6));
        Assert.True(root.SplitZone(1, SplitKind.Rows, 0.5));
        Assert.Equal(
            [new PixelRect(0, 0, 1152, 1040), new(1152, 0, 768, 520), new(1152, 520, 768, 520)],
            root.PixelZones(Screen, 0));
    }

    [Fact]
    public void Zones_touch_without_cracks_when_the_screen_does_not_divide_evenly()
    {
        var zones = Thirds().PixelZones(new PixelRect(-1366, 7, 1366, 728), 0);
        Assert.Equal(-1366, zones[0].X);
        Assert.Equal(zones[0].Right, zones[1].X);
        Assert.Equal(zones[1].Right, zones[2].X);
        Assert.Equal(0, zones[2].Right);
    }

    [Fact]
    public void The_gap_is_the_same_between_zones_and_at_the_edges()
    {
        var root = new ZoneNode();
        root.SplitZone(0, SplitKind.Columns, 0.5);
        var zones = root.PixelZones(Screen, 9);
        Assert.Equal(9, zones[0].X);
        Assert.Equal(9, zones[0].Y);
        Assert.Equal(9, zones[1].X - zones[0].Right);
        Assert.Equal(1920 - 9, zones[1].Right);
        Assert.Equal(1040 - 9, zones[1].Bottom);
    }

    [Fact]
    public void Removing_a_zone_gives_its_space_to_the_one_beside_it()
    {
        var root = Thirds();
        Assert.True(root.RemoveZone(2));
        var zones = root.PixelZones(Screen, 0);
        Assert.Equal(2, zones.Count);
        Assert.Equal(new PixelRect(640, 0, 1280, 1040), zones[1]);
    }

    [Fact]
    public void The_last_zone_stays() => Assert.False(new ZoneNode().RemoveZone(0));

    [Fact]
    public void There_is_never_a_tenth_zone()
    {
        var root = new ZoneNode();
        for (var i = 0; i < 8; i++) Assert.True(root.SplitZone(i, i % 2 == 0 ? SplitKind.Rows : SplitKind.Columns, 0.5));
        Assert.False(root.SplitZone(0, SplitKind.Rows, 0.5));
        Assert.Equal(9, root.Zones().Count);
    }

    [Fact]
    public void A_zone_too_thin_to_use_is_not_split()
    {
        var root = new ZoneNode();
        root.SplitZone(0, SplitKind.Columns, ZoneNode.Smallest);
        Assert.False(root.SplitZone(0, SplitKind.Columns, 0.5));
        Assert.True(root.SplitZone(0, SplitKind.Rows, 0.5));
    }

    [Fact]
    public void A_divider_stops_before_it_crushes_a_zone_further_in()
    {
        var root = Thirds();
        var divider = root.Dividers()[0];
        divider.MoveTo(0.99);
        Assert.All(root.Zones(), zone => Assert.True(zone.Width >= ZoneNode.Smallest - 1e-9));
        divider.MoveTo(0);
        Assert.Equal(ZoneNode.Smallest, root.Zones()[0].Width, 6);
    }

    [Theory]
    [InlineData(0.34, 1 / 3d)]
    [InlineData(0.495, 0.5)]
    [InlineData(0.42, 0.42)]
    [InlineData(0.4237, 0.42)]
    public void Dragging_catches_on_common_fractions_and_whole_percents(double at, double expected) =>
        Assert.Equal(expected, ZoneNode.Magnet(at), 6);

    [Fact]
    public void Damaged_layouts_from_the_settings_file_are_repaired()
    {
        var root = new ZoneNode { Split = SplitKind.Columns, At = double.NaN, First = new ZoneNode(), Second = null };
        root.Repair();
        Assert.Single(root.Zones());

        var wild = new ZoneNode { Split = SplitKind.Rows, At = 7, First = new ZoneNode(), Second = new ZoneNode() };
        wild.Repair();
        Assert.All(wild.Zones(), zone => Assert.InRange(zone.Height, ZoneNode.Smallest - 1e-9, 1));
    }

    [Fact]
    public void A_copy_does_not_share_anything()
    {
        var root = Thirds();
        var copy = root.Clone();
        copy.RemoveZone(0);
        Assert.Equal(3, root.Zones().Count);
    }

    [Fact]
    public void The_zone_under_the_pointer_wins_even_inside_a_gap()
    {
        var zones = Thirds().PixelZones(Screen, 20);
        Assert.Equal(1, ZonePicker.At(zones, 960, 500));
        Assert.Equal(0, ZonePicker.At(zones, 0, 0));
        Assert.Equal(2, ZonePicker.At(zones, 5000, 500));
    }

    [Fact]
    public void Stepping_starts_from_the_zone_the_window_covers_most_and_crosses_screens()
    {
        int[] counts = [3, 2];
        var zones = Thirds().PixelZones(Screen, 0);
        Assert.Equal((0, 1), ZonePicker.Step(counts, 0, zones, zones[0], 1));
        Assert.Equal((1, 0), ZonePicker.Step(counts, 0, zones, zones[2], 1));
        Assert.Equal((1, 1), ZonePicker.Step(counts, 0, zones, zones[0], -1));
        // A window that is not in a zone goes to the one it overlaps most, not past it.
        Assert.Equal((0, 1), ZonePicker.Step(counts, 0, zones, new PixelRect(700, 100, 500, 400), 1));
    }
}
