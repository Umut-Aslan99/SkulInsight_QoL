using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using DamageInsight.Coop.Rules;
using DamageInsight.Lang;
using DamageInsight.UI;
using Services;
using Singletons;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;

namespace DamageInsight.Crash;

/// <summary>
/// The balance survey after a co-op run (docs/coop/BALANCE_VOTE.md, Umut 2026-11-28: "which balancing method do you
/// prefer? rate them from 0-10 ... Chapter 1 too hard, too easy"): back in the castle, once per run, a window asks how
/// the run's balance mode felt (0-10), each chapter the run reached (too easy / just right / too hard) and the
/// favourite mode; Send posts it to the server (BalanceVote). Setting Coop/BalanceSurvey (Ask; No = never). A blind
/// run (the host chose "random") shows its mode here for the first time.
/// </summary>
public sealed class BalanceSurvey : MonoBehaviour
{
    /// <summary>What the window needs to know about the run that ended (RunLogs fills it).</summary>
    internal sealed class RunFacts
    {
        public string Key = "", Mode = BalanceModes.Flat;
        public bool Blind, DarkMirror;
        public int MaxChapter, Players, Level, Rooms;
        public float Multiplier;
    }

    public static bool IsOpen => _instance != null && _instance._window != null;

    private static BalanceSurvey _instance;
    private RunFacts _pending;
    private Canvas _window;
    private BalanceVote _vote;
    private float _nextCheck, _castleSince = -1f;
    private readonly List<UiKit.Chip> _ratings = new();
    private readonly List<UiKit.Chip>[] _chapters = new List<UiKit.Chip>[BalanceModes.Chapters];
    private readonly List<UiKit.Chip> _favourites = new();

    private static readonly Color Gold = new Color32(0xF2, 0xD7, 0x8B, 0xFF), Dim = new Color32(0xA8, 0x9F, 0x94, 0xFF),
        Green = new Color32(0x3D, 0xDC, 0x97, 0xFF), Blue = new Color32(0x4A, 0x55, 0xC8, 0xFF), Red = new Color32(0xE5, 0x62, 0x6A, 0xFF),
        Orange = new Color32(0xF0, 0x9A, 0x3C, 0xFF);

    private const float PanelWidth = 940f, PanelHeight = 700f;

    /// <summary>The modes' names and descriptions (BalanceModes keeps them in English; listed here for the translations).</summary>
    internal static readonly string[] ModeTexts =
    {
        Loc.N("Steady"), Loc.N("The same enemy health in every chapter (as before)."),
        Loc.N("Rising"), Loc.N("Less health early, more later (measured from your runs' room times)."),
        Loc.N("Gentle start"), Loc.N("Chapters 1 and 2 are easier, the rest stays the same."),
        Loc.N("Steep climb"), Loc.N("Much less health early, much more from chapter 4 on."),
        Loc.N("Big fights"), Loc.N("Normal enemies fall faster; elites and bosses last longer."),
    };

    private void Awake() => _instance = this;

    /// <summary>A co-op run ended (RunLogs): ask about it in the castle, if the player wants to be asked.</summary>
    internal static void Offer(RunFacts facts)
    {
        if (_instance == null || facts == null || facts.MaxChapter < 1 || facts.Players < 2
            || (Plugin.CoopBalanceSurvey?.Value ?? RunLogsChoice.Ask) == RunLogsChoice.No
            || Coop.Testing.CoopLaunch.Current.FromLauncher)
            return;
        _instance._pending = facts; // the newest run (an unanswered older one is not asked any more)
    }

    /// <summary>The launcher's window test: the survey after a blind Steep climb run that reached chapter 4, with answers.</summary>
    /// <summary>The window test closes it again (the chat pictures come after it).</summary>
    internal static void TestClose()
    {
        if (_instance != null && _instance._window != null)
            _instance.Close("test");
    }

    internal static void TestShow()
    {
        if (_instance == null || _instance._window != null)
            return;
        _instance._pending = new RunFacts { Key = "run-test", Mode = "steep", Blind = true, DarkMirror = true, MaxChapter = 4, Players = 2, Level = 10, Rooms = 60, Multiplier = 2f };
        Patches.Guard.Run("Balance survey (test)", () =>
        {
            _instance.Show();
            _instance.PickRating(7);
            _instance.PickChapter(0, 1);
            _instance.PickChapter(1, 0);
            _instance.PickFavourite("curve");
        });
    }

