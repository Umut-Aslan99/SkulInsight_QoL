using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Characters;
using HarmonyLib;

namespace DamageInsight.Coop;

/// <summary>
/// Client: enemies this game makes by itself although the host shares the same ones as summons (COOP_LOG 74 T3/T5).
/// The 82 run logs of 0.17.2/0.17.3 showed them on clients only, never on hosts (trace census "unbound", hit-unbound):
/// Cannoneer and Recharge (a dark elite's abilities), LooseSubject (the Chimera lab's tubes: Level.Traps.MonsterSpawner),
/// Servants (Level.Traps.ServantPrison), the sticky subjects' splits. Each came beside the host's own (bound) one, so a
/// client saw one enemy too many that its hits never hurt (Tythos: "enemy summoned units can only take damage from
/// the host", "non-host players see an incorrect number of enemies, the slimes in stage 3").
/// Every one of those paths ends in the wave container's Attach, so a client removes a character attached there that
/// the host did not send, when its name is one the host shares as a summon. [DECISION] Only those names: other
/// client-made things (the First Hero's dark orbs, Leiana's walls, fire zones) are attacks the host does not share;
/// removing them would hide attacks from the client. They are traced once per name (client-attach) instead.
/// </summary>
// REVIEW(fable): client-side removal of client-made copies of host summons (trigger: big Harmony patch, no game run yet).
internal sealed partial class EnemySync
{
    /// <summary>Names the host shares as summons: the ones the run logs showed as client-made strays, plus every name
    /// a host summon brought in this game session.</summary>
    private static readonly HashSet<string> SharedSummonNames = new(StringComparer.Ordinal)
    {
        "Cannoneer", "Recharge", "LooseSubject", "StrangeSubject", "Servant",
        "StickySubject_S_0", "StickySubject_S_1", "StickySubject_M_0", "StickySubject_M_1",
    };

    private static readonly HashSet<string> ClientAttachTraced = new(StringComparer.Ordinal);

    /// <summary>PlaySummon is putting the host's summon into the wave (it passes the net).</summary>
    [ThreadStatic] private static bool s_applyingHostSummon;

    private static readonly Regex CopySuffix = new(@"(\(Clone\)|\s*\(\d+\))+$", RegexOptions.Compiled);

    internal static string PrefabName(Character character) =>
        character == null ? "" : CopySuffix.Replace(character.name ?? "", "").Trim();

    /// <summary>A host summon arrived: its name is a shared one from now on.</summary>
    private static void NoteSharedSummon(Character summoned)
    {
        string name = PrefabName(summoned);
        if (name.Length > 0 && SharedSummonNames.Count < 400)
            SharedSummonNames.Add(name);
    }

    /// <summary>True: the client keeps this attach; false: it was a client-made copy of a host summon (removed).</summary>
    private static bool ClientAttach(Character character, string where)
    {
        var sync = Current;
        if (sync == null || !sync.IsClient || !sync.Bound || s_applyingHostSummon || character == null)
            return true;
        if (character.type is Character.Type.Player or Character.Type.PlayerMinion || CoopCopies.IsPlayerSide(character)
            || sync._ids.ContainsKey(character))
            return true;
        string name = PrefabName(character);
        if (!SharedSummonNames.Contains(name))
        {
            if (ClientAttachTraced.Count < 300 && ClientAttachTraced.Add(name))
                CoopTrace.Write("client-attach", sync._room, name: CoopTrace.NameOf(character), what: where);
            return true;
        }
        CoopTrace.Write("stray-removed", sync._room, name: CoopTrace.NameOf(character), what: where);
        try
        {
            var pooled = character.GetComponent<PoolObject>();
            if (pooled != null)
                pooled.Despawn();
            else
                sync._straysToHide.Add(character); // switched off at the next tick: the caller's next lines still run
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning("[Coop] a client-made " + name + " stays: " + e.Message);
        }
        return false;
    }

    /// <summary>Client-made strays that are not pooled, switched off at the next tick (never destroyed).
    /// 0.18.0 destroyed them, which broke two things (COOP_LOG 79 F1, 385,484 errors on 34 clients): the sticky
    /// subjects split by switching on their OWN children (StickySubject_M holds S_0 / S_1 off under "Children", the
    /// lab tubes and servant prisons likewise), so (1) the parent's CharacterAnimationController, which lists its
    /// children's animations at Initialize (inactive ones too), set the speed of a destroyed Animator every frame, and
    /// (2) the host's split, which a client makes from that same child (PrefabNamed finds it through the split
    /// operation's field), found nothing: summon-not-found 0 on 0.17.3, 444 on 0.18.0, the halves invisible on the
    /// client. Switched off, the child is again what it was before the split: a template, no animation errors.</summary>
    private readonly List<Character> _straysToHide = new();

    private void HideStrays()
    {
        if (_straysToHide.Count == 0)
            return;
        foreach (var stray in _straysToHide)
            try
            {
                if (stray != null && stray.gameObject.activeSelf && !_ids.ContainsKey(stray))
                    stray.gameObject.SetActive(false);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[Coop] a client-made stray stays on: " + e.Message);
            }
        _straysToHide.Clear();
    }

    private static bool SafeAttach(Character character, string where)
    {
        try
        {
            return ClientAttach(character, where);
        }
        catch (Exception e)
        {
            Patches.Guard.Report("Co-op client strays", e);
            return true;
        }
    }

    [HarmonyPatch(typeof(Level.EnemyWaveContainer), nameof(Level.EnemyWaveContainer.Attach))]
    public static class ClientStrayAttach
    {
        private static bool Prefix(Character character) => SafeAttach(character, "wave");
    }

    [HarmonyPatch(typeof(global::SummonWave), nameof(global::SummonWave.Attach))]
    public static class ClientStraySummonWave
    {
        private static bool Prefix(Character character) => SafeAttach(character, "summon wave");
    }
}
