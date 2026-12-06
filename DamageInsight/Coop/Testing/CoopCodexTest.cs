using DamageInsight.History;
using UnityEngine;

namespace DamageInsight.Coop.Testing;

/// <summary>
/// `--skulinsight-codex-test` (launcher copies only, COOP_LOG 77): after the autorun's route is done, the copy opens
/// its Codex on the co-op run being recorded and takes pictures (CoopShots.Extra, so `--skulinsight-shots` must be on):
/// the Party tab, then the teammate's own part in the Overview tab, then the teammate's build on the You page and its
/// stats beside this player's (COOP_LOG 80 o). Trace `codex-test-done` at the end (coop-test.py
/// --codex waits for it). In practice the host only: the route ends there (CoopAutoRun.Done), a client just follows,
/// and the host's pictures show the teammate's merged part anyway. The wait first: the last room's parts go out up to
/// <see cref="CoopRunJournal.SendSeconds"/> after the room change.
/// </summary>
internal sealed class CoopCodexTest : MonoBehaviour
{
    private const float WaitAfterRoute = 36f;
    private float _start = -1f;
    private int _step;

    /// <summary>(seconds after the start, what to do).</summary>
    private static readonly (float At, string What)[] Steps =
    {
        (0f, "party"),
        (3f, "shot 1-party"),
        (4f, "teammate"),
        (7f, "shot 2-teammate"),
        (8f, "build"),
        (11f, "shot 3-build"),
        (12f, "build-stats"),
        (15f, "shot 4-build-stats"),
        (16f, "close"),
    };

    private void Update()
    {
        Patches.Guard.Run("Co-op Codex test", () =>
        {
            if (_step >= Steps.Length || !CoopAutoRun.Finished)
                return;
            if (_start < 0f)
            {
                _start = Time.unscaledTime + WaitAfterRoute;
                Plugin.Log.LogInfo($"[CoopTest] codex test: the route is done, pictures in {WaitAfterRoute:0} s");
                return;
            }
            var (at, what) = Steps[_step];
            if (Time.unscaledTime - _start < at)
                return;
            _step++;
            var session = CoopRuntime.Instance?.Session;
            int other = session == null ? 1 : session.LocalSlot == 0 ? 1 : 0;
            bool ok = true;
            if (what.StartsWith("shot "))
                CoopShots.Extra("codex-" + what.Substring(5));
            else if (what == "party")
                ok = Codex.CodexWindow.TestShowCoopRun(RunPages.Tab.Party);
            else if (what == "teammate")
                ok = Codex.CodexWindow.TestShowCoopRun(RunPages.Tab.Overview, other);
            else if (what == "build")
                ok = Codex.CodexWindow.TestShowBuild(other, "you:skull0"); // the teammate's build (COOP_LOG 80 o)
            else if (what == "build-stats")
                ok = Codex.CodexWindow.TestShowBuild(other, "you:stats");
            else if (what == "close")
            {
                Codex.CodexWindow.TestClose();
                CoopTrace.Write("codex-test-done", CoopWorld.CurrentRoom());
            }
            Plugin.Log.LogInfo($"[CoopTest] codex test: {what}{(ok ? "" : " (no co-op run in the run history)")}");
        });
    }
}
