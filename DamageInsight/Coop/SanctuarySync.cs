using System;
using DamageInsight.Coop.Rules;
using HarmonyLib;
using Level.EssenceSanctuary;
using UnityEngine;

namespace DamageInsight.Coop;

/// <summary>
/// The Essence Sanctuary in co-op (COOP_LOG 80 p; Umut 2026-12-06: "it generates differently for everyone, and
/// everyone can apparently trigger the patrols for the other coops and walk through walls cause they have a different
/// map generated. There, only the coop should be able to start it and everyone goes down to the same map, and everyone
/// should get the quintessence at the top as a reward").
/// <para>
/// The room (bundles of the special map EssenceSanctuary): at map start Events/Instantiate generates its four areas,
/// each <see cref="Area.Initialize"/> instantiating one of its room pieces with the game's own random
/// (`_roomsForThisArea.Random()`) and pasting its tiles into the base terrain; the pieces hold the Carleon patrols
/// (`Room*/Objects[off]/BD_CaerleonPatrol`) and move the area's Machinary. So every game had other floors, walls,
/// patrols and machine spots.
/// </para>
/// <para>
/// Step 1: in a co-op session each area picks its piece from the run's seed, the room and the area's name, the same
/// on every game. Step 2: the boy's Greeting ends with "accept" -> TransitTo(Accepted) + Events/Event Start (doors,
/// machines, Area.Accept switches the pieces' Objects with the patrols on), on the accepting player's game only.
/// Now Event Start is a shared runnable (SharedScenes.RunnableStarting: a client asks, the host runs it for
/// everyone, once per room) and every game's boy goes to Accepted with it; the machines' press scenes are shared
/// (SharedScenes.IsSharedLogic), so the room's Clear and the altar's quintessence come on every game; the patrols
/// are the host's (EnemySync.IsSanctuaryPatrol, bound by their path, the same on every game after step 1).
/// </para>
/// </summary>
// REVIEW(fable): Area.Initialize replaced in co-op (the same body with a seeded pick). Not in a game yet.
[HarmonyPatch(typeof(Area), nameof(Area.Initialize))]
internal static class SanctuarySync
{
    private static bool Prefix(Area __instance)
    {
        try
        {
            if (CoopWorld.Current?.Active != true)
                return true;
            var rooms = __instance._roomsForThisArea;
            if (rooms == null || rooms.Length == 0)
                return true;
            int index = Pick(Data.GameData.Save.instance.randomSeed, CoopWorld.CurrentRoom(), __instance.name, rooms.Length);
            var piece = rooms[index];
            if (piece == null)
                return true;
            __instance._room = UnityEngine.Object.Instantiate(piece, __instance.transform);
            __instance._room.Initialize(__instance._baseTilemap, __instance._machine);
            CoopTrace.Write("sanctuary-room", CoopWorld.CurrentRoom(), index, __instance.name, piece.name, amount: rooms.Length);
            return false;
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning("[Coop] Essence Sanctuary room piece: " + e.Message + " (the game's own pick)");
            return true;
        }
    }

    /// <summary>The room's main start (Events/Event Start), not a machine's own "Event Start".</summary>
    internal static bool IsStart(Runnables.Runnable run) =>
        run != null && run.name == "Event Start" && run.transform.parent != null && run.transform.parent.name == "Events"
        && run.GetComponentInParent<Level.Map>() is { } map && map.GetComponentInChildren<Area>(true) != null;

    /// <summary>The sanctuary's own state machine goes to Accepted (the boy doesn't offer the start again).</summary>
    private static void Accepted(Runnables.Runnable start)
    {
        var root = start.transform.parent.parent; // EssenceSanctuary/Events -> EssenceSanctuary
        var machine = root != null ? root.Find("State")?.GetComponent<Runnables.States.StateMachine>() : null;
        var accepted = machine != null ? machine.transform.Find("Accepted")?.GetComponent<Runnables.States.State>() : null;
        if (accepted != null && machine.currentState != accepted)
            machine.TransitTo(accepted);
    }

    /// <summary>The room's start on every game: shared like a scene (a client asks, the host starts it for all).</summary>
    [HarmonyPatch(typeof(Runnables.InvokeUnityEvent), nameof(Runnables.InvokeUnityEvent.Run))]
    public static class StartPatch
    {
        private static bool Prefix(Runnables.InvokeUnityEvent __instance)
        {
            try
            {
                if (CoopWorld.Current?.Active != true || !IsStart(__instance))
                    return true;
                if (SharedScenes.Current?.RunnableStarting(__instance) == false)
                    return false; // a client: the host's word starts it here
                Accepted(__instance);
                CoopTrace.Write("sanctuary-start", CoopWorld.CurrentRoom());
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[Coop] Essence Sanctuary start: " + e.Message);
                return true;
            }
        }
    }

    /// <summary>The piece of one area: from the run's seed, the room and the area's name, the same on every game.</summary>
    internal static int Pick(int runSeed, uint room, string area, int count)
    {
        if (count <= 1)
            return 0;
        uint hash = 2166136261;
        foreach (char c in area ?? "")
            hash = (hash ^ c) * 16777619;
        var random = CoopRandom.ForRoom(runSeed, (int)(room ^ hash), CoopRandom.Purpose.SanctuaryRoom);
        return Math.Min(count - 1, (int)(random.NextDouble() * count));
    }
}
