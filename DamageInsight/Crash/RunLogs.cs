using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using DamageInsight.Coop;
using DamageInsight.Lang;
using DamageInsight.UI;
using Services;
using Singletons;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;

namespace DamageInsight.Crash;

/// <summary>The setting Coop/SendRunLogs: ask after the first co-op run, or the answer given.</summary>
public enum RunLogsChoice
{
    Ask,
    Yes,
    No,
}

/// <summary>
/// Automatic co-op run logs (Umut 2026-11-24, docs/coop/REPORTS.md part B: "automatically send the logs to the server
/// after a coop run ... we could get the two pairs of coop players at all times ... also through steam sessions").
/// Watches every co-op run (matchmaking and Steam lobbies alike): from leaving the castle to being back in it, or the
/// session ending. With Coop/SendRunLogs = Yes it sends THIS run's logs (its part of the co-op trace, the end of
/// LogOutput.log, the newest session report, report.txt) to /api/coop/runlogs with a key both games compute alike
/// (ReportPayload.RunKey), so the server pairs host and client. Ask (the default): after the run, back in the castle, a
/// small window asks once (Yes / No / Not now); nothing is sent before the answer. Test copies only log the runs.
/// </summary>
public sealed class RunLogs : MonoBehaviour
{
    // The enum's values as the settings page shows them (Loc.Name of the value's name).
    internal static readonly string[] ChoiceLabels = { Loc.N("Ask"), Loc.N("Yes"), Loc.N("No") };

    private sealed class Run
    {
        public int Seed, Level, Rooms, Players, Slot, Rejoins;
        public ulong RunId; // the party's shared run id (CoopWorld.RunId) once known: the key both sides send
        public string Balance = ""; // the run's balance mode (docs/coop/BALANCE_VOTE.md)
        public bool Blind;
        public int MaxChapter; // the highest run chapter reached (1-6): the survey asks about these
        public float Multiplier;
        public bool Host, DarkMirror, Paused;
        public uint FirstRoom, LastRoom;
        public string HostName = "", Trace;
        public long TraceFrom;
        public float Started;
        // a run the previous game never finished (froze, crashed, killed): its Unity log and session report, its length
        public string LogPath, ReportPath;
        public int Seconds = -1;
    }

    /// <summary>
    /// The run in progress, on disk while it lasts (updated when its rooms or its id change, deleted at its end). Still
    /// there at the next start: the game ended inside the run, and that run goes out with end "crash", the previous
    /// session report (its freeze / crash verdict) and Unity's Player-prev.log (LogOutput.log is new by then). Umut's
    /// game froze 2 s after a down on 2026-12-05 and his half of the run never reached the server (COOP_LOG 79 A2).
    /// </summary>
    [Serializable]
    private sealed class Unfinished
    {
        public int Seed, Level, Rooms, Players, Slot, Rejoins, MaxChapter, Seconds;
        public string RunId = "", Balance = "", HostName = "", Trace = "", Report = "";
        public bool Host, DarkMirror, Blind;
        public long TraceFrom, FirstRoom, LastRoom;
        public float Multiplier;
    }

    private static string UnfinishedPath => Path.Combine(ModData.Folder("CoopTrace"), "unfinished-run.json");
    private int _savedRooms = -1;
    private ulong _savedId;
    private bool _checkedUnfinished;

    private void SaveUnfinished()
    {
        if (_run == null || (_savedRooms == _run.Rooms && _savedId == _run.RunId))
            return;
        _savedRooms = _run.Rooms;
        _savedId = _run.RunId;
        var u = new Unfinished
        {
            Seed = _run.Seed, Level = _run.Level, Rooms = _run.Rooms, Players = _run.Players, Slot = _run.Slot,
            Rejoins = _run.Rejoins, MaxChapter = _run.MaxChapter, Seconds = (int)(Time.realtimeSinceStartup - _run.Started),
            RunId = _run.RunId.ToString("x16"), Balance = _run.Balance, HostName = _run.HostName, Trace = _run.Trace ?? "",
            Report = CrashReporter.CurrentReportPath ?? "", Host = _run.Host, DarkMirror = _run.DarkMirror, Blind = _run.Blind,
            TraceFrom = _run.TraceFrom, FirstRoom = _run.FirstRoom, LastRoom = _run.LastRoom, Multiplier = _run.Multiplier,
        };
        File.WriteAllText(UnfinishedPath, JsonUtility.ToJson(u));
    }

