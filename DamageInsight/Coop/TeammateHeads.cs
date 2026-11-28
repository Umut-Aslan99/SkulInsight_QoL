using System;
using System.Collections.Generic;
using Characters;
using Characters.Actions.Constraints;
using Characters.Operations.Customs;
using HarmonyLib;
using Services;
using Singletons;

namespace DamageInsight.Coop;

/// <summary>
/// Little Bone's thrown head in co-op (Tythos 2026-11-25: "when both players use Rebone at the same time, their
/// positions get swapped"; COOP_LOG 74 T4). The game keeps ONE head: `SkulHeadToTeleport.instance`, the last head
/// that was switched on, by anyone. A teammate's copy throws its head on this game too, so Rebone took this player to
/// the teammate's head, and the copy's Rebone despawned this player's head. In co-op, Rebone and its "a head is out"
/// check now use the newest head that the user of the move threw (the head projectile's owner).
/// </summary>
internal static class TeammateHeads
{
    private static readonly List<SkulHeadToTeleport> Heads = new();

    private static bool InCoop => CoopWorld.Current?.Active == true;

    private static Character LocalPlayer => Singleton<Service>.Instance?.levelManager?.player;

    /// <summary>The newest head out (active) that <paramref name="owner"/> threw; null: none.</summary>
    internal static SkulHeadToTeleport NewestOf(Character owner)
    {
        if (owner == null)
            return null;
        for (int i = Heads.Count - 1; i >= 0; i--)
        {
            var head = Heads[i];
            if (head == null || !head.gameObject.activeSelf)
                continue;
            var projectile = head.GetComponent<Characters.Projectiles.Projectile>();
            if (projectile != null && projectile.owner == owner)
                return head;
        }
        return null;
    }

    [HarmonyPatch(typeof(SkulHeadToTeleport), "OnEnable")]
    public static class Track
    {
        private static void Postfix(SkulHeadToTeleport __instance)
        {
            Heads.RemoveAll(h => h == null);
            Heads.Remove(__instance);
            Heads.Add(__instance); // newest last
            if (Heads.Count > 32)
                Heads.RemoveAt(0);
        }
    }

    [HarmonyPatch(typeof(TeleportToSkulHead), nameof(TeleportToSkulHead.Run), new[] { typeof(Character) })]
    public static class OwnHeadForRebone
    {
        private static bool Prefix(Character owner)
        {
            if (!InCoop)
                return true;
            var head = NewestOf(owner);
            if (head == null)
                return false; // no head of theirs is out (the teammate's is not theirs to use)
            SkulHeadToTeleport.instance = head;
            return true;
        }

        private static void Postfix()
        {
            if (InCoop)
                SkulHeadToTeleport.instance = NewestOf(LocalPlayer); // the game's own reads mean this player's head
        }
    }

    [HarmonyPatch(typeof(SkulHeadConstraint), nameof(SkulHeadConstraint.Pass))]
    public static class OwnHeadIsOut
    {
        private static bool Prefix(SkulHeadConstraint __instance, ref bool __result)
        {
            if (!InCoop)
                return true;
            var owner = __instance.GetComponentInParent<Character>() ?? LocalPlayer;
            __result = NewestOf(owner) != null;
            return false;
        }
    }

    /// <summary>A head sprite whose action has no cooldown built (a teammate copy's Little Bone): the game's
    /// LateUpdate threw every frame (wwke's log: 22,120 NullReferenceExceptions, COOP_LOG 74 E1). Swallowed here.</summary>
    [HarmonyPatch(typeof(SkulHeadController), "LateUpdate")]
    public static class QuietHeadSprite
    {
        private static Exception Finalizer(Exception __exception) => __exception is NullReferenceException ? null : __exception;
    }
}
