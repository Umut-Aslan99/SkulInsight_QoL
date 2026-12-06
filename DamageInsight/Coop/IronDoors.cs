using System;
using System.Collections.Generic;
using Characters;
using HarmonyLib;
using Level.Traps;

namespace DamageInsight.Coop;

/// <summary>
/// Chapter 4's iron doors (Level.Traps.IronDoor: the "Trap Cage" groups of a map, two doors each) are run by the host
/// (COOP_LOG 80, Umut's U10). A cage has a Close zone (EnterZone -> cut scene -> IronDoor.Activate: the door's
/// character comes on, its down move plays, its block collider closes the way) and an Open trigger (WaveOnClear ->
/// Deactivate: up move, collider off). A door is also a Character with health, so both games bind it like an enemy.
/// <para>
/// Umut's run 2026-12-05 (client, DM ch4 map "19"): the host's player walked into cage A. The client's Close zone
/// counts only its own player (<see cref="OwnZoneTriggers"/>), so the client's Activate never ran; but the host moved
/// its door, and <see cref="ActivateLikeHost"/> switched the door's character on by itself: the block collider came on
/// with it, without the down move (no picture: an invisible wall) and with the trap still "not activated", so the
/// client's Open later did nothing. The host's door went up and off; every hit on the client's door was refused
/// ("not active"). Umut needed F6 twice to get past.
/// </para>
/// <para>
/// Now the host sends every real change of a door (<see cref="EnemyEventKind.Trap"/>: the door character's id, on or
/// off) and a client runs the trap's own Activate / Deactivate from that event only: its own Close and Open don't
/// move doors in co-op, and <see cref="ActivateLikeHost"/> leaves door characters alone. [DECISION] The cage closes
/// when the HOST's player walks in (its Close zone counts the host's player only); a client outside then breaks a
/// door to get in (hits go to the host, whose door is on), as a solo player breaks out.
/// </para>
/// </summary>
// REVIEW(fable): a new enemy event kind (Trap = 11; older clients read it as an unknown kind and skip it), host
// authority over a level trap, and a skipped game method on clients (trigger 1, 2, 4); built from the prefab and
// Umut's trace, not yet seen in a game.
internal sealed partial class EnemySync
{
    /// <summary>Client: a door change from the host is being applied (the trap's own methods may run).</summary>
    private static bool _applyingTrap;
    private readonly Dictionary<Character, IronDoor> _doorOf = new();
    private Level.Map _doorsMap;
    private readonly HashSet<ushort> _doorWaitTraced = new();

    /// <summary>The iron door whose character this is, or null (one walk over the map per map).</summary>
    private IronDoor DoorOf(Character character)
    {
        if (character == null || _map == null)
            return null;
        if (_doorsMap != _map)
        {
            _doorsMap = _map;
            _doorOf.Clear();
            _doorWaitTraced.Clear();
            DoorPatches.Forget();
            foreach (var door in _map.GetComponentsInChildren<IronDoor>(true))
                if (door != null && door._character != null)
                    _doorOf[door._character] = door;
        }
        return _doorOf.TryGetValue(character, out var found) ? found : null;
    }

    /// <summary>Client, in <see cref="ActivateLikeHost"/>: a door's character comes on only with its trap (the host's
    /// <see cref="EnemyEventKind.Trap"/>), never by itself (that was the invisible wall of U10).</summary>
    private bool IsDoorWaitingForTrap(ushort id, Character enemy)
    {
        if (DoorOf(enemy) == null)
            return false;
        if (_doorWaitTraced.Add(id))
            CoopTrace.Write("door-waits-for-trap", _room, id, CoopTrace.NameOf(enemy), "a door comes on with the host's trap event only");
        return true;
    }

    /// <summary>Host: a door really changed (closed or opened): every client does the same to its door.</summary>
    private void OnHostDoor(IronDoor door, bool on)
    {
        if (!IsHost || _map == null || door == null || door._character == null)
            return;
        if (!_ids.TryGetValue(door._character, out var id))
        {
            CoopTrace.Write("trap-unbound", _room, name: door.name, what: on ? "closed" : "opened");
            return;
        }
        CoopTrace.Write("trap-sent", _room, id, CoopTrace.NameOf(door._character), on ? "closed" : "opened");
        SendEvent(new EnemyEvent { Kind = EnemyEventKind.Trap, NetId = id, Extra = (byte)(on ? 1 : 0) });
    }

    /// <summary>Client: the host's door change, with the trap's own method (down / up move, block collider).</summary>
    private void PlayTrap(EnemyEvent e)
    {
        var character = EnemyOf(e.NetId);
        var door = DoorOf(character);
        if (door == null || character.health == null || character.health.dead)
        {
            CoopTrace.Write("trap-missing", _room, e.NetId, CoopTrace.NameOf(character),
                character == null ? WhyMissing(e.NetId) : door == null ? "not a door here" : "broken here");
            return;
        }
        bool on = e.Extra != 0;
        _applyingTrap = true;
        try
        {
            if (on)
                door.Activate();
            else
                door.Deactivate();
        }
        finally
        {
            _applyingTrap = false;
        }
        CoopTrace.Write("trap-applied", _room, e.NetId, CoopTrace.NameOf(character),
            (on ? "closed" : "opened") + (door.activated == on ? "" : " (refused: " + (door.activated ? "still closed" : "still open") + ")"));
    }

    /// <summary>The game's door methods: on a client in co-op they run only for the host's event; on the host a real
    /// change goes out.</summary>
    [HarmonyPatch]
    public static class DoorPatches
    {
        private static readonly HashSet<IronDoor> SkipTraced = new();

        [HarmonyPatch(typeof(IronDoor), nameof(IronDoor.Activate))]
        [HarmonyPrefix]
        private static bool BeforeActivate(IronDoor __instance, out bool __state) => Before(__instance, out __state, "close");

        [HarmonyPatch(typeof(IronDoor), nameof(IronDoor.Activate))]
        [HarmonyPostfix]
        private static void AfterActivate(IronDoor __instance, bool __state) => After(__instance, __state);

        [HarmonyPatch(typeof(IronDoor), nameof(IronDoor.Deactivate))]
        [HarmonyPrefix]
        private static bool BeforeDeactivate(IronDoor __instance, out bool __state) => Before(__instance, out __state, "open");

        [HarmonyPatch(typeof(IronDoor), nameof(IronDoor.Deactivate))]
        [HarmonyPostfix]
        private static void AfterDeactivate(IronDoor __instance, bool __state) => After(__instance, __state);

        private static bool Before(IronDoor door, out bool wasOn, string what)
        {
            wasOn = door != null && door.activated;
            var sync = Current;
            if (sync == null || !sync.IsClient || _applyingTrap || Plugin.CoopEnabled?.Value == false)
                return true;
            if (SkipTraced.Add(door))
                CoopTrace.Write("trap-own-skipped", CoopWorld.CurrentRoom(), name: door != null ? door.name : "?",
                    what: "this game's own " + what + ": the host's game decides the doors");
            return false;
        }

        private static void After(IronDoor door, bool wasOn)
        {
            try
            {
                var sync = Current;
                if (sync != null && sync.IsHost && door != null && door.activated != wasOn)
                    sync.OnHostDoor(door, door.activated);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[Coop] iron door (host): " + e.Message);
            }
        }

        /// <summary>A new map: the trace names a skipped door once per map.</summary>
        internal static void Forget() => SkipTraced.Clear();
    }
}
