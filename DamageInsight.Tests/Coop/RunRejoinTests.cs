using System;
using System.IO;
using DamageInsight.Coop;
using Xunit;

namespace DamageInsight.Tests;

/// <summary>The run a client's game remembers for a rejoin after a crash (COOP_LOG 80 g, Umut's U3).</summary>
[Collection("RunRejoin")] // one static file path
public class RunRejoinTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "skulinsight_rejoin_" + Guid.NewGuid().ToString("N") + ".txt");

    public RunRejoinTests()
    {
        RunRejoin.PathOverride = _file;
        RunRejoin.Trace = (_, _, _) => { };
        RunRejoin.Reload();
    }

    public void Dispose()
    {
        RunRejoin.PathOverride = null;
        RunRejoin.Reload();
        if (File.Exists(_file))
            File.Delete(_file);
    }

    [Fact]
    public void A_place_round_trips_through_its_line_and_broken_lines_are_none()
    {
        var place = new RunRejoin.Place { Host = 76561190000000001, HostName = "阿给\tx", Seed = -1234567 };
        var read = RunRejoin.Parse(RunRejoin.Format(place));
        Assert.Equal(place.Host, read.Host);
        Assert.Equal(place.Seed, read.Seed);
        Assert.Equal("阿给 x", read.HostName); // a tab in the name can't break the line
        Assert.Null(RunRejoin.Parse(""));
        Assert.Null(RunRejoin.Parse("2\t1\t5\tname"));  // another version
        Assert.Null(RunRejoin.Parse("1\t0\t5\tname"));  // no host
        Assert.Null(RunRejoin.Parse("1\tabc\t5\tname"));
        Assert.Null(RunRejoin.Parse("1\t7\tseed\tname"));
        Assert.Equal("", RunRejoin.Parse("1\t7\t5").HostName);
    }

    [Fact]
    public void The_window_offers_a_rejoin_only_from_the_same_run_without_a_session()
    {
        var place = new RunRejoin.Place { Host = 7, Seed = 77 };
        Assert.True(RunRejoin.Offers(place, 77, sessionLive: false));
        Assert.False(RunRejoin.Offers(place, 77, sessionLive: true)); // a session runs already
        Assert.False(RunRejoin.Offers(place, null, sessionLive: false)); // the castle or the title screen
        Assert.False(RunRejoin.Offers(place, 76, sessionLive: false)); // another run
        Assert.False(RunRejoin.Offers(null, 77, sessionLive: false));
    }

    [Fact]
    public void A_remembered_run_outlives_the_game_and_forgetting_removes_it()
    {
        Assert.Null(RunRejoin.Current);
        RunRejoin.Remember(7, "Host", 77);
        RunRejoin.Reload(); // the game restarted after a crash
        var read = RunRejoin.Current;
        Assert.NotNull(read);
        Assert.Equal(7UL, read.Host);
        Assert.Equal(77, read.Seed);
        Assert.Equal("Host", read.HostName);
        RunRejoin.Forget("test");
        Assert.Null(RunRejoin.Current);
        Assert.False(File.Exists(_file));
        RunRejoin.Remember(0, "nobody", 1); // no Steam host: nothing to go back to
        Assert.Null(RunRejoin.Current);
    }
}