    private void Update()
    {
        if (_window != null)
        {
            if (Input.GetKeyDown(KeyCode.Escape))
                Patches.Guard.Run("Balance survey", () => Close("not now"));
            return;
        }
        if (_pending == null || Time.unscaledTime < _nextCheck)
            return;
        _nextCheck = Time.unscaledTime + 0.5f;
        var levels = Singleton<Service>.Instance?.levelManager;
        var chapter = levels?.currentChapter;
        bool castle = chapter != null && levels.player != null
                      && chapter.type is Level.Chapter.Type.Castle or Level.Chapter.Type.HardmodeCastle;
        if (!castle || RunLogs.AskOpen || global::UI.Dialogue.anyDialogueOpened || WhatsNew.IsOpen || UpdateNotice.IsOpen
            || CoopConflictNotice.IsOpen || SettingsPage.IsOpen || CoopWindow.IsOpen || ReportWindow.IsOpen
            || Codex.CodexWindow.IsOpen)
        {
            _castleSince = -1f;
            return;
        }
        if (_castleSince < 0f)
            _castleSince = Time.unscaledTime;
        if (Time.unscaledTime - _castleSince >= 4f)
            Patches.Guard.Run("Balance survey", Show);
    }

    private void Show()
    {
        var facts = _pending;
        _pending = null;
        _vote = new BalanceVote
        {
            RunKey = facts.Key, Mode = facts.Mode, Blind = facts.Blind, DarkMirror = facts.DarkMirror,
            Level = facts.Level, Players = facts.Players, Rooms = facts.Rooms, Multiplier = facts.Multiplier,
        };
        _window = UiKit.OverlayCanvas("SkulInsight balance survey", 2300); // above the other forms (the launcher test opens several)
        _window.gameObject.AddComponent<UnityEngine.UI.GraphicRaycaster>();
        ModEventSystem.Ensure();
        var panel = UiKit.Image("Panel", _window.transform, new Color32(0x1B, 0x12, 0x24, 0xF4));
        var rect = panel.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(PanelWidth, PanelHeight);
        var outline = panel.gameObject.AddComponent<UnityEngine.UI.Outline>();
        outline.effectColor = new Color32(0x5A, 0x50, 0xC8, 0xFF);
        outline.effectDistance = new Vector2(2, -2);

        Label(rect, Loc.T("How did this run's balance feel?"), 30, Gold, TextAlignmentOptions.Center, 30, 16, PanelWidth - 60, 42);
        var mode = BalanceModes.Find(facts.Mode);
        string line = Loc.F("Balance: {0}", "<color=#FFC85A>" + Loc.T(mode.Name) + "</color>");
        if (facts.Blind)
            line += "   <color=#A89F94>" + Loc.T("It was random: now you know.") + "</color>";
        Label(rect, line, 21, Color.white, TextAlignmentOptions.Center, 30, 62, PanelWidth - 60, 30);
        Label(rect, Loc.T(mode.About), 16, Dim, TextAlignmentOptions.Center, 30, 92, PanelWidth - 60, 26);

        // the rating 0-10
        float y = 136;
        Label(rect, Loc.T("Rating"), 20, Gold, TextAlignmentOptions.Left, 40, y + 4, 170, 30);
        _ratings.Clear();
        for (int i = 0; i <= 10; i++)
        {
            int value = i;
            var chip = new UiKit.Chip(rect, i.ToString(), 210 + i * 58, y, 52, () => PickRating(value), Orange);
            chip.Background.rectTransform.sizeDelta = new Vector2(52, 36);
            chip.SetOn(false);
            _ratings.Add(chip);
        }
        Label(rect, Loc.T("0 = awful, 10 = perfect"), 14, Dim, TextAlignmentOptions.Left, 210, y + 40, 600, 22);

        // each chapter the run reached
        y = 210;
        string[] feels = { Loc.T("Too easy"), Loc.T("Just right"), Loc.T("Too hard") };
        Color[] feelColors = { Blue, Green, Red };
        int chapters = Math.Min(facts.MaxChapter, BalanceModes.Chapters);
        for (int c = 0; c < BalanceModes.Chapters; c++)
            _chapters[c] = null;
        for (int c = 0; c < chapters; c++)
        {
            int chapter = c;
            Label(rect, Loc.F("Chapter {0}", c + 1), 19, Color.white, TextAlignmentOptions.Left, 40, y + 4, 170, 30);
            var group = new List<UiKit.Chip>();
            float x = 210;
            for (int f = 0; f < 3; f++)
            {
                int feel = f - 1;
                float w = UiKit.ChipWidth(feels[f]) + 24;
                var chip = new UiKit.Chip(rect, feels[f], x, y, w, () => PickChapter(chapter, feel), feelColors[f]);
                chip.Background.rectTransform.sizeDelta = new Vector2(w, 34);
                chip.SetOn(false);
                group.Add(chip);
                x += w + 10;
            }
            _chapters[c] = group;
            y += 42;
        }

        // the favourite mode (two rows when the names are long)
        y = Math.Max(y + 10, 300);
        Label(rect, Loc.T("Your favourite mode"), 20, Gold, TextAlignmentOptions.Left, 40, y, 600, 30);
        y += 36;
        _favourites.Clear();
        float fx = 40;
        var choices = new List<(string id, string name)>();
        foreach (var m in BalanceModes.All)
            choices.Add((m.Id, Loc.T(m.Name)));
        choices.Add(("", Loc.T("No favourite")));
        foreach (var (id, name) in choices)
        {
            float w = UiKit.ChipWidth(name) + 24;
            if (fx + w > PanelWidth - 40)
            {
                fx = 40;
                y += 44;
            }
            string chosen = id;
            var chip = new UiKit.Chip(rect, name, fx, y, w, () => PickFavourite(chosen), Orange);
            chip.Background.rectTransform.sizeDelta = new Vector2(w, 34);
            chip.SetOn(false);
            _favourites.Add(chip);
            fx += w + 10;
        }

        // Send / Not now / Don't ask again
        var buttons = new (string label, Action click, Color color)[]
        {
            (Loc.T("Send"), () => Close("send"), Green),
            (Loc.T("Not now"), () => Close("not now"), Blue),
            (Loc.T("Don't ask again"), () => Close("never"), Red),
        };
        float total = 0;
        foreach (var b in buttons)
            total += UiKit.ChipWidth(b.label) + 30 + 12;
        float bx = (PanelWidth - total + 12) / 2;
        foreach (var (label, click, color) in buttons)
        {
            float w = UiKit.ChipWidth(label) + 30;
            var chip = new UiKit.Chip(rect, label, bx, PanelHeight - 24 - 40, w, click, color);
            chip.Background.rectTransform.sizeDelta = new Vector2(w, 40);
            chip.SetOn(true);
            bx += w + 12;
        }
        Plugin.Log.LogInfo($"[Coop] balance survey: asked ({facts.Mode}{(facts.Blind ? ", blind" : "")}, {chapters} chapters)");
    }

