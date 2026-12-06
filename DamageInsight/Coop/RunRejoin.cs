using System;
using System.Globalization;
using System.IO;

namespace DamageInsight.Coop;

/// <summary>
/// Back into the run after a crash (COOP_LOG 80 g, Umut's U3 2026-12-05: "reconnect after a crash"). A client's game
/// keeps the host and the run it plays with them in a small file: a game that crashed (or played on alone after a
/// broken line) has no session left, but Skul continues its saved run from the title screen (the save holds the run's
/// seed, the room it last entered, its gear and health). While this game plays that run again and no session runs, the
/// Co-op window offers "Rejoin the run": a direct join to the host's Steam id (the host's lobby is closed during a
/// run), which the host lets in while the player's place in the run is kept (CoopSession.RunPlaceOf).
/// <para>
/// Remembered: the host's Steam id, name and the run's seed, written when they change. Forgotten: in a castle (the run
/// is over for this game), when a window session ends on purpose (leaving, the host's goodbye, a kick, a refusal) and
/// when the game is closed normally during a session.
/// </para>
/// </summary>
internal static class RunRejoin
{
    public sealed class Place : IEquatable<Place>
    {
        public ulong Host;
        public string HostName = "";
        public int Seed;

        public bool Equals(Place other) =>
            other != null && other.Host == Host && other.Seed == Seed && other.HostName == HostName;

        public override bool Equals(object obj) => Equals(obj as Place);
        public override int GetHashCode() => Host.GetHashCode() ^ Seed;
    }

    private const string Version = "1";
    private static Place _place;
    private static bool _loaded;

    /// <summary>The file (tests set it; null = this copy's data folder).</summary>
    internal static string PathOverride;

    /// <summary>The trace row (tests set a quiet one: the trace needs the game).</summary>
    internal static Action<string, string, double> Trace = (kind, what, amount) => CoopTrace.Write(kind, what: what, amount: amount);

    private static string FilePath => PathOverride ?? Path.Combine(ModData.Root, "coop_rejoin.txt");

    /// <summary>One line: version, host Steam id, seed, host name (tab separated; the name last, cleaned of tabs).</summary>
    public static string Format(Place place) =>
        string.Join("\t", Version, place.Host.ToString(CultureInfo.InvariantCulture),
            place.Seed.ToString(CultureInfo.InvariantCulture), (place.HostName ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '));

    /// <summary>The file's line, or null when it is not one (another version, broken, no host).</summary>
    public static Place Parse(string text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        string[] parts = text.Trim('\r', '\n', ' ').Split(new[] { '\t' }, 4);
        if (parts.Length < 3 || parts[0] != Version
            || !ulong.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out ulong host) || host == 0
            || !int.TryParse(parts[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int seed))
            return null;
        return new Place { Host = host, Seed = seed, HostName = parts.Length > 3 ? parts[3] : "" };
    }

    /// <summary>The remembered run, or null.</summary>
    public static Place Current
    {
        get
        {
            if (!_loaded)
            {
                _loaded = true;
                try
                {
                    _place = File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : null;
                }
                catch (Exception e)
                {
                    Plugin.Log?.LogWarning("[Coop] the remembered run could not be read: " + e.Message);
                    _place = null;
                }
            }
            return _place;
        }
    }

    /// <summary>The window offers "Rejoin the run": a remembered run that this game plays now (its continued save:
    /// the same seed) while no session runs.</summary>
    public static bool Offers(Place place, int? runSeedNow, bool sessionLive) =>
        place != null && place.Host != 0 && !sessionLive && runSeedNow.HasValue && runSeedNow.Value == place.Seed;

    /// <summary>A client in the host's run: remember it (the file is written only when something changed).</summary>
    public static void Remember(ulong host, string hostName, int seed)
    {
        if (host == 0)
            return;
        var place = new Place { Host = host, HostName = hostName ?? "", Seed = seed };
        if (place.Equals(Current))
            return;
        _place = place;
        try
        {
            File.WriteAllText(FilePath, Format(place));
        }
        catch (Exception e)
        {
            Plugin.Log?.LogWarning("[Coop] the run could not be remembered: " + e.Message);
        }
        Plugin.Log?.LogInfo(FormattableString.Invariant($"[Coop] remembered the run with {place.HostName} (seed {seed}) for a rejoin after a crash"));
        Trace("rejoin-remembered", place.HostName, seed);
    }

    /// <summary>Nothing to go back to any more.</summary>
    public static void Forget(string why)
    {
        if (Current == null)
            return;
        _place = null;
        try
        {
            if (File.Exists(FilePath))
                File.Delete(FilePath);
        }
        catch (Exception e)
        {
            Plugin.Log?.LogWarning("[Coop] the remembered run could not be removed: " + e.Message);
        }
        Plugin.Log?.LogInfo("[Coop] forgot the remembered run: " + why);
        Trace("rejoin-forgotten", why, double.NaN);
    }

    /// <summary>Tests: read the file again.</summary>
    internal static void Reload()
    {
        _loaded = false;
        _place = null;
    }
}