    private static void ForgetUnfinished()
    {
        if (File.Exists(UnfinishedPath))
            File.Delete(UnfinishedPath);
    }

    /// <summary>Once at the start: a run the previous game never finished goes out (or waits for the answer).</summary>
    private void CheckUnfinished()
    {
        _checkedUnfinished = true;
        if (!File.Exists(UnfinishedPath))
            return;
        Unfinished u;
        try
        {
            u = JsonUtility.FromJson<Unfinished>(File.ReadAllText(UnfinishedPath));
        }
        finally
        {
            ForgetUnfinished(); // read once: a broken file never blocks the next start
        }
        if (u == null || u.FirstRoom == 0)
            return;
        string unityLog = Application.consoleLogPath;
        var run = new Run
        {
            Seed = u.Seed, Level = u.Level, Rooms = u.Rooms, Players = u.Players, Slot = u.Slot, Rejoins = u.Rejoins,
            MaxChapter = u.MaxChapter, Seconds = u.Seconds, Balance = u.Balance ?? "", HostName = u.HostName ?? "",
            Trace = string.IsNullOrEmpty(u.Trace) || !File.Exists(u.Trace) ? null : u.Trace, Host = u.Host,
            DarkMirror = u.DarkMirror, Blind = u.Blind, TraceFrom = u.TraceFrom, FirstRoom = (uint)u.FirstRoom,
            LastRoom = (uint)u.LastRoom, Multiplier = u.Multiplier,
            RunId = ulong.TryParse(u.RunId, System.Globalization.NumberStyles.HexNumber, null, out ulong id) ? id : 0,
            LogPath = string.IsNullOrEmpty(unityLog) ? null : Path.Combine(Path.GetDirectoryName(unityLog) ?? "", "Player-prev.log"),
            ReportPath = string.IsNullOrEmpty(u.Report) ? null : u.Report,
        };
        Plugin.Log.LogInfo($"[Coop] run logs: the last game ended inside a run ({run.Rooms} rooms, key {KeyOf(run)}): sent as \"crash\"");
        End(run, "crash");
    }

    /// <summary>The question is open (the cursor stays visible: CursorPatch).</summary>
    public static bool AskOpen { get; private set; }

    private Run _run;
    // runs that ended while the answer is "Ask": all sent once the player says Yes. Before, only the newest waited:
    // a 105-room run was replaced by the next 1-room run before the answer (COOP_LOG 74, 李逍遥CHEN 11-24)
    private readonly List<(Run Run, string End)> _pending = new();
    private const int MaxPending = 4;
    private float _nextCheck, _castleSince = -1f;
    private Canvas _ask;

    private static RunLogs _instance;

    private void Awake() => _instance = this;

    /// <summary>The launcher's window test: the question as after a first co-op run (nothing is pending: no upload).</summary>
    internal static void TestAsk()
    {
        if (_instance != null && _instance._ask == null)
            Patches.Guard.Run("Co-op run logs (test)", _instance.ShowAsk);
    }

    /// <summary>The window test closes the question again ("not now": nothing changes).</summary>
    internal static void TestCloseAsk()
    {
        if (_instance != null && _instance._ask != null)
        {
            Destroy(_instance._ask.gameObject);
            _instance._ask = null;
            AskOpen = false;
        }
    }

