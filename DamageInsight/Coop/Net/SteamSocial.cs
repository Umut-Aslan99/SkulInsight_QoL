using System;
using System.Collections.Generic;
using DamageInsight.Coop.Social;
using Steamworks;

namespace DamageInsight.Coop.Net;

/// <summary>
/// Steam's friend features for co-op (SPECS_0.18.0 S1): "Recent players" (SetPlayedWith, Steam lobbies only: a
/// matchmade stranger must not land in Steam's list with their profile), the add-friend dialog of the overlay, and
/// whether someone is a friend already. Like SteamworksLobby every call is guarded: a failure is logged once and
/// answered as "no", never thrown. Test copies (made-up ids) never reach Steam.
/// </summary>
internal static class SteamSocial
{
    private static readonly HashSet<ulong> PlayedWithIds = new();
    private static bool _warned;

    /// <summary>Puts a teammate of a Steam lobby into Steam's "Recent players" (once per id per game start).</summary>
    public static void PlayedWith(ulong id)
    {
        if (!SocialRules.IsRealSteamId(id) || !PlayedWithIds.Add(id))
            return;
        try
        {
            SteamFriends.SetPlayedWith(new CSteamID(id));
            Plugin.Log.LogInfo("[Coop] Steam friend: a teammate added to Steam's recent players");
        }
        catch (Exception e)
        {
            Warn("SetPlayedWith", e);
        }
    }

    /// <summary>Opens Steam's add-friend dialog for this player (the overlay), or the steam:// link when the overlay
    /// is off. False when neither worked.</summary>
    public static bool AddFriend(ulong id)
    {
        if (!SocialRules.IsRealSteamId(id))
            return false;
        try
        {
            if (SteamUtils.IsOverlayEnabled())
            {
                SteamFriends.ActivateGameOverlayToUser("friendadd", new CSteamID(id));
                return true;
            }
        }
        catch (Exception e)
        {
            Warn("the add-friend overlay", e);
        }
        try
        {
            UnityEngine.Application.OpenURL("steam://friends/add/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return true;
        }
        catch (Exception e)
        {
            Warn("steam://friends/add", e);
            return false;
        }
    }

    /// <summary>Already Steam friends (no button needed). False when Steam can't say.</summary>
    public static bool IsFriend(ulong id)
    {
        if (!SocialRules.IsRealSteamId(id))
            return false;
        try
        {
            return SteamFriends.GetFriendRelationship(new CSteamID(id)) == EFriendRelationship.k_EFriendRelationshipFriend;
        }
        catch (Exception e)
        {
            Warn("GetFriendRelationship", e);
            return false;
        }
    }

    private static void Warn(string what, Exception e)
    {
        if (_warned)
            return;
        _warned = true;
        Plugin.Log?.LogWarning($"[Coop] Steam friend: {what} failed ({e.GetType().Name}: {e.Message})");
    }
}
