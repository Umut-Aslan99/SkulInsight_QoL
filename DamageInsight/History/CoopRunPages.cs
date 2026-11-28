using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DamageInsight.Codex;
using DamageInsight.Lang;

namespace DamageInsight.History;

/// <summary>
/// The co-op run's pages in the Codex (SPECS_0.17.4 K, package H step 1+2; Umut 2026-11-03: one Runs screen, a co-op
/// run opens the party look): the Party tab (each player with skulls, numbers and damage share; a click on a name shows
/// that player's own run in the Overview / Damage / Timeline tabs), the boss fights with everyone's share and the party
/// timeline room by room. Draws <see cref="CoopPages"/>' data; every text through its own literal Loc call.
/// </summary>
public static class CoopRunPages
{
    /// <summary>The link that shows a player's own part (Codex FollowLink).</summary>
    public const string PartLink = "party:";

    private static readonly string[] SlotHex = { "#C9962A", "#2B8FB8", "#5E9E36", "#C2508F" }; // the tags' colours, darker for the paper

    public static string Hex(int slot) => SlotHex[Math.Max(0, slot) % SlotHex.Length];

    public static string Name(CoopRunRecord c, int slot) => $"<color={Hex(slot)}>{c.NameOf(slot)}</color>";

    /// <summary>The run list's line: "Co-op with Ann, Ben" with the names in their colours.</summary>
    public static string ListMark(RunRecord r)
    {
        var party = CoopPages.ListRow(r).Where(p => p.Slot != r.Coop.Self).ToList();
        string names = string.Join(", ", party.Select(p => $"<color={Hex(p.Slot)}>{p.Name}</color>"));
        return names.Length == 0 ? Loc.T("Co-op") : Loc.F("Co-op with {0}", names);
    }