    private void Update()
    {
        if (Time.unscaledTime < _nextCheck)
            return;
        _nextCheck = Time.unscaledTime + 1f;
        Patches.Guard.Run("Co-op run logs", Tick);
    }

    private void Tick()
    {
        var world = CoopWorld.Current;
        bool active = world?.Active == true;
        var levels = Singleton<Service>.Instance?.levelManager;
        var chapter = levels?.currentChapter;
        bool castle = chapter == null || chapter.type is Level.Chapter.Type.Castle or Level.Chapter.Type.HardmodeCastle
            or Level.Chapter.Type.Tutorial or Level.Chapter.Type.Test;
        if (!_checkedUnfinished)
            CheckUnfinished();
        if (_run == null)
        {
            if (active && !castle && levels.player != null && !world.Busy)
            {
                Begin(world, chapter);
                SaveUnfinished();
            }
        }
        else if (!active && !castle && (CoopRuntime.Instance?.Reconnecting == true || CoopRuntime.Instance?.WaitingForRejoin == true))
        {
            // a broken line, a rejoin is tried: the same run goes on after it (before: every rejoin ended the run
            // log and began one with a new key, and "Ask" kept only the newest piece: UBDuck's 6 drops left one
            // room of a 112-room run on the server, COOP_LOG 74 A2)
            if (!_run.Paused)
            {
                _run.Paused = true;
                Plugin.Log.LogInfo("[Coop] run logs: run paused (a rejoin is tried)");
            }
        }
        else if (!active || castle)
        {
            var run = _run;
            _run = null;
            ForgetUnfinished();
            _savedRooms = -1;
            End(run, !active ? "left" : "castle");
        }
        else
        {
            if (_run.Paused)
            {
                _run.Paused = false;
                _run.Rejoins++;
                Plugin.Log.LogInfo($"[Coop] run logs: run goes on after rejoin {_run.Rejoins}");
            }
            // the shared id of the run this game plays NOW (its seed, not the one the log began with: a client that
            // began a run with its own seed and was moved to the host's, "out of step", kept its own key for the whole
            // run before, 10 of 0.18.0's runs on the server in two halves, COOP_LOG 79 F3)
            if (CoopWorld.RunId != 0 && CoopWorld.RunIdSeed == Data.GameData.Save.instance.randomSeed)
                _run.RunId = CoopWorld.RunId;
            var rules = CoopHostRules.Current;
            if (rules != null && Level.Chapter.Type.Castle != Singleton<Service>.Instance?.levelManager?.currentChapter?.type)
            {
                _run.Balance = rules.Balance.Mode;
                _run.Blind = rules.Balance.Blind;
                _run.Multiplier = rules.Balance.Get(2, Coop.Rules.EnemyCategory.Normal);
                var type = Singleton<Service>.Instance?.levelManager?.currentChapter?.type;
                if (type != null)
                    _run.MaxChapter = Math.Max(_run.MaxChapter, Coop.Rules.BalanceModes.ChapterOf((int)type.Value));
            }
            if (_run.DarkMirror && Data.GameData.HardmodeProgress.hardmodeLevel > 0)
                _run.Level = Data.GameData.HardmodeProgress.hardmodeLevel; // the borrowed host's level once it came
            uint room = CoopWorld.CurrentRoom();
            if (room != 0 && room != _run.LastRoom)
            {
                _run.FirstRoom = _run.FirstRoom != 0 ? _run.FirstRoom : room;
                _run.LastRoom = room;
                _run.Rooms++;
            }
            SaveUnfinished();
        }
        if (_pending.Count > 0 && _ask == null && Plugin.CoopSendRunLogs?.Value == RunLogsChoice.Ask)
            MaybeAsk(castle && levels?.player != null);
    }

