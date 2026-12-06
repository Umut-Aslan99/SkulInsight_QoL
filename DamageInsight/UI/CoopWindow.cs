using System.Collections.Generic;
using System.Globalization;
using DamageInsight.Coop;
using DamageInsight.Coop.Net;
using DamageInsight.Coop.Rules;
using DamageInsight.Lang;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DamageInsight.UI;

/// <summary>
/// The Co-op window (docs/coop/NEXT_SPECS.md B): what this game is doing in co-op (a state line, the reason when
/// something failed), Host a game / Invite a friend (Steam's overlay) / Leave, and the players with their colour,
/// role and ping, with Kick for the host. Below the players the host's enemy health (Umut 2026-11-23): everyone sees
/// it; the host's arrows change it, the others' ask for more or less, and OK says it suits them; each row shows the
/// player's Dark Mirror progress, a crown for the host and "least progress" for whoever got the least far. Opened from the pause menu (Co-op, below Mods; setting Coop/MenuButton) or
/// the key Coop/WindowKey. Hosting and joining happen in the castle only [DECISION]. Lives on the plugin object only
/// when the co-op switch is on (CoopRuntime.Begin); the look follows the Mods window.
/// </summary>
public sealed class CoopWindow : MonoBehaviour
{
    private const float Width = 980f, Height = 944f, RowHeight = 64f, MatchHeight = 150f, HealthHeight = 76f, BalanceHeight = 52f;
    private static readonly int[] PingSteps = { 100, 150, 200, 300, 500 };
    private static readonly string[] ModeSteps = { "normal", "darkmirror", "any" };
    private const double GoodMs = 120, OkMs = 250;

    private static readonly Color Back = new Color32(0x14, 0x11, 0x27, 0xF7);
    private static readonly Color Frame = new Color32(0x5A, 0x50, 0xC8, 0xFF);
    private static readonly Color Panel = new Color32(0x1C, 0x18, 0x38, 0xFF);
    private static readonly Color PanelEdge = new Color32(0x34, 0x2F, 0x66, 0xFF);
    private static readonly Color RowColor = new Color32(0x25, 0x21, 0x4A, 0xFF);
    private static readonly Color Ink = new Color32(0xEC, 0xEA, 0xF7, 0xFF);
    private static readonly Color Dim = new Color32(0x9C, 0x97, 0xC4, 0xFF);
    private static readonly Color Green = new Color32(0x3D, 0xDC, 0x97, 0xFF);
    private static readonly Color Red = new Color32(0xE5, 0x62, 0x6A, 0xFF);
    private static readonly Color Orange = new Color32(0xF2, 0xA9, 0x3B, 0xFF);
    private static readonly Color Blue = new Color32(0x4A, 0x55, 0xC8, 0xFF);
    private static readonly Color Amber = new Color32(0xFF, 0xC8, 0x5A, 0xFF);
    private static readonly Color SkyBlue = new Color32(0x8C, 0xB4, 0xFF, 0xFF);

    private sealed class PlayerRow
    {
        public GameObject Root;
        public Image Dot, Crown;
        public TextMeshProUGUI Name, Role, Ping, Vote;
        public UiKit.Chip Kick;
        // 0.18.0 social co-op: add a Steam friend, give a heart (matchmaking), mute, block (matchmaking)
        public UiKit.Chip Friend, Heart, Mute, Block;
        public float Width;
        public int Slot = -1;
    }

    private const float IconChip = 40f, IconGap = 6f;

    private static CoopWindow _instance;
    public static bool IsOpen => _instance != null && _instance._canvas != null && _instance._canvas.gameObject.activeSelf;

    private Canvas _canvas;
    private RectTransform _window;
    private TextMeshProUGUI _state, _hint, _playersTitle, _empty, _message;
    private Image _stateDot;
    private UiKit.Chip _host, _invite, _leave, _rejoin;
    // Find a partner (matchmaking, package MM).
    private TextMeshProUGUI _matchStatus, _matchLive, _matchInfo;
    private UiKit.Chip _matchMode, _matchPing, _matchGo;
    // The host's enemy health (COOP_LOG 66).
    private TextMeshProUGUI _healthTitle, _healthHint;
    private UiKit.Chip _healthDown, _healthUp, _healthOk;
    private TextMeshProUGUI _balanceTitle, _balanceHint;
    private UiKit.Chip _balanceLeft, _balanceRight;
    private readonly BalanceSettings _ownBalance = new();
    private readonly PlayerRow[] _rows = new PlayerRow[Protocol.MaxPlayers];
    private int _language = -1;
    private float _nextDraw, _messageUntil;
    private bool _fromMenu;

    private void Awake() => _instance = this;

    // ---------------------------------------------------------------- open / close

    /// <summary>From the pause menu's Co-op button.</summary>
    public static void Open()
    {
        if (_instance != null)
            _instance.Show(fromMenu: true);
    }

    /// <summary>The launcher's window test (CoopWindowTest): the window draws without a Steam lobby.</summary>
    internal static bool LauncherTest;

    /// <summary>The window test: the block list view (with names the test put on a temporary list).</summary>
    internal static void TestShowBlocked(bool on)
    {
        if (_instance == null)
            return;
        _instance._showBlocked = on;
        _instance._nextDraw = 0f;
    }

    /// <summary>The window test presses the enemy health strip's buttons as a player would.</summary>
    internal static void TestPress(int arrow)
    {
        if (_instance == null)
            return;
        if (arrow == 0)
            _instance.OnHealthOk();
        else
            _instance.OnHealthArrow(arrow);
    }

    /// <summary>The pause menu shows the Co-op button: the co-op switch is on (this window exists) and its setting.</summary>
    internal static bool Available => _instance != null && CoopRuntime.Instance?.Lobby != null && Plugin.CoopMenuButton?.Value != false;

    private void Show(bool fromMenu)
    {
        if (_canvas != null && _language != Loc.Version)
        {
            Destroy(_canvas.gameObject);
            _canvas = null;
        }
        if (_canvas == null)
            Build();
        _fromMenu = fromMenu;
        _canvas.gameObject.SetActive(true);
        _nextDraw = 0f;
        EventSystem.current?.SetSelectedGameObject(null);
        MenuSounds.Play(MenuSounds.Kind.Select);
        CoopConflictNotice.ShowNow(); // another co-op mod / missing co-op part: every time the window opens (Umut 2026-11-24)
    }

    private void Close()
    {
        if (_canvas != null)
            _canvas.gameObject.SetActive(false);
        MenuSounds.Play(MenuSounds.Kind.Close);
    }

    /// <summary>Esc / Cancel in the pause menu (PauseReturnPatch): closes the window. False when it isn't open.</summary>
    internal static bool HandleBack()
    {
        if (!IsOpen)
            return false;
        _instance.Close();
        return true;
    }

    private void Update()
    {
        Patches.Guard.Run("Co-op window", () =>
        {
            if (ReportWindow.Busy)
                return; // the report form (opened from here) takes the keys; this window keeps drawing when it closes
            var key = Plugin.CoopWindowKey?.Value ?? default;
            if (key.MainKey != KeyCode.None && key.IsDown() && !SettingsPage.IsOpen && !TextInput.IsTyping() && CoopRuntime.Instance?.Lobby != null)
            {
                if (IsOpen)
                    Close();
                else
                    Show(fromMenu: false);
            }
            else if (IsOpen && !_fromMenu && Input.GetKeyDown(KeyCode.Escape))
                Close(); // opened by its key: no pause menu below takes the Esc
            if (IsOpen && Time.unscaledTime >= _nextDraw)
            {
                _nextDraw = Time.unscaledTime + 0.25f;
                Draw();
            }
        });
    }

    // ---------------------------------------------------------------- building

