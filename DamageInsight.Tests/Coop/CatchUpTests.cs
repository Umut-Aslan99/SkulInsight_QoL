using DamageInsight.Coop;
using DamageInsight.Coop.Net;
using Xunit;

namespace DamageInsight.Tests;

/// <summary>A client out of step with the host goes to the host's room by itself.</summary>
public class CatchUpTests
{
    private static RunSpot Room(int stage, int path, int node = 0, int seed = 7, int chapter = 5) =>
        new(false, seed, chapter, stage, path, node);

    [Fact]
    public void In_the_same_room_or_with_nothing_known_it_is_in_step()
    {
        var c = new CatchUp();
        Assert.Equal(CatchUpStep.InStep, c.Decide(null, Room(0, 1), false, false, 0));
        Assert.Equal(CatchUpStep.InStep, c.Decide(Room(0, 1), Room(0, 1), false, false, 0));
        Assert.Equal(CatchUpStep.InStep, c.Decide(RunSpot.InCastle(1), RunSpot.InCastle(1), false, false, 0));
    }

    [Fact]
    public void Elsewhere_it_waits_the_grace_time_then_jumps()
    {
        var c = new CatchUp { Grace = 3 };
        var host = Room(1, 0);
        Assert.Equal(CatchUpStep.Wait, c.Decide(host, Room(0, 1), false, false, 10));
        Assert.Equal(CatchUpStep.Wait, c.Decide(host, Room(0, 1), false, false, 12.9));
        Assert.Equal(CatchUpStep.Jump, c.Decide(host, Room(0, 1), false, false, 13.1));
    }

    [Fact]
    public void Loading_or_a_door_on_the_way_restarts_the_wait()
    {
        var c = new CatchUp { Grace = 3 };
        var host = Room(0, 2);
        Assert.Equal(CatchUpStep.Wait, c.Decide(host, Room(0, 1), false, false, 0));
        Assert.Equal(CatchUpStep.Wait, c.Decide(host, Room(0, 1), false, true, 2.5));   // the host's door is queued
        Assert.Equal(CatchUpStep.Wait, c.Decide(host, Room(0, 1), true, false, 4));     // loading
        Assert.Equal(CatchUpStep.Wait, c.Decide(host, Room(0, 1), false, false, 5));
        Assert.Equal(CatchUpStep.Jump, c.Decide(host, Room(0, 1), false, false, 8.1));
    }

    [Fact]
    public void A_different_node_seed_or_the_castle_is_another_place()
    {
        Assert.False(Room(0, 1, 0).SameRoom(Room(0, 1, 1)));
        Assert.False(Room(0, 1, seed: 1).SameRoom(Room(0, 1, seed: 2)));
        Assert.False(RunSpot.InCastle(1).SameRoom(Room(0, 0)));
        Assert.True(Room(2, 3).SameChapter(Room(0, 0)));
        Assert.False(Room(0, 0, chapter: 5).SameChapter(Room(0, 0, chapter: 6)));
    }

    [Fact]
    public void After_three_jumps_to_the_same_room_without_arriving_it_gives_up_until_the_host_moves()
    {
        var c = new CatchUp { Grace = 1, MaxJumps = 3 };
        var host = Room(1, 0);
        double t = 0;
        for (int i = 0; i < 3; i++)
        {
            c.Decide(host, Room(0, 1), false, false, t);
            Assert.Equal(CatchUpStep.Jump, c.Decide(host, Room(0, 1), false, false, t + 1.5));
            c.Jumped(host);
            t += 2;
        }
        c.Decide(host, Room(0, 1), false, false, t);
        Assert.Equal(CatchUpStep.GiveUp, c.Decide(host, Room(0, 1), false, false, t + 1.5));
        var moved = Room(1, 1);
        c.Decide(moved, Room(0, 1), false, false, t + 2);
        Assert.Equal(CatchUpStep.Jump, c.Decide(moved, Room(0, 1), false, false, t + 3.5));
    }

