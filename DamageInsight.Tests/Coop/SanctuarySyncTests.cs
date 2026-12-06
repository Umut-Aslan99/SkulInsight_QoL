using System.Linq;
using DamageInsight.Coop;
using Xunit;

namespace DamageInsight.Tests;

/// <summary>The Essence Sanctuary's room pieces in co-op (COOP_LOG 80 p): the same on every game.</summary>
public class SanctuarySyncTests
{
    [Fact]
    public void Every_game_picks_the_same_piece_and_the_picks_spread()
    {
        Assert.Equal(SanctuarySync.Pick(77, 0xDAE2F682, "Area 1", 4), SanctuarySync.Pick(77, 0xDAE2F682, "Area 1", 4));
        var picks = Enumerable.Range(0, 200).Select(seed => SanctuarySync.Pick(seed, 0xDAE2F682, "Area 2", 4)).ToList();
        Assert.All(picks, p => Assert.InRange(p, 0, 3));
        Assert.Equal(4, picks.Distinct().Count()); // every piece comes up across runs
        Assert.Equal(0, SanctuarySync.Pick(77, 1, "Area 1", 1));
        var areas = new[] { "Area 1", "Area 2", "Area 3", "Area 4" }.Select(a => SanctuarySync.Pick(5, 9, a, 4)).ToList();
        Assert.True(areas.Distinct().Count() > 1, "the four areas don't all take the same piece number");
    }
}