    private void Build()
    {
        _language = Loc.Version;
        _canvas = UiKit.OverlayCanvas("DamageInsight_CoopWindow", 2150);
        _canvas.gameObject.AddComponent<GraphicRaycaster>();
        ModEventSystem.Ensure();

        var shade = UiKit.Image("Shade", _canvas.transform, new Color(0, 0, 0, 0.72f));
        shade.rectTransform.Fill();
        var window = UiKit.Image("Window", _canvas.transform, Back);
        _window = window.rectTransform;
        _window.anchorMin = _window.anchorMax = _window.pivot = new Vector2(0.5f, 0.5f);
        _window.sizeDelta = new Vector2(Width, Height);
        Outline(window, Frame, 2.5f);

        // Header: icon, title, what this is; Close on the right.
        var icon = UiKit.Image("Icon", _window, Color.white, PixelIcons.Get("skull"));
        icon.preserveAspect = true;
        icon.rectTransform.Place(24, 16, 48, 48);
        Text(_window, $"<b>{Loc.T("Co-op")}</b>", 34, Ink).rectTransform.Place(84, 12, 400, 44);
        Text(_window, Loc.T("Play with friends through Steam. Everyone needs the same SkulInsight version and the same mods."), 15, Dim)
            .rectTransform.Place(86, 52, Width - 86 - 100, 22);
        var close = new UiKit.Chip(_window, "X", Width - 24 - 56, 22, 56, Close, Red);
        close.Background.rectTransform.sizeDelta = new Vector2(56, 36);
        close.ClickSound = false;
        close.SetOn(true);

        // The state: a dot and a line, and a dim hint below.
        var statePanel = PanelAt("State", 20, 88, Width - 40, 96);
        _stateDot = UiKit.Image("Dot", statePanel, Dim);
        _stateDot.rectTransform.Place(20, 24, 14, 14);
        _state = Text(statePanel, "", 22, Ink);
        _state.rectTransform.Place(46, 14, Width - 40 - 66, 34);
        NoWrap(_state);
        _hint = Text(statePanel, "", 16, Dim);
        _hint.rectTransform.Place(46, 52, Width - 40 - 66, 40);

        // The players.
        float listTop = 88 + 96 + 16, listHeight = Height - listTop - 96 - MatchHeight - 16 - (HealthHeight + 12) - (BalanceHeight + 12);
        var players = PanelAt("Players", 20, listTop, Width - 40, listHeight);
        _playersTitle = Text(players, Loc.T("Players"), 22, Ink);
        _playersTitle.rectTransform.Place(16, 10, 600, 32);
        // A bug report: the report form (REPORTS.md; it sends to the server or falls back to the zip and GitHub's page);
        // "Save logs" packs the zip alone (COOP_LOG 64).
        float rx = Width - 40 - 12;
        foreach (var (label, onClick, color) in new (string, System.Action, Color)[]
                     { (Loc.T("Report a bug or idea"), ReportWindow.Open, Orange), (Loc.T("Save logs"), () => OnReport(false), Blue) })
        {
            float w = UiKit.ChipWidth(label) + 26;
            rx -= w;
            var chip = new UiKit.Chip(players, label, rx, 8, w, onClick, color);
            chip.Background.rectTransform.sizeDelta = new Vector2(w, 34);
            rx -= 8;
        }
        BuildBlockList(players, rx);
        _empty = Text(players, "", 18, Dim, TextAlignmentOptions.Center);
        _empty.rectTransform.Place(16, 60, Width - 40 - 32, listHeight - 80);
        for (int i = 0; i < _rows.Length; i++)
            _rows[i] = MakeRow(players, 12, 50 + i * (RowHeight + 6), Width - 40 - 24);

        // The host's enemy health: the numbers, a line on what the arrows do, and Down / Up / OK on the right.
        float healthTop = listTop + listHeight + 12, panelWidth = Width - 40;
        var health = PanelAt("Health", 20, healthTop, panelWidth, HealthHeight);
        var heart = UiKit.Image("Icon", health, Color.white, PixelIcons.Get("heart"));
        heart.preserveAspect = true;
        heart.rectTransform.Place(16, (HealthHeight - 30) / 2, 30, 30);
        string ok = Loc.T("OK");
        float okWidth = UiKit.ChipWidth(ok) + 24, arrow = 52f, chipY = (HealthHeight - 38) / 2;
        float okX = panelWidth - 16 - okWidth, upX = okX - 8 - arrow, downX = upX - 8 - arrow;
        _healthDown = HealthChip(health, "↓", downX, chipY, arrow, () => OnHealthArrow(-1), Blue);
        _healthUp = HealthChip(health, "↑", upX, chipY, arrow, () => OnHealthArrow(+1), Orange);
        _healthOk = HealthChip(health, ok, okX, chipY, okWidth, OnHealthOk, Green);
        _healthTitle = Text(health, "", 20, Ink);
        // 34 high: the "·" comes from the CJK fallback font, whose taller line overflowed a 28 box at 20 px and the
        // ellipsis cut the numbers after "normal x2.25" (window test, COOP_LOG 66).
        _healthTitle.rectTransform.Place(56, 4, downX - 12 - 56, 34);
        NoWrap(_healthTitle);
        _healthHint = Text(health, "", 14, Dim);
        _healthHint.rectTransform.Place(56, 38, downX - 12 - 56, 36);

        // The balance mode (docs/coop/BALANCE_VOTE.md): the run's mode, what it does, the host's arrows.
        var balance = PanelAt("Balance", 20, healthTop + HealthHeight + 12, panelWidth, BalanceHeight);
        float barrow = 44f, bchipY = (BalanceHeight - 36) / 2;
        float rightX = panelWidth - 16 - barrow, leftX = rightX - 8 - barrow;
        _balanceLeft = HealthChip(balance, "<", leftX, bchipY, barrow, () => OnBalanceArrow(-1), Blue);
        _balanceRight = HealthChip(balance, ">", rightX, bchipY, barrow, () => OnBalanceArrow(+1), Orange);
        _balanceLeft.Background.rectTransform.sizeDelta = _balanceRight.Background.rectTransform.sizeDelta = new Vector2(barrow, 36);
        _balanceTitle = Text(balance, "", 19, Ink);
        _balanceTitle.rectTransform.Place(16, 2, 330, 28);
        NoWrap(_balanceTitle);
        _balanceHint = Text(balance, "", 14, Dim);
        _balanceHint.rectTransform.Place(16, 28, leftX - 12 - 16, 22);
        NoWrap(_balanceHint);

        // Find a partner: the mode, the highest ping, Search / Stop (or Turn on matchmaking), the search's state.
        var match = PanelAt("Match", 20, healthTop + HealthHeight + 12 + BalanceHeight + 16, Width - 40, MatchHeight);
        Text(match, Loc.T("Find a partner"), 22, Ink).rectTransform.Place(16, 8, 300, 32);
        // Who searches now, by mode, also before this game queues (COOP_LOG 67): right of the title.
        _matchLive = Text(match, "", 16, Dim, TextAlignmentOptions.TopRight);
        _matchLive.rectTransform.Place(320, 12, Width - 40 - 320 - 16, 28);
        NoWrap(_matchLive);
        _matchStatus = Text(match, "", 16, Dim);
        _matchStatus.rectTransform.Place(16, 40, Width - 40 - 32, 24);
        NoWrap(_matchStatus);
        // Why nobody matches (other mods, another version) while searching; else the busiest time on this PC's clock.
        _matchInfo = Text(match, "", 14, Dim);
        _matchInfo.rectTransform.Place(16, 63, Width - 40 - 32, 39);
        float mx = 16, my = MatchHeight - 48;
        _matchMode = PanelChip(match, 250, ref mx, my, OnMatchMode, Blue);
        _matchPing = PanelChip(match, 230, ref mx, my, OnMatchPing, Blue);
        _matchGo = PanelChip(match, 300, ref mx, my, OnMatchGo, Green);

        // Bottom: Host, Invite, Leave on the left; a message; Close on the right.
        float y = Height - 76 + 8, x = 20;
        float rejoinX = x;
        _host = BottomChip(Loc.T("Host a game"), ref x, y, OnHost, Green);
        _invite = BottomChip(Loc.T("Invite a friend"), ref x, y, OnInvite, Blue);
        _leave = BottomChip(Loc.T("Leave"), ref x, y, OnLeave, Red);
        // U3: "Rejoin the run" in the place of Host and Invite (hosting needs the castle, a rejoin the run)
        _rejoin = BottomChip(Loc.T("Rejoin the run"), ref rejoinX, y, OnRejoin, Green);
        _rejoin.Background.gameObject.SetActive(false);
        string closeLabel = Loc.T("Close");
        float closeWidth = UiKit.ChipWidth(closeLabel) + 30;
        var bottomClose = new UiKit.Chip(_window, closeLabel, Width - 20 - closeWidth, y, closeWidth, Close);
        bottomClose.Background.rectTransform.sizeDelta = new Vector2(closeWidth, 40);
        bottomClose.ClickSound = false;
        _message = Text(_window, "", 16, Orange);
        _message.rectTransform.Place(x + 8, y + 8, Width - 20 - closeWidth - 16 - (x + 8), 28);
        NoWrap(_message);
        _canvas.gameObject.SetActive(false);
    }

    private UiKit.Chip BottomChip(string label, ref float x, float y, System.Action onClick, Color color)
    {
        float w = UiKit.ChipWidth(label) + 30;
        var chip = new UiKit.Chip(_window, label, x, y, w, onClick, color);
        chip.Background.rectTransform.sizeDelta = new Vector2(w, 40);
        x += w + 8;
        return chip;
    }

