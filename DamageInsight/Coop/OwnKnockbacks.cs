using System;
using System.Collections.Generic;
using Characters;
using HarmonyLib;
using UnityEngine;

namespace DamageInsight.Coop;

/// <summary>
/// A normal enemy's cut-scene knockback on "the player" moves this game's player only when that player is on or right
/// next to the enemy. The Giant Mushroom Ent (Dark Mirror chapter 1) bounces whoever stomped its head: its GroggyAction
/// runs the cut scene JumpToPlayer, a Knockback event whose taker is the game's player. A client replays the host's
/// groggy move on its puppet, so the host's stomp bounced the client's player wherever it stood (Umut 2026-12-05,
/// COOP_LOG 79 U8), and a client's stomp bounced the host. Bosses keep theirs (their scenes are meant for everyone).
/// </summary>
// REVIEW(fable): a patch on a cut scene event (trigger 3); built from the prefab (tools/unity/follow_refs.py a92da9399a
// ChainAction GroggyAction), not yet seen in a game.
[HarmonyPatch(typeof(CutScenes.Shots.Events.Knockback), nameof(CutScenes.Shots.Events.Knockback.Run))]
internal static class OwnKnockbacks
{
    /// <summary>How far (world units) beyond the enemy's box this game's player may stand and still be bounced.</summary>
    private const float Reach = 1.5f;

    private static readonly HashSet<string> Traced = new(StringComparer.Ordinal);

    private static bool Prefix(CutScenes.Shots.Events.Knockback __instance)
    {
        try
        {
            if (CoopCopies.Count == 0 || CoopWorld.Current?.Active != true)
                return true;
            var taker = __instance._taker?.character;
            var giver = __instance._giver?.character;
            var player = Singletons.Singleton<Services.Service>.Instance?.levelManager?.player;
            if (taker == null || giver == null || taker != player || CoopCopies.IsPlayerSide(giver)
                || giver.type is Character.Type.Player or Character.Type.PlayerMinion or Character.Type.Boss
                    or Character.Type.Adventurer)
                return true;
            var box = giver.collider != null ? giver.collider.bounds : new Bounds(giver.transform.position, Vector3.one * 2f);
            box.Expand(new Vector3(Reach * 2f, Reach * 2f, 0f));
            if (box.Contains(new Vector3(player.transform.position.x, player.transform.position.y, box.center.z)))
                return true;
            string name = CoopTrace.NameOf(giver);
            if (Traced.Count < 100 && Traced.Add(name))
                CoopTrace.Write("knockback-skipped", CoopWorld.CurrentRoom(), name: name, what: "this game's player is not at it");
            return false;
        }
        catch (Exception e)
        {
            Patches.Guard.Report("Co-op cut scene knockback", e);
            return true;
        }
    }
}
