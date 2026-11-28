using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DamageInsight.Coop.Net;
using DamageInsight.Coop.Social;

namespace DamageInsight.Coop;

/// <summary>
/// The social side of a co-op game (docs/coop/SPECS_0.18.0.md): Steam friends (S1), hearts (S2), stickers (S3) and
/// the chat (S4). One object per session (CoopRuntime makes it with the others); every message is relayed by the host
/// so 3-4 players hear each other. The UI listens to the static events (CoopChat, StickerView, the Co-op window).
/// Logging rule (SPECS "Release TODAY"): one "[Coop] ..." line per action and a trace row, counts only, never chat
/// text and never a Steam id.
/// </summary>
// REVIEW(fable): four new relayed messages (54 Sticker, 55 PlayerHeart, 56 ChatLine, 57 FriendOffer; REVIEW_QUEUE 33).
internal sealed class CoopSocial
{
    public static CoopSocial Current { get; private set; }

    /// <summary>A chat line to show: the writer's slot and name, the cleaned text (the own line too).</summary>
    public static event Action<int, string, string> ChatHeard;
    /// <summary>A sticker to pop above a player's head: the slot and the sticker's index (own too).</summary>
    public static event Action<int, int> StickerHeard;
    /// <summary>A heart given: from, to (slots).</summary>
    public static event Action<int, int> HeartHeard;

    /// <summary>Muted players (their chat and stickers hidden) by player id: for this game start, also across sessions.</summary>
    private static readonly HashSet<ulong> Muted = new();

    private readonly CoopSession _session;
    private readonly NetWriter _writer = new(SocialRules.MaxChatBytes + 8);
    private readonly RateGate _chatGate = new(SocialRules.ChatGapSeconds), _stickerGate = new(SocialRules.StickerGapSeconds);
    private readonly HashSet<int> _heartsGiven = new();

    public FriendConsent Friends { get; } = new();

    /// <summary>Matchmade (strangers): friend consent, hearts and block apply. Else a Steam lobby or a test session.</summary>
    public bool MatchSession { get; }

    /// <summary>A Steam session (real Steam ids): the friend buttons work. Test copies (UDP) have made-up ids.</summary>
    public bool SteamSession { get; }

    /// <summary>The match id the server gave (hearts name it); "" outside matchmaking.</summary>
    public string MatchId { get; }

    public CoopSession Session => _session;

    public CoopSocial(CoopSession session, bool matchSession, bool steamSession, string matchId)
    {
        _session = session;
        MatchSession = matchSession;
        SteamSession = steamSession;
        MatchId = matchId ?? "";
        Current = this;
        foreach (var type in new[] { MessageType.Sticker, MessageType.PlayerHeart, MessageType.ChatLine, MessageType.FriendOffer })
        {
            session.SetRelay(type);
            session.RegisterHandler(type, OnMessage);
        }
        session.PlayerJoined += OnJoined;
        session.PlayerLeft += OnLeft;
        foreach (var player in session.Roster)
            OnJoined(player);
        CoopTrace.Write("social", what: (matchSession ? "match" : steamSession ? "steam-lobby" : "test") + " session");
    }

    public void Dispose()
    {
        _session.PlayerJoined -= OnJoined;
        _session.PlayerLeft -= OnLeft;
        if (Current == this)
            Current = null;
    }

    private static double Now => UnityEngine.Time.realtimeSinceStartupAsDouble;

    private void OnJoined(RosterEntry player)
    {
        if (player.Slot == _session.LocalSlot)
            return;
        // Steam's "Recent players" for friends' lobbies only: a matchmade stranger's profile stays out (Umut 2026-11-28)
        if (SteamSession && !MatchSession && Plugin.CoopSteamFriendButtons?.Value != false)
            SteamSocial.PlayedWith(player.PlayerId);
        // the public heart counts of a matchmade partner and this player (S2), once per game start
        if (MatchSession && Plugin.CoopHearts?.Value != false)
            CoopRuntime.Instance?.Matchmaking?.WantHearts(new[] { player.PlayerId, OwnId });
        // the newcomer hears this game's friend offers again (a rejoin keeps its slot)
        foreach (int slot in Friends.MyOffers.ToList())
            if (slot == player.Slot)
                SendOffer(slot, true);
    }