    /// <summary>The note above a teammate's own pages.</summary>
    public static string PartNote(RunRecord r, int slot) =>
        $"<color={RunPages.DimColor}>{Loc.F("{0}'s own run (their game's record).", Name(r.Coop, slot))} " +
        CodexPages.LinkTo(PartLink + r.Coop.Self, Loc.T("Back to your own")) + "</color>\n\n";

    /// <summary>
    /// "Balance: Rising (Random) · your rating 7 / 10 · your favourite Steep climb": the run's balance mode (a blind one
    /// too: the run is over) and this player's own survey answer; "" when the run has no mode (an older host).
    /// </summary>
    internal static string BalanceLine(CoopRunRecord c)
    {
        if (c == null || c.Balance.Length == 0)
            return "";
        string name = Coop.Rules.BalanceModes.IsMode(c.Balance) ? Loc.T(Coop.Rules.BalanceModes.Find(c.Balance).Name) : c.Balance;
        if (c.Blind)
            name += " (" + Loc.T("Random") + ")";
        string line = Loc.F("Balance: {0}", name);
        if (c.Rating >= 0)
            line += " · " + Loc.F("your rating {0} / 10", c.Rating);
        if (Coop.Rules.BalanceModes.IsMode(c.Favourite))
            line += " · " + Loc.F("your favourite {0}", Loc.T(Coop.Rules.BalanceModes.Find(c.Favourite).Name));
        return line;
    }

    public static string Party(RunRecord r, RunLookup look)
    {
        var c = r.Coop;
        var sb = new StringBuilder();
        var rows = CoopPages.Party(c);
        sb.Append(PageBlocks.Section(Loc.T("The party"), RunPages.ResultIcon(r)));
        sb.Append(Loc.F("{0} players · {1} rooms · {2}", rows.Count, Math.Max(c.Rooms, r.Maps.Count), Result(c.Result.ToString()))).Append('\n');
        if (BalanceLine(c) is { Length: > 0 } balance)
            sb.Append(balance).Append('\n');
        sb.Append($"<color={RunPages.DimColor}>{Loc.T("Click a name to see that player's own run in the other tabs.")}</color>\n\n");
        foreach (var row in rows)
        {
            string name = CodexPages.LinkTo(PartLink + row.Slot, c.NameOf(row.Slot));
            sb.Append($"<color={Hex(row.Slot)}>■</color> ").Append(name);
            if (row.Host)
                sb.Append($" <color={RunPages.DimColor}>({Loc.T("host")})</color>");
            if (row.Slot == c.Self)
                sb.Append($" <color={RunPages.DimColor}>({Loc.T("you")})</color>");
            sb.Append('\n');
            if (row.Skulls.Count + row.Essences.Count > 0)
                sb.Append(PageBlocks.Icons(row.Skulls.Concat(row.Essences).Select(g => ("codex:" + g.Id, look.HasPage(g.Id) ? g.Id : ""))));
            if (row.NoPart)
                sb.Append($"<color={RunPages.DimColor}>{Loc.T("Their numbers didn't come in (an older version, or they left early).")}</color>\n");
            else
            {
                sb.Append(Loc.F("Damage {0} ({1} %) · taken {2} · kills {3}", RunPages.N(row.Dealt), row.Percent, RunPages.N(row.Taken), RunPages.N(row.Kills))).Append('\n');
                if (row.Inscriptions.Count > 0)
                    sb.Append($"<color={RunPages.DimColor}>{string.Join(" · ", row.Inscriptions.Select(g => g.Name + " " + g.Step))}</color>\n");
            }
            sb.Append(Loc.F("Went down {0} times · revived others {1} times · was revived {2} times", row.Downs, row.Revives, row.Revived)).Append('\n');
            if (row.Left)
                sb.Append($"<color={RunPages.DimColor}>{Loc.F("Left the run in room {0}.", row.LeftRoom + 1)}</color>\n");
            sb.Append('\n');
        }

        var bosses = CoopPages.Bosses(c);
        if (bosses.Count > 0)
        {
            sb.Append(PageBlocks.Section(Loc.T("Boss fights"), "pix:crown"));
            foreach (var boss in bosses)
            {
                string bossName = RunPages.Ref(boss.Id, boss.Name, look);
                sb.Append(Loc.F("{0} in {1}", bossName, RunPages.Time(boss.Seconds))).Append('\n');
                if (boss.Shares.Any(s => s.Dealt > 0))
                    sb.Append(SharesLine(c, boss.Shares)).Append('\n');
            }
            sb.Append('\n');
        }

        sb.Append(PageBlocks.Section(Loc.T("Party timeline"), "pix:door"));
        foreach (var block in CoopPages.Timeline(c))
        {
            string where = block.StageName.Length > 0 ? block.StageName : RunPages.ChapterName(block.Chapter);
            sb.Append($"<color={RunPages.DimColor}>{RunPages.Time(block.T)}</color>  ").Append(Loc.F("Room {0}", block.Room + 1));
            if (where.Length > 0)
                sb.Append(" · ").Append(where);
            sb.Append('\n');
            foreach (var line in block.Lines)
                sb.Append("    ").Append(Text(line, c)).Append('\n');
            if (block.Shares.Count > 1 && block.Shares.Any(s => s.Dealt > 0))
                sb.Append("    ").Append(SharesLine(c, block.Shares)).Append('\n');
        }
        return sb.ToString();
    }

    private static string SharesLine(CoopRunRecord c, IEnumerable<CoopPages.Share> shares) =>
        $"<color={RunPages.DimColor}>{Loc.T("Damage:")}</color> " +
        string.Join(" · ", shares.Select(s => $"{Name(c, s.Slot)} {s.Percent} %" + (s.Flawless ? " ★" : "")));

    private static string Result(string how) => how switch
    {
        nameof(RunResult.Ending) => Loc.T("Victory"),
        nameof(RunResult.Death) => Loc.T("Defeat"),
        nameof(RunResult.Abandoned) => Loc.T("Abandoned"),
        _ => Loc.T("In progress"),
    };

    /// <summary>A party timeline line in this player's language (each key its own literal Loc call).</summary>
    public static string Text(CoopPages.Line l, CoopRunRecord c)
    {
        var a = new object[l.Args.Length];
        for (int i = 0; i < a.Length; i++)
            a[i] = i < l.Slots.Length ? Name(c, l.Slots[i]) : l.Args[i];
        object A(int i) => i < a.Length ? a[i] : "";
        return l.Key switch
        {
            CoopTexts.Voted => Loc.F("{0} voted for door {1}", A(0), A(1)),
            CoopTexts.DoorAgreed => Loc.F("Everyone agreed: door {0}", A(0)),
            CoopTexts.DoorFlip => Loc.F("Coin flip: door {0} won ({1} chance)", A(0), A(1)),
            CoopTexts.DoorTimedOut => Loc.F("Time ran out: door {0} by the votes in", A(0)),
            CoopTexts.Took => Loc.F("{0} took {1}", A(0), A(1)),
            CoopTexts.TookGold => Loc.F("{0} took {1} gold", A(0), A(1)),
            CoopTexts.TookBones => Loc.F("{0} took {1} bones", A(0), A(1)),
            CoopTexts.Bought => Loc.F("{0} bought {1} for {2} gold", A(0), A(1), A(2)),
            CoopTexts.Upgraded => Loc.F("{0} upgraded {1} into {2}", A(0), A(1), A(2)),
            CoopTexts.Down => Loc.F("{0} went down", A(0)),
            CoopTexts.DownBy => Loc.F("{0} went down ({1})", A(0), A(1)),
            CoopTexts.DownStays => Loc.F("{0} went down again and stays down until the room is cleared", A(0)),
            CoopTexts.Revived => Loc.F("{0} revived {1}", A(0), A(1)),
            CoopTexts.Back => Loc.F("{0} came back (room cleared)", A(0)),
            CoopTexts.Boss => Loc.F("{0} defeated in {1}", A(0), A(1)),
            CoopTexts.Joined => Loc.F("{0} joined the run", A(0)),
            CoopTexts.Left => Loc.F("{0} left the run", A(0)),
            CoopTexts.Rejoined => Loc.F("{0} came back to the run", A(0)),
            CoopTexts.Ended => Loc.F("The run ended: {0}", Result(l.Args.Length > 0 ? l.Args[0] : "")),
            _ => string.Format(CultureInfo.InvariantCulture, l.Key, a),
        };
    }
}