    private static UiKit.Chip HealthChip(RectTransform parent, string label, float x, float y, float w, System.Action onClick, Color color)
    {
        var chip = new UiKit.Chip(parent, label, x, y, w, onClick, color);
        chip.Background.rectTransform.sizeDelta = new Vector2(w, 38);
        chip.Label.fontSize = label.Length == 1 ? 24 : 18;
        return chip;
    }

    private static UiKit.Chip PanelChip(RectTransform parent, float w, ref float x, float y, System.Action onClick, Color color)
    {
        var chip = new UiKit.Chip(parent, "", x, y, w, onClick, color);
        chip.Background.rectTransform.sizeDelta = new Vector2(w, 38);
        x += w + 8;
        return chip;
    }

    private RectTransform PanelAt(string name, float x, float y, float w, float h)
    {
        var panel = UiKit.Image(name, _window, Panel);
        panel.rectTransform.Place(x, y, w, h);
        Outline(panel, PanelEdge, 1.5f);
        return panel.rectTransform;
    }

    private PlayerRow MakeRow(RectTransform parent, float x, float y, float w)
    {
        var row = new PlayerRow();
        var back = UiKit.Image("Player", parent, RowColor);
        back.rectTransform.Place(x, y, w, RowHeight);
        row.Root = back.gameObject;
        row.Dot = UiKit.Image("Dot", back.transform, Ink);
        row.Dot.rectTransform.Place(18, RowHeight / 2 - 8, 16, 16);
        // The host's mark (Umut 2026-11-23: "Host should always be marked"): a crown where the others have the dot.
        row.Crown = UiKit.Image("Crown", back.transform, Color.white, PixelIcons.Get("crown"));
        row.Crown.preserveAspect = true;
        row.Crown.rectTransform.Place(12, RowHeight / 2 - 14, 28, 28);
        row.Crown.gameObject.SetActive(false);
        row.Name = Text(back.transform, "", 22, Ink);
        row.Name.richText = false; // a player's name is shown as typed
        // Heights with room for a descender: at 22 px the role's line ("host · you") grew taller than its box at the
        // "y", and the ellipsis cut it to "host..." (Umut's solo Steam check, COOP_LOG 59h).
        row.Name.rectTransform.Place(46, 5, 284, 34);
        NoWrap(row.Name);
        // What the player says about the host's enemy health: wants more / less, or OK.
        row.Vote = Text(back.transform, "", 18, Ink);
        row.Vote.rectTransform.Place(338, 8, 146, 30);
        NoWrap(row.Vote);
        row.Role = Text(back.transform, "", 15, Dim);
        // to 566: the longest line (your own row as host with the least progress: "Host · du · wenigster Fortschritt ·
        // Dunkler Spiegel 10 geschafft") needs ~500; a row's ping on the right is short (own row: none)
        row.Role.rectTransform.Place(46, 35, 520, 28);
        NoWrap(row.Role);
        row.Ping = Text(back.transform, "", 18, Ink, TextAlignmentOptions.Right);
        row.Ping.rectTransform.Place(w - 140 - 24 - 150, 18, 150, 30);
        NoWrap(row.Ping);
        row.Ping.enableAutoSizing = true;
        row.Ping.fontSizeMin = 13;
        row.Ping.fontSizeMax = 18;
        string kick = Loc.T("Kick");
        float kw = UiKit.ChipWidth(kick) + 24;
        row.Kick = new UiKit.Chip(back.transform, kick, w - 16 - kw, (RowHeight - 36) / 2, kw, () => OnKick(row), Red);
        row.Kick.Background.rectTransform.sizeDelta = new Vector2(kw, 36);
        row.Width = w;
        row.Friend = IconChipAt(back.transform, "friend", () => OnFriend(row));
        row.Heart = IconChipAt(back.transform, "heart", () => OnHeart(row));
        row.Mute = IconChipAt(back.transform, "mute", () => OnMute(row));
        row.Block = IconChipAt(back.transform, "block", () => OnBlock(row));
        row.Friend.Hovered = on => Hint(on, () => FriendHint(row));
        row.Heart.Hovered = on => Hint(on, () => HeartHint(row));
        row.Mute.Hovered = on => Hint(on, () => CoopSocial.Current?.IsMuted(row.Slot) == true
            ? Loc.T("Unmute: show their chat lines and stickers again.") : Loc.T("Mute: hide this player's chat lines and stickers."));
        row.Block.Hovered = on => Hint(on, () => CoopSocial.Current?.IsBlocked(CoopRuntime.Instance?.Session?.PlayerAt(row.Slot)) == true
            ? Loc.T("Unblock: matchmaking may pair you again.") : Loc.T("Block: muted, and matchmaking never pairs you with this player again."));
        row.Root.SetActive(false);
        return row;
    }

    /// <summary>A square button with a pixel icon (the rows' social buttons).</summary>
    private static UiKit.Chip IconChipAt(Transform parent, string icon, System.Action onClick)
    {
        var chip = new UiKit.Chip(parent, "", 0, (RowHeight - 36) / 2, IconChip, onClick, Blue);
        chip.Background.rectTransform.sizeDelta = new Vector2(IconChip, 36);
        var image = UiKit.Image("Icon", chip.Background.transform, Color.white, PixelIcons.Get(icon));
        image.preserveAspect = true;
        image.raycastTarget = false;
        image.rectTransform.Place((IconChip - 24) / 2, 6, 24, 24);
        chip.Background.gameObject.SetActive(false);
        return chip;
    }

    private string _hintShown;

    // The block list (S5): the players panel shows it instead of the players; Unblock per name.
    private UiKit.Chip _blockedChip;
    private bool _showBlocked;
    private readonly (GameObject root, TextMeshProUGUI name, UiKit.Chip unblock)[] _blockedRows = new (GameObject, TextMeshProUGUI, UiKit.Chip)[Protocol.MaxPlayers];
    private readonly string[] _blockedKeys = new string[Protocol.MaxPlayers];

    private void BuildBlockList(RectTransform players, float rightX)
    {
        float w = 250f;
        _blockedChip = new UiKit.Chip(players, "", rightX - w, 8, w, () =>
        {
            _showBlocked = !_showBlocked;
            _nextDraw = 0f;
        }, Blue);
        _blockedChip.Background.rectTransform.sizeDelta = new Vector2(w, 34);
        string unblock = Loc.T("Unblock");
        float uw = UiKit.ChipWidth(unblock) + 24, rowW = Width - 40 - 24;
        for (int i = 0; i < _blockedRows.Length; i++)
        {
            int index = i;
            var back = UiKit.Image("Blocked", players, RowColor);
            back.rectTransform.Place(12, 50 + i * (RowHeight + 6), rowW, RowHeight);
            var name = Text(back.transform, "", 20, Ink);
            name.richText = false;
            name.rectTransform.Place(20, 16, rowW - uw - 60, 32);
            NoWrap(name);
            var chip = new UiKit.Chip(back.transform, unblock, rowW - 16 - uw, (RowHeight - 36) / 2, uw, () => OnUnblock(index), Orange);
            chip.Background.rectTransform.sizeDelta = new Vector2(uw, 36);
            back.gameObject.SetActive(false);
            _blockedRows[i] = (back.gameObject, name, chip);
        }
    }

    private void OnUnblock(int index)
    {
        string key = _blockedKeys[index];
        if (string.IsNullOrEmpty(key))
            return;
        string name = "";
        foreach (var entry in BlockList.All)
            if (entry.key == key)
                name = entry.name;
        BlockList.Remove(key);
        Plugin.Log.LogInfo("[Coop] block: unblocked from the list (" + BlockList.Count + " left)");
        Say(Loc.F("{0} is not blocked any more.", name));
        _nextDraw = 0f;
    }

    /// <summary>The block list view (newest first, as many as fit) or nothing; true while it is shown.</summary>
    private bool DrawBlockList()
    {
        int count = BlockList.Count;
        _blockedChip.Background.gameObject.SetActive(count > 0 || _showBlocked);
        _blockedChip.Label.text = _showBlocked ? Loc.T("Back to the players") : Loc.F("Blocked players ({0})", count);
        _blockedChip.SetOn(true);
        if (count == 0 && _showBlocked && !LauncherTest)
            _showBlocked = false;
        for (int i = 0; i < _blockedRows.Length; i++)
        {
            int at = count - 1 - i;
            bool shown = _showBlocked && at >= 0;
            _blockedRows[i].root.SetActive(shown);
            _blockedKeys[i] = shown ? BlockList.All[at].key : null;
            if (shown)
                _blockedRows[i].name.text = BlockList.All[at].name.Length > 0 ? BlockList.All[at].name : "?";
        }
        if (_showBlocked)
        {
            _playersTitle.text = Loc.T("Blocked players") + (count > _blockedRows.Length ? $"  <color=#9C97C4>{_blockedRows.Length} / {count}</color>" : "");
            _empty.text = count == 0 ? Loc.T("Nobody blocked.") : "";
        }
        return _showBlocked;
    }

