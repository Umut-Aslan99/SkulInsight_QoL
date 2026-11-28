using System;
using System.Collections.Generic;

namespace DamageInsight.Coop.Rules;

/// <summary>
/// One way to balance a co-op run (docs/coop/BALANCE_VOTE.md): factors on top of the enemy health slider
/// (Coop/EnemyHealth), per chapter (1-6; normal chapters 1-5 and Dark Mirror 1-6 alike) and per kind of enemy.
/// Health only: enemy damage stays as it is.
/// </summary>
public sealed class BalanceMode
{
    public string Id { get; }
    /// <summary>The English name (the UI translates it: Loc.T).</summary>
    public string Name { get; }
    /// <summary>The English one-line description (translated in the UI).</summary>
    public string About { get; }
    private readonly float[] _chapters;
    private readonly float _normal, _elite, _boss;

    public BalanceMode(string id, string name, string about, float[] chapters, float normal = 1f, float elite = 1f, float boss = 1f)
    {
        if (chapters == null || chapters.Length != BalanceModes.Chapters)
            throw new ArgumentException("six chapter factors", nameof(chapters));
        Id = id;
        Name = name;
        About = about;
        _chapters = (float[])chapters.Clone();
        _normal = normal;
        _elite = elite;
        _boss = boss;
    }

    /// <summary>
    /// The factor for an enemy of this kind in this chapter (1-6; 0 = not in a run chapter: x1) of a run with
    /// <paramref name="chapters"/> chapters (5 normal, 6 Dark Mirror). [DECISION] (Umut 2026-11-28: "same average") the
    /// chapter factors are scaled so their average over the run is 1: the slider is the run's overall difficulty, a
    /// mode only moves health between the chapters, so the vote compares shapes, not easier against harder.
    /// </summary>
    public float Factor(int chapter, EnemyCategory category, int chapters = BalanceModes.Chapters)
    {
        float kind = category switch
        {
            EnemyCategory.Elite => _elite,
            EnemyCategory.Boss => _boss,
            _ => _normal,
        };
        int count = Math.Max(1, Math.Min(BalanceModes.Chapters, chapters));
        float sum = 0f;
        for (int i = 0; i < count; i++)
            sum += _chapters[i];
        float stage = chapter >= 1 && chapter <= count ? _chapters[chapter - 1] / (sum / count) : 1f;
        return stage * kind;
    }
}

/// <summary>The balance modes players can choose for a co-op run and vote on (plain logic, tested).</summary>
public static class BalanceModes
{
    public const int Chapters = 6;
    /// <summary>The host's game draws a mode at each run start; nobody sees which until the survey.</summary>
    public const string Random = "random";
    public const string Flat = "flat";

    // [DECISION] The first five (BALANCE_VOTE.md): the 0.17.3 balance, the curve measured from the 82 run logs
    // (Dark Mirror chapter 1 rooms took 1.5x as long per multiplier unit as chapter 4), a gentler and a steeper
    // variant, and one that moves health from the normal enemies to the big fights.
    public static readonly IReadOnlyList<BalanceMode> All = new[]
    {
        new BalanceMode(Flat, "Steady", "The same enemy health in every chapter (as before).",
            new[] { 1f, 1f, 1f, 1f, 1f, 1f }),
        new BalanceMode("curve", "Rising", "Less health early, more later (measured from your runs' room times).",
            new[] { 0.7f, 0.9f, 1f, 1.1f, 1.2f, 1.2f }),
        new BalanceMode("gentle", "Gentle start", "Chapters 1 and 2 are easier, the rest stays the same.",
            new[] { 0.6f, 0.8f, 1f, 1f, 1f, 1f }),
        new BalanceMode("steep", "Steep climb", "Much less health early, much more from chapter 4 on.",
            new[] { 0.55f, 0.8f, 1.05f, 1.3f, 1.5f, 1.5f }),
        // [DECISION] an estimate until the logs say how a run's enemy health splits by kind (trace enemy-hp)
        new BalanceMode("bosses", "Big fights", "Normal enemies fall faster; elites and bosses last longer.",
            new[] { 1f, 1f, 1f, 1f, 1f, 1f }, normal: 0.85f, elite: 1.15f, boss: 1.25f),
    };

    /// <summary>The ids a player can choose: every mode and "random".</summary>
    public static IEnumerable<string> Choices
    {
        get
        {
            foreach (var mode in All)
                yield return mode.Id;
            yield return Random;
        }
    }

    public static bool IsMode(string id)
    {
        foreach (var mode in All)
            if (mode.Id == id)
                return true;
        return false;
    }

    public static bool IsChoice(string id) => id == Random || IsMode(id);

    /// <summary>The mode with this id; an unknown id (an older or newer host) plays Steady.</summary>
    public static BalanceMode Find(string id)
    {
        foreach (var mode in All)
            if (mode.Id == id)
                return mode;
        return All[0];
    }

    /// <summary>A setting's value as a valid choice (unknown: Steady).</summary>
    public static string Choice(string id) => IsChoice(id) ? id : Flat;

    /// <summary>The next / previous choice (the Co-op window's arrows), wrapping around.</summary>
    public static string Step(string id, int direction)
    {
        var list = new List<string>(Choices);
        int i = list.IndexOf(Choice(id));
        int n = list.Count;
        return list[((i + Math.Sign(direction)) % n + n) % n];
    }

    /// <summary>"random": the mode this run plays, the same on every game for the same run seed (the host draws, but a
    /// rejoined client computes the same one).</summary>
    public static string Draw(int runSeed)
    {
        unchecked
        {
            uint h = 2166136261;
            foreach (byte b in BitConverter.GetBytes(runSeed))
                h = (h ^ b) * 16777619;
            return All[(int)(h % (uint)All.Count)].Id;
        }
    }

    /// <summary>The mode a run plays: the choice, or the blind draw for "random".</summary>
    public static string ForRun(string choice, int runSeed) => Choice(choice) == Random ? Draw(runSeed) : Choice(choice);

    /// <summary>How many chapters a run of this Chapter.Type has: Dark Mirror 6, normal 5.</summary>
    public static int ChaptersOf(int chapterType) => chapterType >= 8 ? 6 : 5;

    /// <summary>A Chapter.Type value as the chapter number 1-6 of a run (normal 1-5, Dark Mirror 1-6); 0 otherwise
    /// (castle, tutorial, test).</summary>
    public static int ChapterOf(int chapterType) => chapterType switch
    {
        >= 3 and <= 7 => chapterType - 2,   // Chapter1..Chapter5
        >= 9 and <= 14 => chapterType - 8,  // HardmodeChapter1..6
        _ => 0,
    };
}
