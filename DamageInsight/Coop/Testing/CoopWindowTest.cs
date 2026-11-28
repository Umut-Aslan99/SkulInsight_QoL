using System.Linq;
using DamageInsight.Coop.Net;
using DamageInsight.UI;
using UnityEngine;

namespace DamageInsight.Coop.Testing;

/// <summary>
/// `--skulinsight-window-test` (launcher copies only, COOP_LOG 66): the Co-op window opens once the session has two
/// players in a loaded room; the client asks for more enemy health, says OK, the host raises it, the client asks for
/// less. Every game takes a picture after each step (CoopShots.Extra, so `--skulinsight-shots` must be on) and logs
/// what its notes say about everyone, so the pictures and the logs of the copies prove the new PlayerNote message and
/// the window together without a Steam lobby.
/// </summary>
internal sealed class CoopWindowTest : MonoBehaviour
{
    private float _start = -1f;
    private int _step;

    /// <summary>(seconds after the start, host or client or both, what to do). Press: 1 = up, -1 = down, 0 = OK.</summary>
    private static readonly (float At, string Who, string What)[] Steps =
    {
        (3f, "client", "up"),
        (6f, "both", "shot 1-request"),
        (8f, "client", "ok"),
        (11f, "both", "shot 2-ok"),
        (13f, "host", "up"),
        (17f, "both", "shot 3-raised"),
        (18f, "client", "down"),
        (21f, "both", "shot 4-less"),
        (22f, "both", "notice"),
        (24f, "both", "shot 5-notice"),
        (25f, "client", "update"),
        (27f, "client", "shot 6-update"),
        (29f, "host", "report"),
        (29f, "client", "runlogs"),
        (32f, "both", "shot 7-forms"),
        (33f, "host", "balance"),
        (36f, "both", "shot 8-balance"),
        (37f, "both", "survey"),
        (40f, "both", "shot 9-survey"),
        // 0.18.0 social co-op: the rows' buttons, a real chat line each way (message 56), the feed in every script
        (41f, "both", "close"),
        (41.5f, "both", "open"),
        (43f, "both", "shot 10-rows"),
        (44f, "both", "close"),
        (44.5f, "host", "chat-send"),
        (45.5f, "client", "chat-send"),
        (47f, "both", "shot 11-chat-real"),
        (48f, "both", "chat-lines"),
        (50f, "both", "shot 12-chat-scripts"),
        (51f, "both", "chat-close"),
        // S3: the wheel with a sticker picked, then a real sticker each way (message 54) above the heads
        (52f, "both", "wheel"),
        (54f, "both", "shot 13-wheel"),
        (55f, "host", "sticker"),
        (55.5f, "client", "sticker"),
        (56.3f, "both", "shot 14-stickers"),
        // S5: the search strip (as if searching; the window is closed)
        (58f, "host", "strip"),
        (59f, "host", "shot 15-strip"),
        (60f, "host", "strip-off"),
        // S5: the block list (a temporary file: the copy's own list stays empty)
        (61f, "client", "blocklist"),
        (63f, "client", "shot 16-blocklist"),
        (64f, "client", "blocklist-off"),
    };

    private void Awake() => CoopWindow.LauncherTest = true;