    /// <summary>The mouse on an icon button: what it does, in the message line at the bottom.</summary>
    private void Hint(bool on, System.Func<string> text)
    {
        if (on)
        {
            _hintShown = text() ?? "";
            Say(_hintShown);
        }
        else if (_hintShown != null && _message != null && _message.text == _hintShown)
        {
            _message.text = "";
            _hintShown = null;
        }
    }

    private static string FriendHint(PlayerRow row)
    {
        var social = CoopSocial.Current;
        var player = CoopRuntime.Instance?.Session?.PlayerAt(row.Slot);
        if (social == null || player == null)
            return "";
        return social.FriendChipOf(player) switch
        {
            CoopSocial.FriendChip.Add => Loc.T("Add as Steam friend (opens Steam's friend request)."),
            CoopSocial.FriendChip.Waiting => Loc.F("Waiting for {0} to agree. Press again to take it back.", player.Name),
            _ => Loc.T("Share Steam profiles: once both of you pressed it, you can add each other as Steam friends."),
        };
    }

    private static string HeartHint(PlayerRow row)
    {
        var social = CoopSocial.Current;
        if (social == null)
            return "";
        return social.HeartGiven(row.Slot) ? Loc.T("You gave a heart in this match.")
            : Loc.T("Give a heart: a thank-you that counts on their matchmaking profile (one per match).");
    }

    private void OnFriend(PlayerRow row)
    {
        var social = CoopSocial.Current;
        var player = CoopRuntime.Instance?.Session?.PlayerAt(row.Slot);
        if (social == null || player == null)
            return;
        if (social.PressFriend(player) is { } why)
            Say(why);
        else
            Hint(true, () => FriendHint(row));
        _nextDraw = 0f;
    }

    private void OnHeart(PlayerRow row)
    {
        var social = CoopSocial.Current;
        var player = CoopRuntime.Instance?.Session?.PlayerAt(row.Slot);
        if (social == null || player == null)
            return;
        if (social.GiveHeart(player))
            Say(Loc.F("You gave {0} a heart.", player.Name));
        _nextDraw = 0f;
    }

    private void OnMute(PlayerRow row)
    {
        var player = CoopRuntime.Instance?.Session?.PlayerAt(row.Slot);
        if (player == null)
            return;
        CoopSocial.Current?.ToggleMute(player);
        Say(CoopSocial.Current?.IsMuted(row.Slot) == true ? Loc.F("{0} is muted.", player.Name) : Loc.F("{0} is not muted any more.", player.Name));
        _nextDraw = 0f;
    }

    private void OnBlock(PlayerRow row)
    {
        var player = CoopRuntime.Instance?.Session?.PlayerAt(row.Slot);
        var social = CoopSocial.Current;
        if (social == null || player == null)
            return;
        bool on = social.ToggleBlock(player);
        Say(on ? Loc.F("{0} is blocked: muted, and matchmaking never pairs you again.", player.Name) : Loc.F("{0} is not blocked any more.", player.Name));
        _nextDraw = 0f;
    }

    /// <summary>The row's social buttons right to left before Kick (only the ones that apply), and the ping box left of
    /// them. Returns the x where the role line has to end.</summary>
    private float LayoutSocial(PlayerRow row, CoopSession session, RosterEntry player, bool me, bool kick, List<string> roleParts)
    {
        var social = CoopSocial.Current;
        bool test = LauncherTest; // the window test pictures every button
        bool friend = false, heart = false, mute = false, block = false;
        if (!me && social != null && social.Session == session)
        {
            var friendState = social.FriendChipOf(player);
            friend = friendState != CoopSocial.FriendChip.Hidden;
            heart = social.CanHeart(player) || (test && Plugin.CoopHearts?.Value != false);
            mute = true;
            block = social.MatchSession || test;
            if (friend)
            {
                if (friendState == CoopSocial.FriendChip.Add)
                    row.Friend.SetColor(Green, Ink);
                else if (friendState == CoopSocial.FriendChip.Waiting)
                    row.Friend.SetColor(Amber, Ink);
                else
                    row.Friend.SetColor(Blue, Ink);
                if (social.MatchSession && social.Friends.TheyOffered(player.Slot) && !social.Friends.Offered(player.Slot))
                    roleParts.Add($"<color=#8CB4FF>{Loc.T("wants to be Steam friends")}</color>");
                else if (friendState == CoopSocial.FriendChip.Waiting)
                    roleParts.Add(Loc.F("waiting for {0} to agree", player.Name));
            }
            if (heart)
            {
                if (social.HeartGiven(player.Slot))
                    row.Heart.SetColor(Red, Ink);
                else
                    row.Heart.SetColor(PanelEdge, Ink);
            }
            bool muted = social.IsMuted(player.Slot);
            row.Mute.SetColor(muted ? Orange : PanelEdge, Ink);
            if (muted)
                roleParts.Add($"<color=#F2A93B>{Loc.T("muted")}</color>");
            if (block)
            {
                bool blocked = social.IsBlocked(player);
                row.Block.SetColor(blocked ? Red : PanelEdge, Ink);
                if (blocked)
                    roleParts.Add($"<color=#E5626A>{Loc.T("blocked")}</color>");
            }
        }
        if (social != null && social.Session == session && social.MatchSession && Plugin.CoopHearts?.Value != false)
        {
            // everyone's public hearts, your own too (S2)
            int hearts = CoopRuntime.Instance?.Matchmaking?.HeartsOf(player.PlayerId) ?? -1;
            if (hearts > 0)
                roleParts.Add($"<color=#E5626A>{Loc.P("{0} heart", "{0} hearts", hearts)}</color>");
        }
        float x = kick ? row.Kick.Background.rectTransform.anchoredPosition.x - IconGap : row.Width - 16;
        foreach (var (chip, shown) in new[] { (row.Block, block), (row.Mute, mute), (row.Heart, heart), (row.Friend, friend) })
        {
            chip.Background.gameObject.SetActive(shown);
            if (!shown)
                continue;
            x -= IconChip;
            var rt = chip.Background.rectTransform;
            rt.anchoredPosition = new Vector2(x, rt.anchoredPosition.y);
            x -= IconGap;
        }
        var ping = row.Ping.rectTransform;
        ping.anchoredPosition = new Vector2(x - 4 - ping.sizeDelta.x, ping.anchoredPosition.y);
        return x - 4;
    }

    // ---------------------------------------------------------------- buttons

    private void OnHost()
    {
        var runtime = CoopRuntime.Instance;
        var lobby = runtime?.Lobby;
        if (lobby == null)
            return;
        if (!lobby.CanHost)
            Say(Loc.T("Leave this game first."));
        else if (!lobby.SteamReady)
            Say(NoSteamText());
        else if (!CoopRuntime.InCastle)
            Say(Loc.T("Hosting and joining work in the castle only."));
        else if (CoopConflicts.Blocker is { } blocked)
        {
            Say(blocked);
            CoopConflictNotice.ShowNow();
        }
        else
            runtime.HostSteam();
        _nextDraw = 0f;
    }

    private void OnInvite()
    {
        var lobby = CoopRuntime.Instance?.Lobby;
        if (lobby == null)
            return;
        if (!lobby.CanInvite)
            Say(Loc.T("Host a game first, then invite your friends."));
        else if (!lobby.Invite())
            Say(Loc.T("The Steam overlay did not open: switch it on in Steam (Settings, In game)."));
    }

    private void OnLeave()
    {
        var runtime = CoopRuntime.Instance;
        if (runtime != null && (runtime.InMatchSession || runtime.InRejoinSession))
        {
            runtime.LeaveMatch(); // a matchmaking session has no lobby
            runtime.LeaveRejoin(); // nor has a rejoin
            _nextDraw = 0f;
            return;
        }
        var lobby = runtime?.Lobby;
        if (lobby == null || !lobby.CanLeave)
            return;
        lobby.Leave();
        _nextDraw = 0f;
    }

