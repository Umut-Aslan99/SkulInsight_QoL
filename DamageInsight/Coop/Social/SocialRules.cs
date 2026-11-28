using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DamageInsight.Coop.Social;

/// <summary>
/// The plain rules of the social co-op features (docs/coop/SPECS_0.18.0.md S1-S5), without Unity, so the tests reach
/// them: a chat line's cleaning and length, the gap between lines and stickers, the Steam-friend consent of matchmade
/// partners, and the lasting key that stands for a player in files a player may share.
/// </summary>
internal static class SocialRules
{
    /// <summary>Umut 2026-11-28: short lines, "so long discussions dont start" (his range 50-80).</summary>
    public const int MaxChatChars = 60;

    /// <summary>A chat line on the wire: 60 UTF-16 characters are at most 180 UTF-8 bytes.</summary>
    public const int MaxChatBytes = 240;

    /// <summary>One line per second at most; a sticker every 1.5 s.</summary>
    public const double ChatGapSeconds = 1.0, StickerGapSeconds = 1.5;

    /// <summary>The stickers of the wheel (tools/art/stickers.py, approved by Umut 2026-11-28 7595f9b), in wheel order
    /// from the top, clockwise.</summary>
    public static readonly string[] Stickers = { "thumbs-up", "bony-heart", "go", "gg", "wait", "help", "oops", "tear" };

    /// <summary>The bony heart: also what pops above a player who got a heart (S2).</summary>
    public const int HeartSticker = 1;

    /// <summary>The wheel's slot for a pointing direction (x right, y up), or -1 inside the dead zone. Slot 0 is at the
    /// top, the rest clockwise, each 45 degrees wide.</summary>
    public static int WheelSlot(float x, float y, float deadZone)
    {
        if (x * x + y * y < deadZone * deadZone)
            return -1;
        double angle = Math.Atan2(x, y) * 180.0 / Math.PI; // 0 = up, 90 = right
        if (angle < 0)
            angle += 360.0;
        return (int)((angle + 22.5) / 45.0) % 8;
    }

    /// <summary>A chat line fit to send and show: no control characters (a newline becomes a space), runs of spaces
    /// made one, trimmed, at most <see cref="MaxChatChars"/> characters (never splitting a surrogate pair). Empty when
    /// nothing is left.</summary>
    public static string CleanChat(string text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var sb = new StringBuilder(Math.Min(text.Length, MaxChatChars + 8));
        bool space = false;
        foreach (char c in text)
        {
            bool isSpace = char.IsWhiteSpace(c) || char.IsControl(c);
            // zero-width and direction marks: no use in a chat line, and they hide text
            if (c is '​' or '‌' or '‍' or '‎' or '‏' or '‪' or '‫' or '‬'
                or '‭' or '‮' or '⁦' or '⁧' or '⁨' or '⁩' or '﻿')
                continue;
            if (isSpace)
            {
                space = sb.Length > 0;
                continue;
            }
            if (space)
            {
                sb.Append(' ');
                space = false;
            }
            sb.Append(c);
        }
        string s = sb.ToString();
        if (s.Length > MaxChatChars)
        {
            int cut = MaxChatChars;
            if (char.IsHighSurrogate(s[cut - 1]))
                cut--;
            s = s.Substring(0, cut).TrimEnd();
        }
        return s;
    }

    /// <summary>Rich text tags would let a line change its colour or size: shown as typed (TMP's noparse).</summary>
    public static string NoTags(string text) => "<noparse>" + (text ?? "").Replace("</noparse>", "</ noparse>") + "</noparse>";

    /// <summary>The key that stands for a player in the run history (a file the player may share, and that goes into
    /// the co-op run logs): never the Steam id itself (SPECS_0.18.0 privacy). The same on every game, so the parts of a
    /// run still meet; 0 (no id) stays "".</summary>
    public static string PlayerKey(ulong id)
    {
        if (id == 0)
            return "";
        using var sha = SHA256.Create();
        byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes("SkulInsight co-op player:" + id.ToString(CultureInfo.InvariantCulture)));
        var sb = new StringBuilder("k", 17);
        for (int i = 0; i < 8; i++)
            sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    /// <summary>A real Steam account's id (individual accounts start at 76561197960265728); the test copies' made-up ids
    /// (76561190000000000 + n) are not.</summary>
    public static bool IsRealSteamId(ulong id) => id >= 76561197960265728UL && id < 76561202255233023UL;
}

/// <summary>Spacing out what a player sends: true when the gap since the last one has passed (and takes the slot).</summary>
internal sealed class RateGate
{
    private readonly double _gap;
    private double _last = double.NegativeInfinity;

    public RateGate(double gapSeconds) => _gap = gapSeconds;

    public bool TryPass(double now)
    {
        if (now - _last < _gap)
            return false;
        _last = now;
        return true;
    }

    public double WaitLeft(double now) => Math.Max(0, _gap - (now - _last));
}

/// <summary>
/// Steam-friend consent between matchmade partners (Umut 2026-11-28: Steam accounts must not leak to strangers): the
/// "Add Steam friend" button appears only once BOTH pressed "share Steam profile". Kept per session in memory, by slot;
/// a player who leaves is forgotten. In a Steam lobby (friends) no consent is needed.
/// </summary>
internal sealed class FriendConsent
{
    private readonly HashSet<int> _iOffered = new(), _theyOffered = new();

    public bool Offered(int slot) => _iOffered.Contains(slot);

    public bool TheyOffered(int slot) => _theyOffered.Contains(slot);

    public bool Agreed(int slot) => Offered(slot) && TheyOffered(slot);

    /// <summary>This player's button: offers or takes the offer back. Returns the new state.</summary>
    public bool Toggle(int slot)
    {
        if (!_iOffered.Remove(slot))
            _iOffered.Add(slot);
        return _iOffered.Contains(slot);
    }

    /// <summary>The other player's offer (on) or taking it back (off). True when it changed.</summary>
    public bool Heard(int slot, bool on) => on ? _theyOffered.Add(slot) : _theyOffered.Remove(slot);

    public void Forget(int slot)
    {
        _iOffered.Remove(slot);
        _theyOffered.Remove(slot);
    }

    public IEnumerable<int> MyOffers => _iOffered;
}