    private void Update()
    {
        Patches.Guard.Run("Co-op window test", () =>
        {
            var session = CoopRuntime.Instance?.Session;
            if (session == null || session.State != SessionState.Active || _step >= Steps.Length)
                return;
            if (_start < 0f)
            {
                // 3-4 copies: everyone in (start-instances passes --skulinsight-autorun-players, COOP_LOG 70)
                if (session.Roster.Count < CoopLaunch.Current.AutoRunPlayers || CoopWorld.Current?.RoomLoaded != true)
                    return;
                _start = Time.unscaledTime;
                CoopWindow.Open();
                Plugin.Log.LogInfo("[CoopTest] window test: the Co-op window is open");
                return;
            }
            var (at, who, what) = Steps[_step];
            if (Time.unscaledTime - _start < at)
                return;
            _step++;
            string side = session.IsHost ? "host" : "client";
            if (who != "both" && who != side)
                return;
            if (what.StartsWith("shot "))
                CoopShots.Extra("window-" + what.Substring(5));
            else if (what == "runlogs")
                Crash.RunLogs.TestAsk();
            else if (what == "balance")
                Plugin.CoopBalanceMode.Value = Rules.BalanceModes.Step(Plugin.CoopBalanceMode.Value, 1);
            else if (what == "survey")
                Crash.BalanceSurvey.TestShow();
            else if (what == "close")
            {
                Crash.BalanceSurvey.TestClose();
                Crash.RunLogs.TestCloseAsk();
                ReportWindow.TestClose();
                UpdateNotice.TestClose();
                CoopWindow.HandleBack();
            }
            else if (what == "open")
                CoopWindow.Open();
            else if (what == "chat-send")
            {
                var social = CoopSocial.Current;
                string why = social == null ? "no social" : social.SendChat(session.IsHost ? "hello from the host!" : "안녕! 你好 from the client");
                Plugin.Log.LogInfo("[CoopTest] window test: chat line " + (why == null ? "sent" : "not sent: " + why));
            }
            else if (what == "chat-lines")
                CoopChat.TestLines();
            else if (what == "chat-close")
                CoopChat.TestClose();
            else if (what == "wheel")
                StickerWheel.TestOpen(session.IsHost ? 2 : 6);
            else if (what == "strip" || what == "strip-off")
                QueueStrip.TestShown = what == "strip";
            else if (what == "blocklist")
            {
                BlockList.PathOverride = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "skulinsight_test_blocked.txt");
                System.IO.File.Delete(BlockList.PathOverride);
                BlockList.Reload();
                BlockList.Add(Social.SocialRules.PlayerKey(76561198000000101UL), "Rude Player");
                BlockList.Add(Social.SocialRules.PlayerKey(76561198000000102UL), "名字很长的玩家");
                CoopWindow.Open();
                CoopWindow.TestShowBlocked(true);
            }
            else if (what == "blocklist-off")
            {
                CoopWindow.TestShowBlocked(false);
                System.IO.File.Delete(BlockList.PathOverride);
                BlockList.PathOverride = null;
                BlockList.Reload();
            }
            else if (what == "sticker")
                StickerWheel.TestSend(session.IsHost ? 0 : 7);
            else if (what == "report")
                ReportWindow.TestShow();
            else if (what == "update")
                UpdateNotice.TestShow("0.17.9");
            else if (what == "notice")
                CoopWindow.TestMatchInfo = Lang.Loc.T("Couldn't match with the players searching now: your mod lists differ. Consider running only BepInEx and SkulInsight QoL.");
            else
                CoopWindow.TestPress(what == "up" ? 1 : what == "down" ? -1 : 0);
            Report(session, what);
        });
    }

    private static void Report(CoopSession session, string what)
    {
        var notes = CoopPlayerNotes.Current;
        if (notes == null)
        {
            Plugin.Log.LogWarning("[CoopTest] window test: " + what + ": no notes");
            return;
        }
        var slots = session.Roster.Select(p => p.Slot).ToList();
        var least = notes.Notes.LeastProgress(slots, session.LocalSlot);
        string players = string.Join("; ", session.Roster.Select(p =>
        {
            var note = notes.Notes.NoteOf(p.Slot, session.LocalSlot);
            return $"slot {p.Slot} {(p.IsHost ? "host" : "client")}: " + (note is { } n
                ? $"cleared {n.ClearedLevel}, request {notes.Notes.RequestOf(p.Slot, session.LocalSlot)}, ok {notes.Notes.IsOk(p.Slot, session.LocalSlot)}, voted on {n.VotedOn}"
                : "no note") + (least.Contains(p.Slot) ? ", least progress" : "");
        }));
        Plugin.Log.LogInfo($"[CoopTest] window test: {what}: host value {notes.Notes.HostValue}; chat lines {CoopChat.LineCount}; {players}");
    }
}
