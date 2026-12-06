using System;
using CutScenes.Shots.Sequences;
using HarmonyLib;
using Level;
using UnityEngine;

namespace DamageInsight.Coop;

/// <summary>
/// Leaving a room without doors is a vote (COOP_LOG 80 l; Umut 2026-12-06: "the guy where people talk to, to exit
/// this dark ability shop zone needs to be like a vote as well, to continue"). The Dark Mirror's Lands Between (the
/// Watch Fire's room, LandsBetween_*) has no doors: its Ghost (OpenGhostContentSelector, "Exit") runs
/// Runnables.LoadNextMap. Before: the host's Exit took everyone along at once, also a teammate still at the Watch
/// Fire's shop; a teammate's Exit did nothing (only the host loads rooms).
/// <para>
/// Now the Ghost's Exit is a press on the door vote's one door (door 0, the one LoadNextMap() loads): the same rules,
/// panel and messages as doors (CoopDoors). The party leaves when everyone chose Exit; a player who hasn't yet holds
/// it up like a reward (at most Coop/RewardWaitSeconds after the first Exit), then the vote's countdown runs; Exit
/// again takes the vote back. Setting Coop/ExitVote.
/// </para>
/// </summary>
// REVIEW(fable): a scene event (Runnables.LoadNextMap below the Ghost) skipped and turned into a door vote press; the
// host's result loads door 0 through LevelManager.LoadNextMap as for doors. Not run in a game yet.
internal sealed partial class CoopDoors
{
    private const int ExitDoor = (int)NodeIndex.Node1;

    private static Map _exitMap;
    private static OpenGhostContentSelector _exit;

    /// <summary>The room's exit NPC (the Ghost), or null; looked up once per map.</summary>
    private static OpenGhostContentSelector Exit()
    {
        var map = Map.Instance;
        if (map != _exitMap)
        {
            _exitMap = map;
            _exit = map != null ? map.GetComponentInChildren<OpenGhostContentSelector>(true) : null;
        }
        return _exit;
    }

    /// <summary>A room whose way on is the Ghost's Exit (no doors of its own).</summary>
    private static bool ExitRoom() => Exit() != null && Gates().Count == 0;

    /// <summary>The Ghost's picture for the vote panel.</summary>
    private static SpriteRenderer ExitPicture()
    {
        var exit = Exit();
        if (exit == null)
            return null;
        var body = exit.transform.Find("Body");
        return body != null ? body.GetComponent<SpriteRenderer>() : exit.GetComponentInChildren<SpriteRenderer>(true);
    }

    /// <summary>The patch: a LoadNextMap event ran on this game. True = it was the Ghost's Exit, now this player's vote.</summary>
    private bool PressExit(Runnables.LoadNextMap run)
    {
        if (Plugin.CoopExitVote?.Value == false || !_world.Active || run == null || !ExitRoom())
            return false;
        if (run.GetComponentInParent<OpenGhostContentSelector>() == null)
            return false; // another scene's LoadNextMap
        if (!_world.RoomLoaded || _world.Busy)
            return true; // loading: the press is lost, never a room change of this game alone
        uint room = CoopWorld.CurrentRoom();
        double now = Time.realtimeSinceStartupAsDouble;
        CoopTrace.Write("exit-press", room, ExitDoor, slot: _session.LocalSlot);
        PressDoor(room, ExitDoor, now, null, Vector3.zero);
        return true;
    }

    [HarmonyPatch(typeof(Runnables.LoadNextMap), nameof(Runnables.LoadNextMap.Run))]
    public static class ExitPatch
    {
        private static bool Prefix(Runnables.LoadNextMap __instance)
        {
            try
            {
                return Current?.PressExit(__instance) != true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[Coop] the Ghost's exit: " + e.Message);
                return true;
            }
        }
    }
}