    /// <summary>U3: back into the remembered run (this game continued it after a crash).</summary>
    private void OnRejoin()
    {
        var runtime = CoopRuntime.Instance;
        if (runtime == null)
            return;
        string why = runtime.RejoinRun();
        if (why != null && why != CoopConflicts.Blocker)
            Say(Loc.F("Co-op could not start: {0}", why));
        else if (why != null)
            Say(why);
        _nextDraw = 0f;
    }

    // ---------------------------------------------------------------- find a partner

    private void OnMatchMode()
    {
        if (Plugin.CoopMatchMode == null || CoopRuntime.Instance?.Matchmaking?.Client.Searching == true)
            return;
        int i = System.Array.IndexOf(ModeSteps, Plugin.CoopMatchMode.Value);
        Plugin.CoopMatchMode.Value = ModeSteps[(i + 1) % ModeSteps.Length];
        _nextDraw = 0f;
    }

    private void OnMatchPing()
    {
        if (Plugin.CoopMaxPing == null || CoopRuntime.Instance?.Matchmaking?.Client.Searching == true)
            return;
        int now = Plugin.CoopMaxPing.Value, next = PingSteps[0];
        foreach (int step in PingSteps)
            if (step > now)
            {
                next = step;
                break;
            }
        Plugin.CoopMaxPing.Value = next;
        _nextDraw = 0f;
    }

    private void OnMatchGo()
    {
        var matchmaking = CoopRuntime.Instance?.Matchmaking;
        if (matchmaking == null)
            return;
        if (!matchmaking.Enabled)
        {
            // Off until the player turns it on (the line above says what is sent).
            if (Plugin.CoopMatchmaking != null)
                Plugin.CoopMatchmaking.Value = true;
        }
        else if (matchmaking.Client.Searching)
            matchmaking.Cancel();
        else
        {
            matchmaking.PlayerStarted();
            if (matchmaking.Start() is { } why)
                Say(why);
        }
        _nextDraw = 0f;
    }

    private void DrawMatch(CoopRuntime runtime)
    {
        var matchmaking = runtime.Matchmaking;
        if (matchmaking == null)
            return;
        var client = matchmaking.Client;
        string mode = Plugin.CoopMatchMode?.Value ?? "any";
        _matchMode.Label.text = Loc.F("Mode: {0}", MatchFoundBox.ModeText(mode, -1));
        _matchPing.Label.text = Loc.F("Max ping: {0} ms", Plugin.CoopMaxPing?.Value ?? 200);
        _matchMode.SetOn(!client.Searching);
        _matchPing.SetOn(!client.Searching);
        _matchGo.Label.text = !matchmaking.Enabled ? Loc.T("Turn on matchmaking") : client.Searching ? Loc.T("Stop searching") : Loc.T("Search");
        bool busy = runtime.Session is { State: not SessionState.Ended };
        _matchGo.SetOn(!matchmaking.Enabled || client.Searching || (client.CanStart && !busy && CoopRuntime.InCastle));
        MatchStatusText(matchmaking, runtime, out string text, out Color color);
        _matchStatus.text = text;
        _matchStatus.color = color;

        matchmaking.WantStats();
        var stats = matchmaking.Stats;
        _matchLive.text = stats == null ? ""
            : $"<color=#ECEAF7>{Loc.F("Searching now: {0}", stats.Looking)}</color>  " +
              Loc.F("normal {0} · Dark Mirror {1} · any mode {2}", stats.Normal, stats.DarkMirror, stats.Any);
        var last = client.Last;
        bool searching = client.State is Coop.Match.MatchState.Queueing or Coop.Match.MatchState.Queued;
        if (searching && last != null && last.OtherMods > 0)
        {
            // Umut 2026-11-23: "couldnt match because the mod lists differ, please consider running only BepinEx and
            // SkulInsight QoL"
            _matchInfo.text = Loc.T("Couldn't match with the players searching now: your mod lists differ. Consider running only BepInEx and SkulInsight QoL.");
            _matchInfo.color = Orange;
        }
        else if (searching && last != null && last.OtherVersion > 0)
        {
            _matchInfo.text = UpdateNotice.Outdated
                ? Loc.T("Couldn't match with the players searching now: they play a newer SkulInsight QoL. Please update yours.")
                : Loc.T("Couldn't match with the players searching now: they play another SkulInsight QoL version.");
            _matchInfo.color = Orange;
        }
        else
        {
            int busiest = stats?.BusiestUtcHour ?? -1;
            _matchInfo.text = busiest < 0 ? ""
                : Loc.F("Busiest time on your clock: {0} (the last {1} days).",
                    Coop.Match.QueueStats.LocalHourSpan(busiest, System.DateTime.UtcNow), stats.HoursDays);
            _matchInfo.color = Dim;
        }
        if (LauncherTest && TestMatchInfo != null)
        {
            _matchInfo.text = TestMatchInfo; // the window test's picture of the longest notice
            _matchInfo.color = Orange;
        }
    }

    /// <summary>The window test (CoopWindowTest) puts this text into the match panel's info line for a picture.</summary>
    internal static string TestMatchInfo;

