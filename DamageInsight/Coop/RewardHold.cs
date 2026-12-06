using System;
using System.Collections.Generic;
using Characters;
using DamageInsight.Coop.Net;
using DamageInsight.Coop.Rules;
using DamageInsight.Lang;
using HarmonyLib;
using Runnables;
using Runnables.Customs;
using Services;
using Singletons;
using UnityEngine;

namespace DamageInsight.Coop;

/// <summary>
/// A scene that takes everyone on waits for the players still taking the reward lying in the room (COOP_LOG 80 C2,
/// Umut's U9 2026-12-05: "the bone items in the pit can't be picked up when a teammate walks on"; Tythos's T10b:
/// "a teammate entering Alexander's fight early skips the choice").
/// <para>
/// Dark Mirror chapter 6, room 1 (Emperor_Phase1_Cutscene): after the Dark Skul (the hidden boss) the room drops a
/// choice of fragments in the pit (Runnables.Customs.DropFragments: each game drops its own set; looting one hides the
/// others). Walking on, a player sets off King Alexander's entrance, a story scene that SharedScenes starts on every
/// game: whoever was still in the pit was taken into the fight and lost the choice. The room has no doors, so the
/// door vote's reward wait (CoopDoors: "this game's doors opened") never knew about it: in 43 of 45 Dark Skul rooms
/// on the server the wait ran out.
/// </para>
/// <para>
/// Now: every game notes when its fragments drop and when its player loots one ("done": the host marks its own, a
/// client sends the door vote's Ready). While someone has not looted yet, the HOST keeps a shared story scene of that
/// room back (SharedScenes.Starting, setting Coop/SceneWaitsForRewards), at most Coop/RewardWaitSeconds after the
/// drop, and tells everyone who it waits for (door vote message Hold): a notice at the top of every screen. When
/// everyone is done or the time is up, the host starts the scene as before.
/// </para>
/// </summary>
// REVIEW(fable): a new door vote message kind (Hold = 5; older games skip it), the host holding a shared scene back,
// and "looted a fragment" as the done signal (trigger 1, 2, 3, 9); not seen in a game yet (bots don't loot).
internal sealed partial class CoopDoors
{
    private uint _fragmentsRoom;
    private double _fragmentsAt = -1;
    private bool _fragmentsLooted;
    private ACutScene _heldScene;
    private uint _heldRoom;
    private string _heldKey;
    private bool _releasing;
    private double _holdSentAt = -1;

    /// <summary>Every game: this room dropped its fragments choice.</summary>
    private void FragmentsOut(double now)
    {
        uint room = CoopWorld.CurrentRoom();
        if (room == 0)
            return;
        _fragmentsRoom = room;
        _fragmentsAt = now;
        _fragmentsLooted = false;
        CoopTrace.Write("reward-fragments", room, what: "dropped");
    }

    /// <summary>Every game: this game's player took a fragment: done with the room's reward.</summary>
    private void FragmentsLooted(double now)
    {
        uint room = CoopWorld.CurrentRoom();
        if (room == 0 || _fragmentsRoom != room || _fragmentsLooted)
            return;
        _fragmentsLooted = true;
        CoopTrace.Write("reward-done", room, what: "fragment", slot: _session.LocalSlot);
        if (_session.IsHost)
            Ready(_session.LocalSlot, room, now);
        else
        {
            _writer.Reset();
            DoorVoteMessages.Write(_writer, DoorVoteMessage.Done(room));
            _session.Send(0, MessageType.DoorVote, _writer, Delivery.Reliable);
        }
    }

    /// <summary>The host: who still takes the room's fragments (a bit per slot, living and connected players only);
    /// 0 = nobody, no fragments here, or the wait is over.</summary>
    private int HoldBusy(uint room, double now, out double left)
    {
        left = -1;
        if (_fragmentsRoom != room || _fragmentsAt < 0 || room != CoopWorld.CurrentRoom())
            return 0;
        double max = Plugin.CoopRewardWaitSeconds?.Value ?? RewardGateSettings.DefaultMaxWaitSeconds;
        left = max - (now - _fragmentsAt);
        if (left <= 0)
            return 0;
        var party = CoopRevive.Current?.Party;
        if (party == null)
            return 0;
        int busy = 0;
        for (int slot = 0; slot < PartyState.MaxPlayers; slot++)
        {
            if (!party.IsActive(slot))
                continue;
            bool done = slot == _session.LocalSlot
                ? _fragmentsLooted
                : _readyRoom == room && ((_readyMask >> slot) & 1) != 0;
            if (!done)
                busy |= 1 << slot;
        }
        return busy;
    }

