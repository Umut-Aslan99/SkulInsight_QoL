using System;
using System.Collections.Generic;
using System.Linq;
using DamageInsight.Coop.Net;

namespace DamageInsight.Coop;

/// <summary>
/// What the teammates' Codex shows of a player beyond their <see cref="Loadout"/> (COOP_LOG 80 o; a streamer's wish via
/// Umut 2026-12-06: "see the other players builds ... switch through or compare builds with others, watch their stats
/// and items"): the dark abilities, the inscriptions with their counts and the stats of the You page. Sent as the
/// teammate event Build (an older game skips it) when it changed, at most every 2 s (stats move with every buff).
/// Plain data: stat kinds and inscription keys travel as numbers (the game's enums), so the tests need no game.
/// </summary>
public sealed class TeammateBuild : IEquatable<TeammateBuild>
{
    /// <summary>Not a game stat: the held skull's base damage, low and high end.</summary>
    public const int SkullMin = 1000, SkullMax = 1001;

    public const int MaxDark = 8, MaxInscriptions = 40, MaxStats = 48;

    public List<string> Dark = new();
    public List<(int Key, int Count, bool Tuned)> Inscriptions = new();
    public Dictionary<int, float> Stats = new();

    public void Write(NetWriter w)
    {
        w.WriteByte((byte)Math.Min(Dark.Count, MaxDark));
        foreach (string name in Dark.Take(MaxDark))
            w.WriteString(name ?? "", 128);
        w.WriteByte((byte)Math.Min(Inscriptions.Count, MaxInscriptions));
        foreach (var (key, count, tuned) in Inscriptions.Take(MaxInscriptions))
        {
            w.WriteUInt16((ushort)Math.Max(0, Math.Min(ushort.MaxValue, key)));
            w.WriteByte((byte)Math.Max(0, Math.Min(255, count)));
            w.WriteBool(tuned);
        }
        w.WriteByte((byte)Math.Min(Stats.Count, MaxStats));
        foreach (var pair in Stats.OrderBy(p => p.Key).Take(MaxStats))
        {
            w.WriteUInt16((ushort)Math.Max(0, Math.Min(ushort.MaxValue, pair.Key)));
            w.WriteFloat(pair.Value);
        }
    }

    public static TeammateBuild Read(NetReader r)
    {
        var b = new TeammateBuild();
        int dark = Math.Min((int)r.ReadByte(), MaxDark);
        for (int i = 0; i < dark; i++)
            b.Dark.Add(r.ReadString(128));
        int inscriptions = Math.Min((int)r.ReadByte(), MaxInscriptions);
        for (int i = 0; i < inscriptions; i++)
        {
            int key = r.ReadUInt16();
            int count = r.ReadByte();
            b.Inscriptions.Add((key, count, r.ReadBool()));
        }
        int stats = Math.Min((int)r.ReadByte(), MaxStats);
        for (int i = 0; i < stats; i++)
        {
            int kind = r.ReadUInt16();
            b.Stats[kind] = r.ReadFloat();
        }
        return b;
    }

    /// <summary>The same build to a teammate's eye: stats count as equal within a thousandth (a flickering buff
    /// doesn't send the build again).</summary>
    public bool Equals(TeammateBuild other)
    {
        if (other == null || !Dark.SequenceEqual(other.Dark) || !Inscriptions.SequenceEqual(other.Inscriptions)
            || Stats.Count != other.Stats.Count)
            return false;
        foreach (var pair in Stats)
            if (!other.Stats.TryGetValue(pair.Key, out float value) || Math.Abs(value - pair.Value) > 0.001f * Math.Max(1f, Math.Abs(pair.Value)))
                return false;
        return true;
    }

    public override bool Equals(object obj) => Equals(obj as TeammateBuild);

    public override int GetHashCode() => Dark.Count * 31 + Inscriptions.Count * 7 + Stats.Count;
}