    private static void Label(RectTransform parent, string text, float size, Color color, TextAlignmentOptions align,
        float x, float y, float w, float h)
    {
        var label = UiKit.Text("Text", parent, text, size, align, color);
        label.rectTransform.Place(x, y, w, h);
        label.enableWordWrapping = false;
        label.enableAutoSizing = true;
        label.fontSizeMin = 11;
        label.fontSizeMax = size;
    }

    private void PickRating(int value)
    {
        _vote.Rating = value;
        for (int i = 0; i < _ratings.Count; i++)
            _ratings[i].SetOn(i == value);
    }

    private void PickChapter(int chapter, int feel)
    {
        var group = _chapters[chapter];
        if (group == null)
            return;
        _vote.Chapters[chapter] = (BalanceVote.Feel)feel;
        for (int i = 0; i < group.Count; i++)
            group[i].SetOn(i == feel + 1);
    }

    private void PickFavourite(string id)
    {
        _vote.Favourite = id;
        int index = 0;
        foreach (var m in BalanceModes.All)
            _favourites[index++].SetOn(m.Id == id);
        _favourites[index].SetOn(id.Length == 0);
    }

    private void Close(string how)
    {
        if (_window != null)
            Destroy(_window.gameObject);
        _window = null;
        MenuSounds.Play(MenuSounds.Kind.Close);
        if (how == "never" && Plugin.CoopBalanceSurvey != null)
            Plugin.CoopBalanceSurvey.Value = RunLogsChoice.No;
        Plugin.Log.LogInfo("[Coop] balance survey: " + how);
        if (how != "send" || _vote == null || !_vote.HasAnswer())
            return;
        // kept on the run's record too (the Party tab shows the player's own answer)
        DamageInsight.Patches.Guard.Run("Balance survey: run record", () => History.RunJournal.SetCoopSurvey(_vote.RunKey, _vote.Rating, _vote.Favourite));
        string json = _vote.Json(MyPluginInfo.PLUGIN_VERSION, Application.version, Loc.Current);
        StartCoroutine(CSend(json));
    }

    private static IEnumerator CSend(string json)
    {
        string server = (Plugin.DailyServer?.Value ?? "").TrimEnd('/');
        using var request = new UnityWebRequest(server + BalanceVote.Path, UnityWebRequest.kHttpVerbPOST)
        {
            uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json)),
            downloadHandler = new DownloadHandlerBuffer(),
            timeout = 30,
        };
        request.SetRequestHeader("Content-Type", "application/json");
        request.SetRequestHeader("User-Agent", "SkulInsight/" + MyPluginInfo.PLUGIN_VERSION);
        yield return request.SendWebRequest();
        bool ok = request.result == UnityWebRequest.Result.Success;
        Plugin.Log.LogInfo("[Coop] balance survey sent: " + (ok ? request.responseCode.ToString() : request.error));
        var player = Singleton<Service>.Instance?.levelManager?.player;
        if (ok && player != null)
            Singleton<Service>.Instance.floatingTextSpawner.SpawnBuff(Loc.T("Thank you!"), player.transform.position + Vector3.up * 2.2f);
    }
}