    private void OnLeft(RosterEntry player, LeaveReason why)
    {
        if (!LeaveReasons.IsDrop(why))
            Friends.Forget(player.Slot);
    }

    // ---------------------------------------------------------------- S1 Steam friend

    /// <summary>What the friend chip on a teammate's row shows.</summary>
    public enum FriendChip { Hidden, Offer, Waiting, Add }

    public FriendChip FriendChipOf(RosterEntry player)
    {
        if (player == null || player.Slot == _session.LocalSlot || Plugin.CoopSteamFriendButtons?.Value == false)
            return FriendChip.Hidden;
        if (SteamSession && SteamSocial.IsFriend(player.PlayerId))
            return FriendChip.Hidden;
        if (!MatchSession)
            return FriendChip.Add; // a friend's lobby (or the window test): straight to Steam's dialog
        if (Friends.Agreed(player.Slot))
            return FriendChip.Add;
        return Friends.Offered(player.Slot) ? FriendChip.Waiting : FriendChip.Offer;
    }

    /// <summary>The friend chip was pressed. Returns the line the window shows (or null).</summary>
    public string PressFriend(RosterEntry player)
    {
        switch (FriendChipOf(player))
        {
            case FriendChip.Add:
                if (!SteamSession)
                    return null; // the window test: nothing to open
                bool opened = SteamSocial.AddFriend(player.PlayerId);
                Plugin.Log.LogInfo("[Coop] Steam friend: add dialog for slot " + player.Slot + (opened ? " opened" : " failed"));
                CoopTrace.Write("friend-add", slot: player.Slot, what: opened ? "opened" : "failed");
                return opened ? null : Lang.Loc.T("The Steam overlay did not open: switch it on in Steam (Settings, In game).");
            case FriendChip.Offer:
            case FriendChip.Waiting:
                bool on = Friends.Toggle(player.Slot);
                SendOffer(player.Slot, on);
                Plugin.Log.LogInfo("[Coop] Steam friend: offer to slot " + player.Slot + (on ? " sent" : " taken back") +
                                   (Friends.Agreed(player.Slot) ? " (both agreed)" : ""));
                CoopTrace.Write("friend-offer", slot: player.Slot, what: on ? "on" : "off");
                return null;
            default:
                return null;
        }
    }

    private void SendOffer(int slot, bool on)
    {
        _writer.Reset();
        _writer.WriteByte((byte)slot);
        _writer.WriteBool(on);
        _session.Broadcast(MessageType.FriendOffer, _writer, Delivery.Reliable);
    }

    // ---------------------------------------------------------------- S2 hearts

    /// <summary>Hearts are for matchmade partners only (a public count: friends would heart each other).</summary>
    public bool CanHeart(RosterEntry player) =>
        player != null && player.Slot != _session.LocalSlot && MatchSession && Plugin.CoopHearts?.Value != false;

    public bool HeartGiven(int slot) => _heartsGiven.Contains(slot);

    /// <summary>Gives a teammate this match's heart (once per teammate per match: the server's rule too).</summary>
    public bool GiveHeart(RosterEntry player)
    {
        if (!CanHeart(player) || !_heartsGiven.Add(player.Slot))
            return false;
        _writer.Reset();
        _writer.WriteByte((byte)player.Slot);
        _session.Broadcast(MessageType.PlayerHeart, _writer, Delivery.Reliable);
        HeartHeard?.Invoke(_session.LocalSlot, player.Slot);
        CoopRuntime.Instance?.Matchmaking?.GiveHeart(MatchId, OwnId, player.PlayerId);
        Plugin.Log.LogInfo("[Coop] hearts: gave slot " + player.Slot + " a heart");
        CoopTrace.Write("heart", slot: player.Slot, what: "given");
        return true;
    }

    private ulong OwnId => _session.PlayerAt(_session.LocalSlot)?.PlayerId ?? 0;

    // ---------------------------------------------------------------- S3 stickers

    /// <summary>Shows a sticker above this player's head on every game. False while the gap since the last one runs.</summary>
    public bool SendSticker(int sticker)
    {
        if ((uint)sticker >= SocialRules.Stickers.Length || Plugin.CoopStickers?.Value == false || !_stickerGate.TryPass(Now))
            return false;
        _writer.Reset();
        _writer.WriteByte((byte)sticker);
        _session.Broadcast(MessageType.Sticker, _writer, Delivery.Reliable);
        StickerHeard?.Invoke(_session.LocalSlot, sticker);
        Plugin.Log.LogInfo("[Coop] stickers: sent " + SocialRules.Stickers[sticker]);
        CoopTrace.Write("sticker", slot: _session.LocalSlot, what: SocialRules.Stickers[sticker]);
        return true;
    }

