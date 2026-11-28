using System.Linq;
using DamageInsight.Coop.Rules;
using DamageInsight.Crash;
using Xunit;

namespace DamageInsight.Tests;

/// <summary>Balance modes and the balance survey (docs/coop/BALANCE_VOTE.md, Umut 2026-11-28).</summary>
public class BalanceModesTests
{
    [Fact]
    public void Steady_is_the_old_balance_everywhere()
    {
        var flat = BalanceModes.Find(BalanceModes.Flat);
        for (int chapter = 0; chapter <= 7; chapter++)
            foreach (var kind in new[] { EnemyCategory.Normal, EnemyCategory.Elite, EnemyCategory.Boss })
                Assert.Equal(1f, flat.Factor(chapter, kind));
    }

    [Fact]
    public void Rising_follows_the_measured_curve_and_big_fights_shifts_health_to_bosses()
    {
        // Umut 2026-11-28 "same average": a mode only moves health between chapters, its run average is 1
        foreach (var mode in BalanceModes.All)
            foreach (int chapters in new[] { 5, 6 })
            {
                float sum = 0f;
                for (int c = 1; c <= chapters; c++)
                    sum += mode.Factor(c, EnemyCategory.Normal, chapters);
                if (mode.Id != "bosses")
                    Assert.Equal(1f, sum / chapters, 3);
            }
        var curve = BalanceModes.Find("curve");
        Assert.Equal(0.7f / (6.1f / 6f), curve.Factor(1, EnemyCategory.Normal), 3);
        Assert.Equal(0.7f / (4.9f / 5f), curve.Factor(1, EnemyCategory.Normal, 5), 3);
        Assert.Equal(1f, curve.Factor(0, EnemyCategory.Normal)); // the castle: nothing changes
        var bosses = BalanceModes.Find("bosses");
        Assert.Equal(0.85f, bosses.Factor(3, EnemyCategory.Normal));
        Assert.Equal(1.25f, bosses.Factor(3, EnemyCategory.Boss));
    }

    [Fact]
    public void Chapter_numbers_come_from_the_games_chapter_types()
    {
        Assert.Equal(0, BalanceModes.ChapterOf(1));  // Castle
        Assert.Equal(1, BalanceModes.ChapterOf(3));  // Chapter1
        Assert.Equal(5, BalanceModes.ChapterOf(7));  // Chapter5
        Assert.Equal(0, BalanceModes.ChapterOf(8));  // HardmodeCastle
        Assert.Equal(1, BalanceModes.ChapterOf(9));  // HardmodeChapter1
        Assert.Equal(6, BalanceModes.ChapterOf(14)); // HardmodeChapter6
    }

    [Fact]
    public void Random_draws_a_real_mode_the_same_on_every_game_and_the_arrows_wrap()
    {
        Assert.True(BalanceModes.IsMode(BalanceModes.Draw(-207714531)));
        Assert.Equal(BalanceModes.Draw(12345), BalanceModes.Draw(12345));
        Assert.True(Enumerable.Range(0, 200).Select(BalanceModes.Draw).Distinct().Count() == BalanceModes.All.Count);
        Assert.Equal("curve", BalanceModes.ForRun("curve", 5));
        Assert.Equal(BalanceModes.Draw(5), BalanceModes.ForRun(BalanceModes.Random, 5));
        Assert.Equal(BalanceModes.Flat, BalanceModes.Choice("something new"));
        Assert.Equal(BalanceModes.Random, BalanceModes.Step(BalanceModes.Flat, -1));
        Assert.Equal(BalanceModes.Flat, BalanceModes.Step(BalanceModes.Random, 1));
    }

    [Fact]
    public void A_vote_writes_only_what_was_answered()
    {
        var vote = new BalanceVote { RunKey = "run-feedface12345679", Mode = "steep", Blind = true, Rating = 7, Favourite = "curve",
            Comment = "  ch1 felt \"long\"  ", DarkMirror = true, Level = 10, Players = 2, Rooms = 112, Multiplier = 4.5f };
        Assert.False(new BalanceVote().HasAnswer());
        vote.Chapters[0] = BalanceVote.Feel.TooHard;
        vote.Chapters[3] = BalanceVote.Feel.JustRight;
        Assert.True(vote.HasAnswer());
        string json = vote.Json("0.17.4", "v1.09.02.3a3", "zh-Hans");
        Assert.Contains("\"mode\":\"steep\",\"blind\":true,\"rating\":7", json);
        Assert.Contains("\"chapters\":{\"1\":\"hard\",\"4\":\"right\"}", json);
        Assert.Contains("\"favourite\":\"curve\"", json);
        Assert.Contains("\"comment\":\"ch1 felt \\\"long\\\"\"", json);
        Assert.Contains("\"multiplier\":4.5", json);
        var odd = new BalanceVote { Mode = "random", Rating = 11, Favourite = "nope" };
        string other = odd.Json("", "", "");
        Assert.Contains("\"mode\":\"flat\"", other);
        Assert.Contains("\"rating\":null", other);
        Assert.Contains("\"favourite\":\"\"", other);
    }

    [Fact]
    public void The_slider_is_the_whole_groups_value_and_follows_the_party_size_until_moved()
    {
        // Umut 2026-11-28: "x4.5 already resembles 4 players": one value for every party size and every kind
        var settings = new BalanceSettings();
        settings.SetUniform(4.5f);
        foreach (int players in new[] { 2, 3, 4 })
            foreach (var kind in new[] { EnemyCategory.Normal, EnemyCategory.Elite, EnemyCategory.Boss })
                Assert.Equal(4.5f, settings.Get(players, kind));
        Assert.Equal(1f, settings.Get(1, EnemyCategory.Boss)); // alone: never changed
        Assert.Equal(2f, BalanceSettings.AutoValue(2));
        Assert.Equal(3f, BalanceSettings.AutoValue(3));
        Assert.Equal(4f, BalanceSettings.AutoValue(4));
        settings.SetUniform(9f);
        Assert.Equal(BalanceSettings.MaxTwoPlayers, settings.Value); // the slider's range

        // with a mode: never below x1 (never easier than alone), the run's average stays the slider's
        settings.SetUniform(1.5f);
        settings.Mode = "steep";
        Assert.Equal(1f, settings.Get(2, EnemyCategory.Normal, 1, 6)); // 1.5 x 0.49 -> floor
        settings.SetUniform(4.5f);
        Assert.Equal(4.5f * 0.55f / (6.7f / 6f), settings.Get(4, EnemyCategory.Boss, 1, 6), 3);
        Assert.Equal(4.5f * 1.5f / (6.7f / 6f), settings.Get(4, EnemyCategory.Boss, 6, 6), 3); // 6.04, was 14.3
    }
}
