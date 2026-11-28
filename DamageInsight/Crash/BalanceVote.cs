using System.Globalization;
using System.Text;
using DamageInsight.Coop.Rules;
using DamageInsight.Recording;

namespace DamageInsight.Crash;

/// <summary>A player's answer to the balance survey after a co-op run (docs/coop/BALANCE_VOTE.md), as the server
/// takes it (POST /api/coop/balance-vote). Plain logic, tested.</summary>
public sealed class BalanceVote
{
    public const string Path = "/api/coop/balance-vote";
    public const int CommentMax = 300;

    /// <summary>How a chapter felt: not answered (or not reached), too easy, just right, too hard.</summary>
    public enum Feel : sbyte { None = -2, TooEasy = -1, JustRight = 0, TooHard = 1 }

    public string RunKey = "";
    /// <summary>The mode the run played (never "random": the drawn one).</summary>
    public string Mode = BalanceModes.Flat;
    /// <summary>The players didn't know the mode while they played (the host chose "random").</summary>
    public bool Blind;
    /// <summary>0-10; -1 = not given.</summary>
    public int Rating = -1;
    /// <summary>Chapters 1-6 (index 0 = chapter 1).</summary>
    public readonly Feel[] Chapters = { Feel.None, Feel.None, Feel.None, Feel.None, Feel.None, Feel.None };
    /// <summary>A mode id, or "" for no favourite.</summary>
    public string Favourite = "";
    public string Comment = "";
    public bool DarkMirror;
    public int Level, Players, Rooms;
    /// <summary>The enemy health slider (two players, normal enemies) of the run.</summary>
    public float Multiplier;

    /// <summary>Something worth sending: a rating, a chapter's answer, a favourite or a comment.</summary>
    public bool HasAnswer()
    {
        if (Rating >= 0 || Favourite.Length > 0 || Comment.Trim().Length > 0)
            return true;
        foreach (var feel in Chapters)
            if (feel != Feel.None)
                return true;
        return false;
    }

    public static string FeelText(Feel feel) => feel switch
    {
        Feel.TooEasy => "easy",
        Feel.JustRight => "right",
        Feel.TooHard => "hard",
        _ => "",
    };

    public string Json(string mod, string game, string language)
    {
        var sb = new StringBuilder(384);
        sb.Append("{\"run\":").Append(LogJson.Quote(Cut(RunKey, 64)))
          .Append(",\"mode\":").Append(LogJson.Quote(BalanceModes.IsMode(Mode) ? Mode : BalanceModes.Flat))
          .Append(",\"blind\":").Append(Blind ? "true" : "false")
          .Append(",\"rating\":").Append(Rating is >= 0 and <= 10 ? Rating.ToString(CultureInfo.InvariantCulture) : "null")
          .Append(",\"chapters\":{");
        bool first = true;
        for (int i = 0; i < Chapters.Length; i++)
        {
            if (Chapters[i] == Feel.None)
                continue;
            if (!first)
                sb.Append(',');
            first = false;
            sb.Append('"').Append(i + 1).Append("\":").Append(LogJson.Quote(FeelText(Chapters[i])));
        }
        sb.Append("},\"favourite\":").Append(LogJson.Quote(BalanceModes.IsMode(Favourite) ? Favourite : ""))
          .Append(",\"comment\":").Append(LogJson.Quote(Cut(Comment.Trim(), CommentMax)))
          .Append(",\"darkMirror\":").Append(DarkMirror ? "true" : "false")
          .Append(",\"level\":").Append(Clamp(Level, 0, 10))
          .Append(",\"players\":").Append(Clamp(Players, 1, 4))
          .Append(",\"rooms\":").Append(Clamp(Rooms, 0, 1000))
          .Append(",\"multiplier\":").Append(Multiplier.ToString("0.##", CultureInfo.InvariantCulture))
          .Append(",\"mod\":").Append(LogJson.Quote(Cut(mod, 32)))
          .Append(",\"game\":").Append(LogJson.Quote(Cut(game, 32)))
          .Append(",\"language\":").Append(LogJson.Quote(Cut(language, 16)))
          .Append('}');
        return sb.ToString();
    }

    private static string Cut(string text, int most) => text == null ? "" : text.Length <= most ? text : text.Substring(0, most);

    private static string Clamp(int value, int min, int max) =>
        (value < min ? min : value > max ? max : value).ToString(CultureInfo.InvariantCulture);
}