    // ---------------------------------------------------------------- S4 chat

    /// <summary>Sends a chat line. Null when sent, else why not (shown to the player).</summary>
    public string SendChat(string text)
    {
        string line = SocialRules.CleanChat(text);
        if (line.Length == 0)
            return "";
        if (!_chatGate.TryPass(Now))
            return Lang.Loc.T("Slow down: one line per second.");
        _writer.Reset();
        _writer.WriteString(line, SocialRules.MaxChatBytes);
        int sent = _session.Broadcast(MessageType.ChatLine, _writer, Delivery.Reliable);
        ChatHeard?.Invoke(_session.LocalSlot, NameOf(_session.LocalSlot), line);
        Plugin.Log.LogInfo(FormattableString.Invariant($"[Coop] chat: sent a line ({line.Length} chars, to {sent})"));
        CoopTrace.Write("chat", slot: _session.LocalSlot, what: "sent", amount: line.Length);
        return null;
    }

    // ---------------------------------------------------------------- mute / block

    public bool IsMuted(int slot)
    {
        var player = _session.PlayerAt(slot);
        return player != null && (Muted.Contains(player.PlayerId) || BlockList.Contains(SocialRules.PlayerKey(player.PlayerId)));
    }

    public void ToggleMute(RosterEntry player)
    {
        if (player == null || player.Slot == _session.LocalSlot)
            return;
        bool on = Muted.Add(player.PlayerId) || !Muted.Remove(player.PlayerId);
        Plugin.Log.LogInfo("[Coop] mute: slot " + player.Slot + (on ? " muted" : " unmuted"));
        CoopTrace.Write("mute", slot: player.Slot, what: on ? "on" : "off");
    }

    /// <summary>Block (matchmade partners): muted, and the matchmaker never pairs the two again (the queue ticket
    /// carries the block list). Kept in a file; the Co-op window's block list undoes it.</summary>
    public bool ToggleBlock(RosterEntry player)
    {
        if (player == null || player.Slot == _session.LocalSlot || !MatchSession)
            return false;
        string key = SocialRules.PlayerKey(player.PlayerId);
        bool on = !BlockList.Contains(key);
        if (on)
            BlockList.Add(key, player.Name);
        else
            BlockList.Remove(key);
        Plugin.Log.LogInfo("[Coop] block: slot " + player.Slot + (on ? " blocked" : " unblocked") + " (" + BlockList.Count + " on the list)");
        CoopTrace.Write("block", slot: player.Slot, what: on ? "on" : "off");
        return on;
    }

    public bool IsBlocked(RosterEntry player) => player != null && BlockList.Contains(SocialRules.PlayerKey(player.PlayerId));

    // ---------------------------------------------------------------- receiving

    private string NameOf(int slot) => _session.PlayerAt(slot)?.Name ?? FormattableString.Invariant($"Player {slot + 1}");