    /// <summary>The host, from SharedScenes.Starting: true = keep this shared scene back for now (it starts later).</summary>
    internal bool HoldScene(uint room, string key, ACutScene scene)
    {
        if (!_session.IsHost || _releasing || Plugin.CoopSceneWaitsForRewards?.Value == false)
            return false;
        double now = Time.realtimeSinceStartupAsDouble;
        int busy = HoldBusy(room, now, out double left);
        if (busy == 0)
            return false;
        if (_heldScene != scene)
        {
            _heldScene = scene;
            _heldRoom = room;
            _heldKey = key;
            _holdSentAt = -1;
            CoopTrace.Write("scene-held", room, what: key, amount: left);
        }
        return true;
    }

    private void HoldTick(double now)
    {
        if (!_session.IsHost || _heldKey == null)
            return;
        if (_heldScene == null || _heldRoom != CoopWorld.CurrentRoom())
        {
            CoopTrace.Write("scene-hold-void", _heldRoom, what: _heldKey);
            EndHold();
            return;
        }
        int busy = HoldBusy(_heldRoom, now, out double left);
        if (busy == 0)
        {
            var scene = _heldScene;
            CoopTrace.Write("scene-released", _heldRoom, what: _heldKey + (left <= 0 ? ": time up" : ": everyone took the reward"));
            EndHold();
            _releasing = true;
            try
            {
                scene.Run(); // SharedScenes starts it for everyone now
            }
            finally
            {
                _releasing = false;
            }
            return;
        }
        if (_holdSentAt < 0 || now - _holdSentAt >= 1)
        {
            _holdSentAt = now;
            _writer.Reset();
            DoorVoteMessages.Write(_writer, DoorVoteMessage.Held(_heldRoom, (float)left, busy));
            _session.Broadcast(MessageType.DoorVote, _writer, Delivery.Unreliable);
            ShowHold(_heldRoom, (float)left, busy);
        }
    }

    /// <summary>The host: the hold is over (released or void): every game takes its notice down.</summary>
    private void EndHold()
    {
        uint room = _heldRoom;
        _heldScene = null;
        _heldKey = null;
        _holdSentAt = -1;
        _writer.Reset();
        DoorVoteMessages.Write(_writer, DoorVoteMessage.Held(room, -1f, 0));
        _session.Broadcast(MessageType.DoorVote, _writer, Delivery.Reliable);
        EndHoldNotice();
    }

    /// <summary>Every game: the notice of who the scene waits for (refreshed every second while it waits).</summary>
    private void ShowHold(uint room, float left, int busy)
    {
        if (left < 0 || busy == 0 || room != CoopWorld.CurrentRoom())
        {
            EndHoldNotice();
            return;
        }
        int seconds = (int)Math.Ceiling(left);
        string text;
        if (((busy >> _session.LocalSlot) & 1) != 0)
            text = Loc.F("Take your reward: the others wait ({0} s)", seconds);
        else
        {
            var names = new List<string>();
            for (int slot = 0; slot < PartyState.MaxPlayers; slot++)
                if (((busy >> slot) & 1) != 0)
                    names.Add(_session.PlayerAt(slot)?.Name ?? "P" + (slot + 1));
            text = Loc.F("Waiting for {0} to take the reward ({1} s)", string.Join(", ", names), seconds);
        }
        UI.Notice.Show("reward-hold", text, 2.5f);
    }

    private static void EndHoldNotice() => UI.Notice.Hide("reward-hold");

    /// <summary>The fragments choice: dropped, and looted by this game's player.</summary>
    [HarmonyPatch]
    public static class FragmentPatches
    {
        [HarmonyPatch(typeof(DropFragments), nameof(DropFragments.Run))]
        [HarmonyPostfix]
        private static void AfterRun()
        {
            try
            {
                Current?.FragmentsOut(Time.realtimeSinceStartupAsDouble);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[Coop] fragments dropped: " + e.Message);
            }
        }

        [HarmonyPatch(typeof(DropFragments), "OnLoot")]
        [HarmonyPostfix]
        private static void AfterLoot(Character character)
        {
            try
            {
                var player = Singleton<Service>.Instance?.levelManager?.player;
                if (player != null && character == player)
                    Current?.FragmentsLooted(Time.realtimeSinceStartupAsDouble);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[Coop] fragment looted: " + e.Message);
            }
        }
    }
}