    [Fact]
    public void After_its_run_ended_a_game_waits_in_the_castle_while_the_host_is_still_in_the_run()
    {
        // SPECS_0.17.4 J (8b2a6490 client, 11-25: "run ended (castle, 131 rooms)", then the catch-up took it back
        // into the host's chapter 14). Only a run start takes a game from its castle into a run.
        var c = new CatchUp { Grace = 1 };
        var host = Room(2, 3, seed: 9, chapter: 14);
        c.RunStarted(9);
        Assert.Equal(CatchUpStep.InStep, c.Decide(host, Room(2, 3, seed: 9, chapter: 14), false, false, 0));
        var castle = RunSpot.InCastle(8);
        for (double t = 1; t < 30; t += 1)
            Assert.Equal(CatchUpStep.WaitInCastle, c.Decide(host, castle, false, false, t));
        Assert.Equal(CatchUpStep.InStep, c.Decide(RunSpot.InCastle(8), castle, false, false, 31)); // the host is back
        Assert.Equal(CatchUpStep.Wait, c.Decide(RunSpot.InCastle(1), castle, false, false, 32)); // the other castle: follow
        Assert.Equal(CatchUpStep.Jump, c.Decide(RunSpot.InCastle(1), castle, false, false, 32.6));
    }

    [Fact]
    public void A_castle_goes_into_the_run_it_was_told_to_start_and_never_into_another()
    {
        var c = new CatchUp { Grace = 1 };
        var castle = RunSpot.InCastle(1);
        // a session that began while the host was in a run (or a restarted game): no run start, no jump
        Assert.Equal(CatchUpStep.WaitInCastle, c.Decide(Room(0, 0, seed: 4), castle, false, false, 0));
        Assert.Equal(CatchUpStep.WaitInCastle, c.Decide(Room(0, 0, seed: 4), castle, false, false, 5));
        // the host's run start came but this game's own start failed: the catch-up still takes it there
        c.RunStarted(5);
        Assert.Equal(CatchUpStep.Wait, c.Decide(Room(0, 0, seed: 5), castle, false, false, 6));
        Assert.Equal(CatchUpStep.Jump, c.Decide(Room(0, 0, seed: 5), castle, false, false, 7.1));
        // the host in the next run (seed 6) while this one's start is still the old one: wait
        Assert.Equal(CatchUpStep.WaitInCastle, c.Decide(Room(0, 0, seed: 6), castle, false, false, 8));
    }

    [Fact]
    public void The_host_room_message_round_trips()
    {
        var w = new NetWriter();
        WorldMessages.WriteHostRoom(w, new RunSpot(false, -75082974, 6, 1, 7, 1));
        var read = WorldMessages.ReadHostRoom(new NetReader(w.ToSegment()));
        Assert.True(read.SameRoom(new RunSpot(false, -75082974, 6, 1, 7, 1)));
        var castle = new NetWriter();
        WorldMessages.WriteHostRoom(castle, RunSpot.InCastle(1), inScene: true);
        Assert.True(WorldMessages.ReadHostRoom(new NetReader(castle.ToSegment()), out bool inScene).Castle);
        Assert.True(inScene);
        var dark = new NetWriter();
        WorldMessages.WriteHostRoom(dark, new RunSpot(false, 3, 10, 0, 2, 0), darkMirrorLevel: 10);
        WorldMessages.ReadHostRoom(new NetReader(dark.ToSegment()), out _, out int level);
        Assert.Equal(10, level);
        WorldMessages.ReadHostRoom(new NetReader(dark.ToSegment()), out _, out _, out ulong none);
        Assert.Equal(0UL, none); // an older host's message has no run id
    }

    [Fact]
    public void The_host_room_carries_the_shared_run_id_for_the_run_logs()
    {
        // Umut 2026-11-28: one run id for every run, every player's logs carry it (COOP_LOG 74)
        var w = new NetWriter();
        WorldMessages.WriteHostRoom(w, new RunSpot(false, 3, 10, 0, 2, 0), darkMirrorLevel: 10, runId: 0xfeedface12345679UL);
        var spot = WorldMessages.ReadHostRoom(new NetReader(w.ToSegment()), out _, out int level, out ulong runId);
        Assert.Equal(10, level);
        Assert.Equal(0xfeedface12345679UL, runId);
        Assert.Equal(2, spot.Path);
        Assert.Equal("run-feedface12345679", DamageInsight.Crash.ReportPayload.RunKeyOf(runId));
        Assert.Matches("^[A-Za-z0-9_-]{8,64}$", DamageInsight.Crash.ReportPayload.RunKeyOf(runId)); // the server's key rule
    }
}