    private void OnMessage(GameMessage message, NetReader payload)
    {
        int from = message.FromSlot;
        if (from == _session.LocalSlot)
            return;
        try
        {
            switch (message.Type)
            {
                case MessageType.ChatLine:
                {
                    string line = SocialRules.CleanChat(payload.ReadString(SocialRules.MaxChatBytes));
                    bool shown = line.Length > 0 && !IsMuted(from) && Plugin.CoopChat?.Value != false;
                    if (shown)
                    {
                        UI.ChatFonts.Ensure(line);
                        ChatHeard?.Invoke(from, NameOf(from), line);
                    }
                    Plugin.Log.LogInfo(FormattableString.Invariant($"[Coop] chat: got a line from slot {from} ({line.Length} chars, {(shown ? "shown" : "hidden")})"));
                    CoopTrace.Write("chat", slot: from, what: shown ? "got" : "hidden", amount: line.Length);
                    break;
                }
                case MessageType.Sticker:
                {
                    int sticker = payload.ReadByte();
                    bool shown = sticker < SocialRules.Stickers.Length && !IsMuted(from) && Plugin.CoopShowStickers?.Value != false;
                    if (shown)
                        StickerHeard?.Invoke(from, sticker);
                    Plugin.Log.LogInfo("[Coop] stickers: got " + (sticker < SocialRules.Stickers.Length ? SocialRules.Stickers[sticker] : "#" + sticker) +
                                       " from slot " + from + (shown ? "" : " (hidden)"));
                    CoopTrace.Write("sticker", slot: from, what: shown ? "got" : "hidden");
                    break;
                }
                case MessageType.PlayerHeart:
                {
                    int to = payload.ReadByte();
                    HeartHeard?.Invoke(from, to);
                    Plugin.Log.LogInfo("[Coop] hearts: slot " + from + " gave slot " + to + " a heart");
                    CoopTrace.Write("heart", slot: from, what: "to " + to.ToString(CultureInfo.InvariantCulture));
                    break;
                }
                case MessageType.FriendOffer:
                {
                    int target = payload.ReadByte();
                    bool on = payload.ReadBool();
                    if (target != _session.LocalSlot)
                        break; // an offer between two others (3-4 players)
                    if (Friends.Heard(from, on))
                    {
                        Plugin.Log.LogInfo("[Coop] Steam friend: slot " + from + (on ? " offers" : " took the offer back") +
                                           (Friends.Agreed(from) ? " (both agreed)" : ""));
                        CoopTrace.Write("friend-offer", slot: from, what: on ? "heard on" : "heard off");
                    }
                    break;
                }
            }
        }
        catch (NetReadException e)
        {
            Plugin.Log.LogWarning("[Coop] social: a broken " + message.Type + " from slot " + from + " (" + e.Message + ")");
        }
    }
}

/// <summary>
/// The players this player blocked (Umut 2026-11-28: "never queue me up with that person again"): their lasting key
/// (<see cref="SocialRules.PlayerKey"/>, never the Steam id) and the name they had, one per line in
/// BepInEx/DamageInsight/coop_blocked.txt. The queue ticket sends the keys; the Co-op window lists the names to undo.
/// </summary>
internal static class BlockList
{
    public const int Max = 200;
    private static List<(string key, string name)> _entries;

    internal static string PathOverride;
    private static string FilePath => PathOverride ?? Path.Combine(ModData.Root, "coop_blocked.txt");

    private static List<(string key, string name)> Entries => _entries ??= Load();

    public static int Count => Entries.Count;

    public static IReadOnlyList<(string key, string name)> All => Entries;

    public static bool Contains(string key) => !string.IsNullOrEmpty(key) && Entries.Any(e => e.key == key);

    public static void Add(string key, string name)
    {
        if (string.IsNullOrEmpty(key) || Contains(key))
            return;
        Entries.Add((key, Protocol.CleanName(name, 0).Replace('\t', ' ')));
        while (Entries.Count > Max)
            Entries.RemoveAt(0);
        Save();
    }

    public static void Remove(string key)
    {
        if (Entries.RemoveAll(e => e.key == key) > 0)
            Save();
    }

    public static IEnumerable<string> Keys => Entries.Select(e => e.key);

    internal static void Reload() => _entries = null;

    private static List<(string key, string name)> Load()
    {
        var list = new List<(string, string)>();
        try
        {
            if (!File.Exists(FilePath))
                return list;
            foreach (string raw in File.ReadAllLines(FilePath))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                    continue;
                int tab = line.IndexOf('\t');
                string key = tab < 0 ? line : line.Substring(0, tab);
                if (key.Length == 17 && key[0] == 'k' && !list.Any(e => e.Item1 == key))
                    list.Add((key, tab < 0 ? "" : line.Substring(tab + 1)));
            }
        }
        catch (Exception e)
        {
            Plugin.Log?.LogWarning("[Coop] block: the block list could not be read (" + e.Message + ")");
        }
        return list;
    }

    private static void Save()
    {
        try
        {
            var lines = new List<string> { "# SkulInsight co-op: players you blocked (the matchmaker never pairs you again). Undo in the Co-op window." };
            lines.AddRange(Entries.Select(e => e.key + "\t" + e.name));
            File.WriteAllLines(FilePath, lines);
        }
        catch (Exception e)
        {
            Plugin.Log?.LogWarning("[Coop] block: the block list could not be saved (" + e.Message + ")");
        }
    }
}