    private void Begin(CoopWorld world, Level.Chapter chapter)
    {
        var session = CoopRuntime.Instance?.Session;
        if (session == null)
            return;
        CoopTrace.Flush();
        string trace = CoopTrace.BasePath != null ? CoopTrace.BasePath + ".jsonl" : null;
        _run = new Run
        {
            Seed = Data.GameData.Save.instance.randomSeed,
            Host = world.IsHost,
            Slot = Math.Max(0, session.LocalSlot),
            HostName = session.PlayerAt(0)?.Name ?? "",
            Players = session.Roster.Count,
            DarkMirror = chapter.type >= Level.Chapter.Type.HardmodeChapter1,
            Level = Data.GameData.HardmodeProgress.hardmodeLevel,
            Trace = trace,
            TraceFrom = trace != null && File.Exists(trace) ? new FileInfo(trace).Length : 0,
            Started = Time.realtimeSinceStartup,
        };
        uint room = CoopWorld.CurrentRoom();
        if (room != 0)
        {
            _run.FirstRoom = _run.LastRoom = room;
            _run.Rooms = 1;
        }
        Plugin.Log.LogInfo($"[Coop] run logs: run started ({(_run.Host ? "host" : "client")}, {chapter.type})");
    }

    /// <summary>The party's shared run id when the host sent one (every side the same key, also after a late join or a
    /// rejoin); before it came (an older host), seed + first room + host name as in 0.17.1-0.17.3.</summary>
    private static string KeyOf(Run run) =>
        run.RunId != 0 ? ReportPayload.RunKeyOf(run.RunId) : ReportPayload.RunKey(run.Seed, run.FirstRoom, run.HostName);

    private void End(Run run, string end)
    {
        if (run.Balance.Length > 0)
            BalanceSurvey.Offer(new BalanceSurvey.RunFacts
            {
                Key = KeyOf(run), Mode = run.Balance, Blind = run.Blind, DarkMirror = run.DarkMirror, MaxChapter = run.MaxChapter,
                Players = run.Players, Level = run.DarkMirror ? run.Level : 0, Rooms = run.Rooms, Multiplier = run.Multiplier,
            });
        Plugin.Log.LogInfo($"[Coop] run logs: run ended ({end}, {run.Rooms} rooms, key {KeyOf(run)})");
        if (run.FirstRoom == 0 || Coop.Testing.CoopLaunch.Current.FromLauncher)
            return; // never got into a room; test copies track and log, never send or ask
        switch (Plugin.CoopSendRunLogs?.Value ?? RunLogsChoice.Ask)
        {
            case RunLogsChoice.Yes:
                Send(run, end);
                break;
            case RunLogsChoice.Ask:
                _pending.Add((run, end)); // every run waits for the answer (the newest few)
                if (_pending.Count > MaxPending)
                    _pending.RemoveAt(0);
                break;
        }
    }

    // ---------------------------------------------------------------- sending