    /// <summary>The search's state in plain words.</summary>
    private static void MatchStatusText(Coop.Match.CoopMatchmaking matchmaking, CoopRuntime runtime, out string text, out Color color)
    {
        var client = matchmaking.Client;
        color = Dim;
        if (!matchmaking.Enabled)
        {
            text = Loc.T("Off. When on, it sends your player id, Steam id, name, versions, mods, mode and Steam ping location to the daily run server while you search.");
            return;
        }
        var last = client.Last;
        switch (client.State)
        {
            case Coop.Match.MatchState.Queueing:
            case Coop.Match.MatchState.Queued:
                int s = client.SearchSeconds;
                text = Loc.F("Searching for {0}. Players looking: {1}", (s / 60) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture), last?.Looking ?? 0);
                if (last != null && last.Notice == "partner_declined")
                    text = Loc.T("Your partner declined. Searching again.") + "  " + text;
                else if (last != null && last.Notice == "partner_timeout")
                    text = Loc.T("Your partner did not answer. Searching again.") + "  " + text;
                else if (last != null && client.Ticket != null && last.MaxPing > client.Ticket.MaxPing)
                    text += "  " + Loc.F("Searching wider: up to {0} ms.", last.MaxPing);
                color = Amber;
                return;
            case Coop.Match.MatchState.Proposed:
            case Coop.Match.MatchState.Accepted:
                text = Loc.T("Match found");
                color = Green;
                return;
            case Coop.Match.MatchState.Confirmed:
                text = Loc.F("Match found! Connecting to {0}...", matchmaking.PartnerName);
                color = Amber;
                return;
            case Coop.Match.MatchState.Cooldown:
                text = Loc.F("Too many declined matches: search again in {0} min.", (client.CooldownSecondsLeft + 59) / 60);
                color = Red;
                return;
            case Coop.Match.MatchState.ServerOff:
                text = Loc.T("The matchmaking server is off right now. Invite a friend instead.");
                color = Red;
                return;
            case Coop.Match.MatchState.Failed:
                color = Red;
                text = client.Problem switch
                {
                    Coop.Match.MatchProblem.Offline => Loc.T("No connection to the matchmaking server."),
                    Coop.Match.MatchProblem.VersionRefused => Loc.T("The server did not take your versions: update SkulInsight."),
                    Coop.Match.MatchProblem.Timeout => Loc.T("You did not answer in time."),
                    Coop.Match.MatchProblem.Replaced => Loc.T("You searched in another game."),
                    Coop.Match.MatchProblem.Lost or Coop.Match.MatchProblem.Expired => Loc.T("The search ended. Search again."),
                    _ => Loc.T("The matchmaking server has a problem. Try again in a moment."),
                };
                return;
            case Coop.Match.MatchState.Cancelled:
                text = client.Problem == Coop.Match.MatchProblem.Declined ? Loc.T("You declined the match.") : "";
                return;
            case Coop.Match.MatchState.Done:
                if (runtime.InMatchSession)
                {
                    text = Loc.F("In a co-op game with {0}.", matchmaking.PartnerName);
                    color = Green;
                }
                else if (matchmaking.ConnectProblem.Length > 0)
                {
                    text = Loc.T("The match did not connect. Search again.");
                    color = Red;
                }
                else
                    text = "";
                return;
            default:
                text = "";
                return;
        }
    }

    private void OnKick(PlayerRow row)
    {
        var session = CoopRuntime.Instance?.Session;
        if (session == null || !session.IsHost || row.Slot <= 0)
            return;
        string name = session.PlayerAt(row.Slot)?.Name ?? "";
        // [DECISION] Kick without a ban: a friend kicked by mistake can be invited again.
        if (session.Kick(row.Slot))
            Say(Loc.F("{0} was removed from the game.", name));
        _nextDraw = 0f;
    }

    private void OnReport(bool issue)
    {
        string zip = Crash.BugReport.MakeAndOpen(issue, out string problem);
        if (zip == null)
            Say(Loc.F("The logs could not be packed: {0}", problem));
        else if (issue)
            Say(Loc.F("Saved {0} (Steam ids hidden): drag it into the GitHub page.", System.IO.Path.GetFileName(zip)));
        else
            Say(Loc.F("Saved {0} (Steam ids hidden) in the folder that opened.", System.IO.Path.GetFileName(zip)));
    }

    private void Say(string text)
    {
        _message.text = text;
        _messageUntil = Time.unscaledTime + 8f;
    }

    // ---------------------------------------------------------------- drawing

    private void Draw()
    {
        var runtime = CoopRuntime.Instance;
        var lobby = runtime?.Lobby;
        if (lobby == null && !LauncherTest)
            return;
        var session = runtime.Session;
        bool live = session != null && session.State != SessionState.Ended;
        bool castle = CoopRuntime.InCastle;

        if (lobby != null)
        {
            StateText(lobby, session, castle, out string state, out string hint, out Color color);
            if (lobby.State is LobbyState.Idle or LobbyState.Failed)
                MatchSessionText(runtime, session, ref state, ref hint, ref color);

            bool matchSession = runtime.InMatchSession;
            bool searching = runtime.Matchmaking?.Client.Searching == true;
            bool rejoinSession = runtime.InRejoinSession;
            var offer = rejoinSession || matchSession || searching ? null : runtime.RejoinOffer;
            if (lobby.State is LobbyState.Idle or LobbyState.Failed)
                RejoinText(runtime, session, offer, ref state, ref hint, ref color);
            _state.text = state;
            _state.color = color == Red ? Red : Ink;
            _stateDot.color = color;
            _hint.text = hint;
            _rejoin.Background.gameObject.SetActive(offer != null);
            _host.Background.gameObject.SetActive(offer == null);
            _invite.Background.gameObject.SetActive(offer == null);
            _rejoin.SetOn(offer != null);
            _host.SetOn(lobby.CanHost && lobby.SteamReady && castle && !matchSession && !searching && !rejoinSession);
            _invite.SetOn(lobby.CanInvite);
            _leave.SetOn(lobby.CanLeave || matchSession || rejoinSession);
            DrawMatch(runtime);
        }
        else
        {
            // the launcher's window test (CoopWindowTest): a UDP session without a Steam lobby; English test text
            _state.text = live ? (session.IsHost ? "Window test: host" : "Window test: client") : "Window test: no session";
            _stateDot.color = live ? Green : Dim;
            _hint.text = "A launcher session (UDP), no Steam lobby.";
            if (runtime.Matchmaking != null)
                DrawMatch(runtime); // the launcher's matchmaking test: a local server
        }
        if (_message.text.Length > 0 && Time.unscaledTime > _messageUntil)
            _message.text = "";

        var notes = live ? LiveNotes() : null;
        DrawHealth(session, notes);
        DrawBalance(session, notes);
        var least = new HashSet<int>();
        if (live && notes != null)
        {
            var slots = new List<int>();
            foreach (var player in session.Roster)
                slots.Add(player.Slot);
            least.UnionWith(notes.Notes.LeastProgress(slots, session.LocalSlot));
        }
        int shown = 0;
        bool blockList = DrawBlockList();
        if (live && !blockList)
            foreach (var player in session.Roster)
            {
                if (shown >= _rows.Length)
                    break;
                FillRow(_rows[shown++], session, player, notes, least.Contains(player.Slot));
            }
        for (int i = shown; i < _rows.Length; i++)
        {
            _rows[i].Slot = -1;
            _rows[i].Root.SetActive(false);
        }
        if (blockList)
            return;
        int max = session?.Options.MaxPlayers ?? lobby.MaxPlayers;
        _playersTitle.text = live ? $"{Loc.T("Players")}  <color=#9C97C4>{shown} / {max}</color>" : Loc.T("Players");
        _empty.text = shown > 0 ? "" : Loc.T("Nobody here yet. Host a game and invite a friend, or accept a friend's Steam invite.");
    }

    private void FillRow(PlayerRow row, CoopSession session, RosterEntry player, CoopPlayerNotes notes, bool leastProgress)
    {
        row.Root.SetActive(true);
        row.Slot = player.Slot;
        var color = TeammateTags.ColorOf(player.Slot);
        row.Dot.color = color;
        row.Name.color = color;
        row.Dot.gameObject.SetActive(!player.IsHost);
        row.Crown.gameObject.SetActive(player.IsHost);
        if (row.Name.text != player.Name)
            row.Name.text = player.Name;
        bool me = player.Slot == session.LocalSlot;

        // The second line: host, you, least progress (Umut 2026-11-23: "the person with the least amount of progress
        // (Dark mirror unlocked), cause he is most likely the one who needs help"), the Dark Mirror progress.
        var parts = new List<string>(4);
        if (player.IsHost)
            parts.Add($"<color=#FFC85A>{Loc.T("host")}</color>");
        if (me)
            parts.Add(Loc.T("you"));
        if (leastProgress)
            parts.Add($"<color=#F2A93B>{Loc.T("least progress")}</color>");
        var note = notes?.Notes.NoteOf(player.Slot, session.LocalSlot);
        if (note is { } known && known.ClearedLevel != PlayerNote.UnknownProgress)
            parts.Add(known.ClearedLevel < 0 ? Loc.T("no Dark Mirror level cleared") : Loc.F("Dark Mirror {0} cleared", known.ClearedLevel));
        bool kick = session.IsHost && !me && session.State == SessionState.Active;
        float roleEnd = LayoutSocial(row, session, player, me, kick, parts);
        var role = row.Role.rectTransform;
        role.sizeDelta = new Vector2(Mathf.Max(200, roleEnd - 46), role.sizeDelta.y);
        if (parts.Count == 0)
            parts.Add(Loc.T("player"));
        row.Role.text = string.Join(" · ", parts);

        // What the player says about the host's enemy health (the host sets it: nothing to say).
        var request = notes == null || player.IsHost ? HealthRequest.None : notes.Notes.RequestOf(player.Slot, session.LocalSlot);
        bool ok = notes != null && !player.IsHost && notes.Notes.IsOk(player.Slot, session.LocalSlot);
        row.Vote.text = ok ? Loc.T("OK with it")
            : request == HealthRequest.More ? "↑ " + Loc.T("wants more")
            : request == HealthRequest.Less ? "↓ " + Loc.T("wants less") : "";
        row.Vote.color = ok ? Green : request == HealthRequest.More ? Amber : SkyBlue;

        // Ping: a client talks to the host only, the host to everyone.
        if (me)
        {
            row.Ping.text = "";
        }
        else if (!session.IsHost && !player.IsHost)
        {
            row.Ping.text = "-";
            row.Ping.color = Dim;
        }
        else
        {
            double ping = session.PingMs(player.Slot), silence = session.SilenceSeconds(player.Slot);
            if (silence >= 1.5)
            {
                row.Ping.text = Loc.F("no signal for {0} s", Mathf.FloorToInt((float)silence));
                row.Ping.color = Red;
            }
            else if (ping < 0)
            {
                row.Ping.text = "...";
                row.Ping.color = Amber;
            }
            else
            {
                row.Ping.text = ping.ToString("0", CultureInfo.InvariantCulture) + " ms";
                row.Ping.color = ping < GoodMs ? Green : ping < OkMs ? Amber : Red;
            }
        }
        row.Kick.Background.gameObject.SetActive(kick);
        if (kick)
            row.Kick.SetOn(true);
    }

    /// <summary>This game's notes while its session runs (null outside a co-op game).</summary>
    private static CoopPlayerNotes LiveNotes()
    {
        var session = CoopRuntime.Instance?.Session;
        var notes = CoopPlayerNotes.Current;
        return session != null && session.State != SessionState.Ended && notes != null && notes.Session == session ? notes : null;
    }

    /// <summary>The enemy health strip: in a game the host's numbers for the party's size; outside one the numbers
    /// this game would host with. The host (or a game outside a session) changes the setting with the arrows; a client
    /// asks with them, and says OK.</summary>
    private void DrawHealth(CoopSession session, CoopPlayerNotes notes)
    {
        bool asking = notes != null && !session.IsHost;
        int players = notes != null ? Mathf.Clamp(session.Roster.Count, 2, Protocol.MaxPlayers) : 2;
        BalanceSettings table = notes != null ? CoopHostRules.Current?.Balance : null;
        if (table == null)
        {
            // what this game hosts with: one value for the whole group (Umut 2026-11-28), or x per player while auto
            _ownBalance.SetUniform(OwnAuto ? BalanceSettings.AutoValue(players) : Plugin.CoopEnemyHealth?.Value ?? BalanceSettings.DefaultTwoPlayers);
            table = _ownBalance;
        }
        bool showAuto = (notes == null || session.IsHost) && OwnAuto;
        _healthTitle.text = $"{Loc.T("Enemy health")}   <color=#FFC85A>" + Times(table.Get(players, EnemyCategory.Normal)) + "</color>"
                            + (showAuto ? "   <color=#A89F94>" + Loc.T("(follows the party size)") + "</color>" : "");

        if (notes == null)
            _healthHint.text = Loc.T("When you host: the arrows set it for everyone in your game.");
        else if (session.IsHost)
        {
            int others = 0, ok = 0;
            foreach (var player in session.Roster)
                if (player.Slot != session.LocalSlot)
                {
                    others++;
                    if (notes.Notes.IsOk(player.Slot, session.LocalSlot))
                        ok++;
                }
            _healthHint.text = Loc.T("You host: the arrows change it for everyone, also during a run.") +
                               (others > 0 ? "  " + Loc.F("OK: {0} of {1}", ok, others) : "");
        }
        else
            _healthHint.text = Loc.T("Set by the host. The arrows ask for more or less; OK says it suits you.");

        _healthOk.Background.gameObject.SetActive(asking);
        if (asking)
        {
            var own = notes.Notes.Own;
            Toggle(_healthUp, own.Request == HealthRequest.More);
            Toggle(_healthDown, own.Request == HealthRequest.Less);
            Toggle(_healthOk, own.Ok);
        }
        else
        {
            float value = table.Value;
            Toggle(_healthUp, value < BalanceSettings.MaxTwoPlayers - 0.001f, dimOff: true);
            Toggle(_healthDown, value > BalanceSettings.MinTwoPlayers + 0.001f, dimOff: true);
        }
    }

    /// <summary>A chip that is on (its colour) or off: off looks clickable (a request not made yet), or dim when the
    /// arrow can't go further.</summary>
    private static void Toggle(UiKit.Chip chip, bool on, bool dimOff = false)
    {
        if (on)
            chip.SetOn(true);
        else if (dimOff)
            chip.SetOn(false);
        else
            chip.SetColor(PanelEdge, Ink);
    }

    private static string Times(float value) => "x" + value.ToString("0.0#", CultureInfo.InvariantCulture);

    private void OnHealthArrow(int direction)
    {
        var notes = LiveNotes();
        if (notes != null && !notes.Session.IsHost)
        {
            notes.Ask(direction > 0 ? HealthRequest.More : HealthRequest.Less);
            _nextDraw = 0f;
            return;
        }
        // The host, or a game outside a session: the setting itself (in a game it counts at once for everyone).
        var entry = Plugin.CoopEnemyHealth;
        if (entry == null)
            return;
        if (OwnAuto)
        {
            // the first press leaves "follows the party size": from the value it had (x per player)
            int players = notes != null ? Mathf.Clamp(notes.Session.Roster.Count, 2, Protocol.MaxPlayers) : 2;
            entry.Value = BalanceSettings.StepTwoPlayers(BalanceSettings.AutoValue(players), direction);
            if (Plugin.CoopEnemyHealthAuto != null)
                Plugin.CoopEnemyHealthAuto.Value = false;
            _nextDraw = 0f;
            return;
        }
        float next = BalanceSettings.StepTwoPlayers(entry.Value, direction);
        if (System.Math.Abs(next - entry.Value) < 0.001f)
            return;
        entry.Value = next;
        _nextDraw = 0f;
    }

    private static bool OwnAuto => Plugin.CoopEnemyHealthAuto?.Value != false;

    /// <summary>The balance strip: this run's mode (blind: "?"), what it does; the next run's when the host changed it.
    /// The host (or a game outside a session: what it would host with) changes Coop/BalanceMode with the arrows.</summary>
    private void DrawBalance(CoopSession session, CoopPlayerNotes notes)
    {
        bool inGame = notes != null;
        string choice = Coop.Rules.BalanceModes.Choice(Plugin.CoopBalanceMode?.Value);
        var rules = inGame ? CoopHostRules.Current : null;
        string shown;
        string hint;
        if (rules != null && rules.Balance.Blind)
        {
            shown = Loc.T("Random") + " (?)";
            hint = Loc.T("Random: nobody sees the mode until the run's survey.");
        }
        else
        {
            string id = rules != null ? rules.Balance.Mode : choice;
            var mode = Coop.Rules.BalanceModes.Find(id);
            shown = id == Coop.Rules.BalanceModes.Random || (rules == null && choice == Coop.Rules.BalanceModes.Random)
                ? Loc.T("Random") : Loc.T(mode.Name);
            hint = rules == null && choice == Coop.Rules.BalanceModes.Random
                ? Loc.T("Random: nobody sees the mode until the run's survey.") : Loc.T(mode.About);
        }
        bool canChoose = !inGame || session.IsHost;
        if (inGame && session.IsHost && rules != null)
        {
            string run = rules.Balance.Blind ? Coop.Rules.BalanceModes.Random : rules.Balance.Mode;
            if (run != choice)
                hint = Loc.F("Next run: {0}", choice == Coop.Rules.BalanceModes.Random ? Loc.T("Random")
                    : Loc.T(Coop.Rules.BalanceModes.Find(choice).Name)) + "  " + hint;
        }
        else if (inGame && !session.IsHost)
            hint = Loc.T("Set by the host.") + "  " + hint;
        // the real numbers for normal enemies (or the kinds for Big fights), with this group's enemy health
        bool blind = rules != null ? rules.Balance.Blind : choice == Coop.Rules.BalanceModes.Random;
        if (!blind)
        {
            var table = rules != null ? rules.Balance : _ownBalance;
            if (rules == null)
                _ownBalance.Mode = Coop.Rules.BalanceModes.IsMode(choice) ? choice : Coop.Rules.BalanceModes.Flat;
            int players = inGame ? Mathf.Clamp(session.Roster.Count, 2, Protocol.MaxPlayers) : 2;
            var chapter = Singletons.Singleton<Services.Service>.Instance?.levelManager?.currentChapter;
            int chapters = chapter == null ? 6 : Coop.Rules.BalanceModes.ChaptersOf((int)chapter.type);
            float first = table.Get(players, EnemyCategory.Normal, 1, chapters), last = table.Get(players, EnemyCategory.Normal, chapters, chapters);
            if (System.Math.Abs(first - last) > 0.01f)
                hint += "  " + Loc.F("Chapter 1: x{0}, chapter {1}: x{2}", first.ToString("0.##"), chapters, last.ToString("0.##"));
            else if (System.Math.Abs(table.Get(players, EnemyCategory.Boss, 1, chapters) - first) > 0.01f)
                hint += "  " + Loc.F("normal {0} · elites {1} · bosses {2}", Times(first),
                    Times(table.Get(players, EnemyCategory.Elite, 1, chapters)), Times(table.Get(players, EnemyCategory.Boss, 1, chapters)));
        }
        _balanceTitle.text = Loc.T("Balance") + "   <color=#FFC85A>" + shown + "</color>";
        _balanceHint.text = hint;
        _balanceLeft.Background.gameObject.SetActive(canChoose);
        _balanceRight.Background.gameObject.SetActive(canChoose);
    }

    private void OnBalanceArrow(int direction)
    {
        var notes = LiveNotes();
        if (notes != null && !notes.Session.IsHost)
            return;
        var entry = Plugin.CoopBalanceMode;
        if (entry == null)
            return;
        entry.Value = Coop.Rules.BalanceModes.Step(entry.Value, direction);
        _nextDraw = 0f;
    }

    private void OnHealthOk()
    {
        var notes = LiveNotes();
        if (notes == null || notes.Session.IsHost)
            return;
        notes.ToggleOk();
        _nextDraw = 0f;
    }

    /// <summary>The state line, the hint under it and the dot's colour.</summary>
    private static void StateText(SteamLobby lobby, CoopSession session, bool castle, out string state, out string hint, out Color color)
    {
        hint = "";
        color = Dim;
        switch (lobby.State)
        {
            case LobbyState.Creating:
                state = Loc.T("Making a Steam lobby...");
                color = Amber;
                break;
            case LobbyState.Hosting:
                state = Loc.T("You host a co-op game.");
                hint = !castle ? Loc.T("New players can join when you are back in the castle.")
                    : lobby.FriendsCanJoin ? Loc.T("Invite friends, or they join from their Steam friends list (Join game).")
                    : Loc.T("Only friends you invite can join.");
                color = Green;
                break;
            case LobbyState.WaitingForCastle:
                state = Loc.T("Joining a friend's game...");
                hint = !lobby.SteamReady ? Loc.T("Waiting for Steam.") : Loc.T("You join once you are in the castle.");
                color = Amber;
                break;
            case LobbyState.Joining:
                state = Loc.T("Joining a friend's game...");
                color = Amber;
                break;
            case LobbyState.InLobby:
                string name = session?.PlayerAt(0)?.Name;
                if (string.IsNullOrEmpty(name))
                    name = lobby.HostName;
                if (session is { State: SessionState.Active })
                {
                    state = Loc.F("In {0}'s game.", name);
                    color = Green;
                }
                else
                {
                    state = string.IsNullOrEmpty(name) ? Loc.T("Connecting to the host...") : Loc.F("Connecting to {0}...", name);
                    hint = Loc.T("Steam finds a route between the two games: this takes a few seconds.");
                    color = Amber;
                }
                break;
            case LobbyState.Failed:
                state = ProblemText(lobby);
                hint = !lobby.SteamReady ? "" : castle ? Loc.T("Host a game, or accept a friend's Steam invite.")
                    : Loc.T("Hosting and joining work in the castle.");
                color = Red;
                break;
            default:
                if (!lobby.SteamReady)
                {
                    state = NoSteamText();
                    color = Red;
                }
                else
                {
                    state = Loc.T("Not in a co-op game.");
                    hint = castle ? Loc.T("Host a game, or accept a friend's Steam invite.") : Loc.T("Hosting and joining work in the castle.");
                }
                break;
        }
    }

    /// <summary>A matchmaking session has no Steam lobby: its state line (connecting, playing, why it ended).</summary>
    private static void MatchSessionText(CoopRuntime runtime, CoopSession session, ref string state, ref string hint, ref Color color)
    {
        if (runtime.InMatchSession)
        {
            string partner = runtime.Matchmaking?.PartnerName ?? "";
            if (session is { State: SessionState.Active })
            {
                state = Loc.F("In a co-op game with {0}.", partner);
                hint = "";
                color = Green;
            }
            else
            {
                state = Loc.F("Match found! Connecting to {0}...", partner);
                hint = Loc.T("Steam finds a route between the two games: this takes a few seconds.");
                color = Amber;
            }
        }
        else if (runtime.LastMatchEnd is { } end && runtime.Lobby?.State == LobbyState.Idle)
        {
            state = LeaveText(end.why, end.rejection, end.hostVersion);
            color = end.why == LeaveReason.LocalLeave ? Dim : Red;
            if (end.why == LeaveReason.LocalLeave)
                state = Loc.T("Not in a co-op game.");
        }
    }

    /// <summary>U3: a rejoin's state line (connecting, playing, why it ended) and the offer's hint.</summary>
    private static void RejoinText(CoopRuntime runtime, CoopSession session, RunRejoin.Place offer, ref string state, ref string hint, ref Color color)
    {
        string host = session?.PlayerAt(0)?.Name;
        if (string.IsNullOrEmpty(host))
            host = offer?.HostName is { Length: > 0 } remembered ? remembered : runtime.LastRejoinHost;
        var end = runtime.LastRejoinEnd;
        if (runtime.InRejoinSession)
        {
            if (session is { State: SessionState.Active })
            {
                state = Loc.F("In {0}'s game.", host);
                hint = "";
                color = Green;
            }
            else
            {
                state = Loc.F("Rejoining {0}'s run...", host);
                hint = Loc.T("Steam finds a route between the two games: this takes a few seconds.");
                color = Amber;
            }
        }
        else if (offer != null)
        {
            hint = Loc.F("{0}'s run is still going: Rejoin the run takes you back into it.", host);
            if (end is { } failed && failed.why != LeaveReason.LocalLeave)
            {
                state = LeaveText(failed.why, failed.rejection, failed.hostVersion); // the last try (a new one may work)
                color = Red;
            }
        }
        else if (end is { } over && runtime.Lobby?.State == LobbyState.Idle && !runtime.InMatchSession)
        {
            if (runtime.RejoinRunWasOver)
            {
                state = Loc.F("{0}'s run is over: your game plays on alone.", host);
                color = Amber;
            }
            else if (over.rejection == RejectReason.NotAccepting)
            {
                state = Loc.F("{0} did not take you back: their run is over or yours is another one.", host);
                color = Red;
            }
            else if (over.why != LeaveReason.LocalLeave)
            {
                state = LeaveText(over.why, over.rejection, over.hostVersion);
                color = Red;
            }
        }
    }

    private static string NoSteamText() => Loc.T("Steam is not running: co-op needs Skul started from Steam.");

    /// <summary>Why the last try failed, for the player.</summary>
    internal static string ProblemText(SteamLobby lobby)
    {
        string detail = lobby.Detail;
        switch (lobby.Problem)
        {
            case LobbyProblem.NoSteam: return NoSteamText();
            case LobbyProblem.NotInCastle: return Loc.T("Hosting and joining work in the castle only.");
            case LobbyProblem.CreateFailed: return Loc.F("Steam could not make a lobby ({0}). Try again in a moment.", detail);
            case LobbyProblem.LobbyGone: return Loc.T("That game is not open any more.");
            case LobbyProblem.LobbyFull: return Loc.T("That game is full.");
            case LobbyProblem.JoinFailed: return Loc.F("Steam could not join that game ({0}).", detail);
            case LobbyProblem.VersionMismatch: return VersionText(detail);
            case LobbyProblem.StartFailed: return Loc.F("Co-op could not start: {0}", detail);
            case LobbyProblem.SessionEnded: return LeaveText(lobby.EndReason, lobby.Rejection, detail);
            default: return Loc.T("Something went wrong.");
        }
    }

    private static string VersionText(string theirs) => theirs.Length > 0
        ? Loc.F("The host plays SkulInsight {0}, you have {1}: both need the same version.", theirs, MyPluginInfo.PLUGIN_VERSION)
        : Loc.T("The host plays another SkulInsight version: both need the same version.");

    private static string LeaveText(LeaveReason why, RejectReason rejection, string detail) => why switch
    {
        LeaveReason.Timeout => Loc.T("The connection timed out: nothing came from the other game for 10 seconds."),
        LeaveReason.ConnectionLost => Loc.T("The connection was lost (or Steam found no route to the other game)."),
        LeaveReason.ProtocolError => Loc.T("The games could not understand each other (a protocol error)."),
        LeaveReason.Kicked => Loc.T("The host removed you from the game."),
        LeaveReason.HostLeft => Loc.T("The host ended the game."),
        LeaveReason.Rejected => RejectText(rejection, detail),
        _ => Loc.T("The co-op game ended."),
    };

    /// <summary>The texts of the session's reject reasons (RejectReason).</summary>
    internal static string RejectText(RejectReason rejection, string hostVersion) => rejection switch
    {
        RejectReason.VersionMismatch => VersionText(hostVersion ?? ""),
        RejectReason.ModListMismatch => Loc.T("Your mods are not the same as the host's: both need the same mods in the same versions (see Mods)."),
        RejectReason.Full => Loc.T("That game is full."),
        RejectReason.Kicked => Loc.T("The host removed you from the game."),
        RejectReason.HostLeaving => Loc.T("The host ended the game."),
        RejectReason.NotAccepting => Loc.T("The host is in a run: join when they are back in the castle."),
        RejectReason.DuplicatePlayer => Loc.T("You are in that game already."),
        _ => Loc.T("The host did not let you in."),
    };

    // ---------------------------------------------------------------- helpers

    private static TextMeshProUGUI Text(Transform parent, string text, float size, Color color,
        TextAlignmentOptions alignment = TextAlignmentOptions.TopLeft) => UiKit.Text("Text", parent, text, size, alignment, color);

    private static void NoWrap(TextMeshProUGUI label)
    {
        label.enableWordWrapping = false;
        label.overflowMode = TextOverflowModes.Ellipsis;
    }

    private static void Outline(Image image, Color color, float distance)
    {
        var outline = image.gameObject.AddComponent<Outline>();
        outline.effectColor = color;
        outline.effectDistance = new Vector2(distance, -distance);
    }

    private void OnDestroy()
    {
        if (_canvas != null)
            Destroy(_canvas.gameObject);
        if (_instance == this)
            _instance = null;
    }
}