    private void Send(Run run, string end)
    {
        CoopTrace.Flush();
        string key = KeyOf(run);
        string json = ReportPayload.RunJson(key, run.Host, run.Slot, MyPluginInfo.PLUGIN_VERSION, Application.version,
            run.DarkMirror ? "darkmirror" : "normal", run.DarkMirror ? run.Level : 0, run.Rooms,
            run.Seconds >= 0 ? run.Seconds : (int)(Time.realtimeSinceStartup - run.Started), run.Players, end, run.Balance, run.Blind);
        var parts = new List<ZipPart> { new() { Name = "run.json", Data = Encoding.UTF8.GetBytes(json) } };
        if (run.Trace != null)
            parts.Add(new ZipPart { Name = "CoopTrace/" + Path.GetFileName(run.Trace), Path = run.Trace, From = run.TraceFrom, Cuttable = true });
        // a run the last game never finished: its Unity log (Player-prev.log holds the mod's lines too) and its own
        // session report; LogOutput.log and the newest report belong to this game already
        string log = run.LogPath ?? Path.Combine(BepInEx.Paths.BepInExRootPath, "LogOutput.log");
        long logFrom = File.Exists(log) ? Math.Max(0, new FileInfo(log).Length - 6L * 1024 * 1024) : 0;
        parts.Add(new ZipPart { Name = run.LogPath != null ? "Unity/Player-prev.log" : "BepInEx/LogOutput.log", Path = log, From = logFrom, Cuttable = true });
        var reports = run.ReportPath != null && File.Exists(run.ReportPath)
            ? new List<string> { run.ReportPath } : ReportZip.Newest(CrashReporter.Folder, "*.txt", 1);
        foreach (string file in reports)
            parts.Add(new ZipPart { Name = "SessionReports/" + Path.GetFileName(file), Path = file, Cuttable = true });
        var report = new StringBuilder();
        report.AppendLine("SkulInsight co-op run logs, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
        report.Append(CrashReporter.Header());
        report.AppendLine($"Run: key {key}, {(run.Host ? "host" : "client " + run.Slot)}, {run.Rooms} rooms, end {end}, rejoins {run.Rejoins}, balance {(run.Balance.Length > 0 ? run.Balance : "?")}{(run.Blind ? " (blind)" : "")}, trace from byte {run.TraceFrom}");
        report.AppendLine("Mods: " + string.Join(", ", System.Linq.Enumerable.Select(BepInEx.Bootstrap.Chainloader.PluginInfos.Values,
            p => p.Metadata.Name + " " + p.Metadata.Version)));
        report.AppendLine("Co-op setup: " + Coop.CoopConflicts.Summary);
        parts.Add(new ZipPart { Name = "report.txt", Data = Encoding.UTF8.GetBytes(report.ToString()) });
        string user = Environment.UserName;
        var now = DateTime.Now;
        var pack = BackgroundWork.Track(Task.Run(() => ReportZip.Build(parts, ReportPayload.ZipMax, user, now)));
        StartCoroutine(CSend(pack, key));
    }

    private static IEnumerator CSend(Task<byte[]> pack, string key)
    {
        while (!pack.IsCompleted)
            yield return null;
        if (pack.Status != TaskStatus.RanToCompletion || pack.Result == null)
        {
            Plugin.Log.LogWarning("[Coop] run logs: not packed: " + pack.Exception?.InnerException?.Message);
            yield break;
        }
        string server = (Plugin.DailyServer?.Value ?? "").TrimEnd('/');
        // a broken upload tries again (wwke's "Failed to receive data" lost a run, COOP_LOG 74); a refusal of the
        // server (4xx but "too many") does not
        for (int attempt = 1; attempt <= UploadTries; attempt++)
        {
            using var request = new UnityWebRequest(server + ReportPayload.RunLogsPath, UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(pack.Result),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = 120,
            };
            request.SetRequestHeader("Content-Type", "application/zip");
            request.SetRequestHeader("User-Agent", "SkulInsight/" + MyPluginInfo.PLUGIN_VERSION);
            yield return request.SendWebRequest();
            bool answered = request.result is UnityWebRequest.Result.Success or UnityWebRequest.Result.ProtocolError;
            Plugin.Log.LogInfo($"[Coop] run logs: {key} sent ({pack.Result.Length / 1024} KB), answer " +
                               (answered ? request.responseCode.ToString() : request.error) + (attempt > 1 ? $" (try {attempt})" : ""));
            long code = request.responseCode;
            if (answered && (code is >= 200 and < 300 || code is >= 400 and < 500 && code != 429))
                yield break;
            if (attempt < UploadTries)
                yield return new WaitForSecondsRealtime(60f * attempt);
        }
    }

    private const int UploadTries = 3;

    // ---------------------------------------------------------------- the question (asked once)

    private void MaybeAsk(bool inCastle)
    {
        if (!inCastle || global::UI.Dialogue.anyDialogueOpened || WhatsNew.IsOpen || UpdateNotice.IsOpen || CoopConflictNotice.IsOpen || SettingsPage.IsOpen
            || CoopWindow.IsOpen || ReportWindow.IsOpen || Codex.CodexWindow.IsOpen)
        {
            _castleSince = -1f;
            return;
        }
        if (_castleSince < 0f)
            _castleSince = Time.unscaledTime;
        if (Time.unscaledTime - _castleSince >= 3f)
            ShowAsk();
    }

    private void ShowAsk()
    {
        _ask = UiKit.OverlayCanvas("SkulInsight Co-op run logs", 2250);
        _ask.gameObject.AddComponent<UnityEngine.UI.GraphicRaycaster>();
        ModEventSystem.Ensure();
        AskOpen = true;
        var panel = UiKit.Image("Panel", _ask.transform, new Color32(0x1B, 0x12, 0x24, 0xF2));
        var rect = panel.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(800, 330);
        var outline = panel.gameObject.AddComponent<UnityEngine.UI.Outline>();
        outline.effectColor = new Color32(0x5A, 0x50, 0xC8, 0xFF);
        outline.effectDistance = new Vector2(2, -2);
        UiKit.Text("Title", rect, Loc.T("Send co-op run logs?"), 30, TextAlignmentOptions.Center, new Color32(0xF2, 0xD7, 0x8B, 0xFF))
            .rectTransform.Place(30, 20, 740, 44);
        var body = UiKit.Text("Body", rect,
            Loc.T("Co-op bugs are hard to find without both players' logs. After each co-op run, SkulInsight can send that run's logs to the developer: never public, Steam ids and your account name hidden.") +
            $"\n\n<color=#A89F94>{Loc.T("You can change it later: settings, Co-op, Send co-op run logs.")}</color>", 20, TextAlignmentOptions.Top);
        body.rectTransform.Place(40, 76, 720, 170);
        body.enableAutoSizing = true;
        body.fontSizeMin = 14;
        body.fontSizeMax = 20;
        var buttons = new (string label, Action click, Color color)[]
        {
            (Loc.T("Yes, after every run"), () => Answer(RunLogsChoice.Yes), new Color32(0x3D, 0xDC, 0x97, 0xFF)),
            (Loc.T("No"), () => Answer(RunLogsChoice.No), new Color32(0xE5, 0x62, 0x6A, 0xFF)),
            (Loc.T("Not now"), () => Answer(RunLogsChoice.Ask), new Color32(0x4A, 0x55, 0xC8, 0xFF)),
        };
        float total = 0;
        foreach (var b in buttons)
            total += UiKit.ChipWidth(b.label) + 30 + 12;
        float x = (800 - total + 12) / 2;
        foreach (var (label, click, color) in buttons)
        {
            float w = UiKit.ChipWidth(label) + 30;
            var chip = new UiKit.Chip(rect, label, x, 330 - 22 - 38, w, click, color);
            chip.Background.rectTransform.sizeDelta = new Vector2(w, 38);
            chip.SetOn(true);
            x += w + 12;
        }
        Plugin.Log.LogInfo("[Coop] run logs: asked");
    }

    private void LateUpdate()
    {
        if (_ask != null && Input.GetKeyDown(KeyCode.Escape))
            Answer(RunLogsChoice.Ask);
    }

    private void Answer(RunLogsChoice choice)
    {
        if (_ask != null)
            Destroy(_ask.gameObject);
        _ask = null;
        AskOpen = false;
        MenuSounds.Play(MenuSounds.Kind.Close);
        var pending = _pending.ToArray();
        _pending.Clear(); // "Not now": these runs are not sent, the next one asks again
        if (choice == RunLogsChoice.Ask)
            return;
        if (Plugin.CoopSendRunLogs != null)
            Plugin.CoopSendRunLogs.Value = choice;
        Plugin.Log.LogInfo("[Coop] run logs: the answer is " + choice);
        if (choice == RunLogsChoice.Yes)
            foreach (var (run, end) in pending)
                Patches.Guard.Run("Co-op run logs (send)", () => Send(run, end));
    }
}
