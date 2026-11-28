using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Characters.Controllers;
using DamageInsight.Coop;
using DamageInsight.Coop.Social;
using DamageInsight.Lang;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DamageInsight.UI;

/// <summary>
/// The co-op chat during play (SPECS_0.18.0 S4; Umut 2026-11-28: "easily accessible during a run, while they are
/// playing", not in the Co-op window): a feed of the last lines at the left edge, above the player's HUD (the newest 4,
/// each fading after 8 s; all of the last 8 while typing), and a line to type in that the chat key opens (Coop/ChatKey,
/// Y). Enter sends, Esc or an empty Enter closes. While the line is open the character stands still
/// (PlayerInput.blocked) and the pause menu stays shut (PauseForChatPatch). Lines go to the teammates only
/// (CoopSocial), 60 characters, one per second; muted players' lines never show. The lines are never logged.
/// </summary>
public sealed class CoopChat : MonoBehaviour
{
    private const int Kept = 30, Shown = 4, ShownTyping = 8;
    private const float FadeAfter = 8f, FadeTime = 1.5f, Width = 600f, Left = 24f, Bottom = 300f;

    private static CoopChat _instance;

    private readonly struct Line
    {
        public readonly int Slot;
        public readonly string Name, Text;
        public readonly float At;
        public readonly bool Note;

        public Line(int slot, string name, string text, float at, bool note)
        {
            Slot = slot;
            Name = name;
            Text = text;
            At = at;
            Note = note;
        }
    }

    private readonly List<Line> _lines = new();
    private Canvas _canvas;
    private Image _feedBack, _inputBack;
    private TextMeshProUGUI _feed, _counter;
    private TMP_InputField _input;
    private bool _open;
    private int _openedFrame = -10, _closedFrame = -10;
    private float _nextDraw;
    private string _keyChar = "";

    /// <summary>The chat line is open (the mod's keys stay quiet: TextInput.IsTyping sees the focused field too).</summary>
    public static bool IsOpen => _instance != null && _instance._open;

    /// <summary>The pause key must not open the pause menu: the chat is open, or Esc closed it this frame.</summary>
    internal static bool BlocksPause => _instance != null && (_instance._open || Time.frameCount - _instance._closedFrame <= 1);

    private void Awake() => _instance = this;

    private void OnEnable()
    {
        CoopSocial.ChatHeard += OnHeard;
    }

    private void OnDisable()
    {
        CoopSocial.ChatHeard -= OnHeard;
        if (_open)
            Close();
    }

    private void OnDestroy()
    {
        if (_canvas != null)
            Destroy(_canvas.gameObject);
        if (_instance == this)
            _instance = null;
    }

    private void OnHeard(int slot, string name, string text)
    {
        Add(new Line(slot, name, text, Time.unscaledTime, false));
    }

    private void Add(Line line)
    {
        _lines.Add(line);
        while (_lines.Count > Kept)
            _lines.RemoveAt(0);
        _nextDraw = 0f;
    }

    /// <summary>A line in the feed only this player sees (a heart they got: StickerWheel), also with the chat off.</summary>
    internal static void Notice(string text)
    {
        if (_instance != null && !string.IsNullOrEmpty(text))
            _instance.Note(text);
    }

    /// <summary>A line only this player sees (why a line was not sent).</summary>
    private void Note(string text) => Add(new Line(-1, "", text, Time.unscaledTime, true));

    /// <summary>The window test: lines in every script the mod speaks, from four players (a picture of the feed).</summary>
    internal static void TestLines()
    {
        if (_instance == null)
            return;
        string[] samples =
        {
            "gg! that boss was close", "Noch ein Raum, dann Pause?", "¡Vamos! Ve a la izquierda", "Bora, a porta da direita",
            "Подожди меня у двери", "Czekaj, leczę się", "On y va ? Je suis prêt", "좋아, 다음 방으로 가자", "待って、回復する",
            "等一下，我在捡东西", "這個頭骨很強！",
        };
        string[] names = { "Umut", "Kerkopi", "ratvibing", "UBDuck" };
        for (int i = 0; i < samples.Length; i++)
        {
            ChatFonts.Ensure(samples[i]);
            _instance.Add(new Line(i % 4, names[i % 4], SocialRules.CleanChat(samples[i]), Time.unscaledTime, false));
        }
        _instance.Open();
        _instance._input.text = "typing a line: 漢字 한글 кириллица";
    }

    internal static void TestClose()
    {
        if (_instance != null && _instance._open)
            _instance.Close();
    }

    /// <summary>The lines in the feed now (the window test logs the count, never the text).</summary>
    internal static int LineCount => _instance?._lines.Count ?? 0;

    // ---------------------------------------------------------------- building

    private void Build()
    {
        _canvas = UiKit.OverlayCanvas("DamageInsight_CoopChat", 2100);
        _canvas.gameObject.AddComponent<GraphicRaycaster>();
        var root = UiKit.Rect("Chat", _canvas.transform);
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(0f, 0f);
        root.anchoredPosition = new Vector2(Left, Bottom);
        root.sizeDelta = new Vector2(Width, 300);

        _feedBack = UiKit.Image("Feed", root, new Color(0f, 0f, 0f, 0.45f));
        var back = _feedBack.rectTransform;
        back.anchorMin = back.anchorMax = back.pivot = new Vector2(0f, 0f);
        back.anchoredPosition = new Vector2(0, 46);
        back.sizeDelta = new Vector2(Width, 40);
        _feedBack.raycastTarget = false;
        _feed = UiKit.Text("Lines", back, "", 19, TextAlignmentOptions.BottomLeft, Color.white);
        _feed.rectTransform.Fill(8);
        _feed.enableWordWrapping = true;
        _feed.raycastTarget = false;

        _inputBack = UiKit.Image("Input", root, new Color32(0x14, 0x11, 0x27, 0xE6));
        var ib = _inputBack.rectTransform;
        ib.anchorMin = ib.anchorMax = ib.pivot = new Vector2(0f, 0f);
        ib.anchoredPosition = Vector2.zero;
        ib.sizeDelta = new Vector2(Width, 40);
        var outline = _inputBack.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color32(0x5A, 0x50, 0xC8, 0xFF);
        outline.effectDistance = new Vector2(1.5f, -1.5f);
        var area = UiKit.Rect("Text Area", ib).Fill(8);
        area.offsetMax = new Vector2(-70, -4);
        area.gameObject.AddComponent<RectMask2D>();
        var text = UiKit.Text("Text", area, "", 19, TextAlignmentOptions.MidlineLeft, Color.white);
        text.rectTransform.Fill();
        text.enableWordWrapping = false;
        text.richText = false;
        var placeholder = UiKit.Text("Placeholder", area, Loc.T("Say something to your team (Enter sends, Esc closes)"), 17,
            TextAlignmentOptions.MidlineLeft, new Color32(0x9C, 0x97, 0xC4, 0xFF));
        placeholder.rectTransform.Fill();
        placeholder.enableWordWrapping = false;
        placeholder.overflowMode = TextOverflowModes.Ellipsis;
        _input = _inputBack.gameObject.AddComponent<TMP_InputField>();
        _input.textViewport = area;
        _input.textComponent = text;
        _input.placeholder = placeholder;
        _input.fontAsset = text.font;
        _input.pointSize = 19;
        _input.richText = false;
        _input.characterLimit = SocialRules.MaxChatChars;
        _input.lineType = TMP_InputField.LineType.SingleLine;
        _input.restoreOriginalTextOnEscape = false;
        _input.onFocusSelectAll = false;
        _input.navigation = new Navigation { mode = Navigation.Mode.None };
        _input.caretColor = Color.white;
        _input.selectionColor = new Color(0.35f, 0.3f, 0.8f, 0.5f);
        _input.onValueChanged.AddListener(v =>
        {
            ChatFonts.Ensure(v);
            _nextDraw = 0f;
        });
        _counter = UiKit.Text("Count", ib, "", 14, TextAlignmentOptions.MidlineRight, new Color32(0x9C, 0x97, 0xC4, 0xFF));
        _counter.rectTransform.Fill(8);
        _counter.raycastTarget = false;
        _inputBack.gameObject.SetActive(false);
    }

    // ---------------------------------------------------------------- open / close

    private static bool CanChat => CoopSocial.Current != null && Plugin.CoopChat?.Value != false;

    private void Open()
    {
        if (_canvas == null)
            Build();
        ModEventSystem.Ensure();
        _open = true;
        _openedFrame = Time.frameCount;
        _inputBack.gameObject.SetActive(true);
        _input.text = "";
        EventSystem.current?.SetSelectedGameObject(_input.gameObject);
        _input.ActivateInputField();
        PlayerInput.blocked.Attach(this);
        ChatFonts.EnsureAll();
        _nextDraw = 0f;
    }

    private void Close()
    {
        _open = false;
        _closedFrame = Time.frameCount;
        PlayerInput.blocked.Detach(this);
        if (_input != null)
        {
            _input.DeactivateInputField();
            _inputBack.gameObject.SetActive(false);
        }
        if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == _input?.gameObject)
            EventSystem.current.SetSelectedGameObject(null);
        _nextDraw = 0f;
    }

    private void Send()
    {
        var social = CoopSocial.Current;
        string text = _input.text;
        if (social == null || string.IsNullOrWhiteSpace(text))
        {
            Close();
            return;
        }
        string why = social.SendChat(text);
        if (!string.IsNullOrEmpty(why))
        {
            Note(why); // kept open with the text: send again in a moment
            _input.ActivateInputField();
            return;
        }
        Close();
    }

    // ---------------------------------------------------------------- every frame

    private void Update()
    {
        Patches.Guard.Run("Co-op chat", () =>
        {
            if (!CanChat)
            {
                if (_open)
                    Close();
                if (_lines.Count > 0 && CoopSocial.Current == null)
                    _lines.Clear(); // a new game starts with an empty feed
                if (_canvas != null && _canvas.gameObject.activeSelf)
                    _canvas.gameObject.SetActive(false);
                return;
            }
            if (_canvas == null)
                Build();
            if (!_canvas.gameObject.activeSelf)
                _canvas.gameObject.SetActive(true);
            if (_open)
                WhileOpen();
            else
            {
                var key = Plugin.CoopChatKey?.Value ?? default;
                if (key.MainKey != KeyCode.None && key.IsDown() && !TextInput.IsTyping() && !SettingsPage.IsOpen &&
                    !CoopWindow.IsOpen && !Codex.CodexWindow.IsOpen && !StickerWheel.IsOpen)
                {
                    _keyChar = KeyChar(key.MainKey);
                    Open();
                }
            }
            if (Time.unscaledTime >= _nextDraw)
            {
                _nextDraw = Time.unscaledTime + 0.1f;
                Draw();
            }
        });
    }

    private void WhileOpen()
    {
        // the key that opened the line may have typed its letter into it in the first frames
        if (Time.frameCount - _openedFrame <= 2 && _keyChar.Length > 0 && string.Equals(_input.text, _keyChar, System.StringComparison.OrdinalIgnoreCase))
            _input.text = "";
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            Close();
            return;
        }
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
        {
            Send();
            return;
        }
        if (!_input.isFocused && Time.frameCount - _openedFrame > 2)
            _input.ActivateInputField(); // a click elsewhere must not leave the character frozen with no line to type in
    }

    private static string KeyChar(KeyCode key) =>
        key is >= KeyCode.A and <= KeyCode.Z ? ((char)('a' + (key - KeyCode.A))).ToString() : "";

    private void Draw()
    {
        float now = Time.unscaledTime;
        int max = _open ? ShownTyping : Shown;
        var sb = new StringBuilder();
        float strongest = 0f;
        int first = Mathf.Max(0, _lines.Count - max);
        for (int i = first; i < _lines.Count; i++)
        {
            var line = _lines[i];
            float age = now - line.At;
            float alpha = _open ? 1f : Mathf.Clamp01(1f - (age - FadeAfter) / FadeTime);
            if (alpha <= 0.01f)
                continue;
            strongest = Mathf.Max(strongest, alpha);
            if (sb.Length > 0)
                sb.Append('\n');
            sb.Append("<alpha=#").Append(((int)(alpha * 255)).ToString("X2", CultureInfo.InvariantCulture)).Append('>');
            if (line.Note)
                sb.Append("<color=#F2A93B>").Append(SocialRules.NoTags(line.Text)).Append("</color>");
            else
            {
                var color = (Color32)TeammateTags.ColorOf(line.Slot);
                sb.Append("<color=#").Append(color.r.ToString("X2")).Append(color.g.ToString("X2")).Append(color.b.ToString("X2")).Append('>')
                    .Append(SocialRules.NoTags(line.Name)).Append("</color>: ").Append(SocialRules.NoTags(line.Text));
            }
        }
        _feed.text = sb.ToString();
        bool any = sb.Length > 0;
        _feedBack.gameObject.SetActive(any);
        if (any)
        {
            // the rendered lines (a long line wraps): GetPreferredValues gave 0 here and the backdrop stayed a sliver
            _feed.ForceMeshUpdate();
            int rows = Mathf.Max(1, _feed.textInfo.lineCount);
            float height = Mathf.Min(rows * 27f + 16f, 300f);
            _feedBack.rectTransform.sizeDelta = new Vector2(Width, height);
            _feedBack.color = new Color(0f, 0f, 0f, 0.6f * strongest);
        }
        if (_open)
            _counter.text = (_input.text?.Length ?? 0).ToString(CultureInfo.InvariantCulture) + " / " + SocialRules.MaxChatChars;
    }
}

/// <summary>
/// Chat lines come in every script (Umut 2026-11-28: "every character must work, Chinese and the others too"): the
/// game's fonts hold only the characters of the player's language, so the system fonts for Chinese, Japanese and Korean
/// are added as fallbacks (FontFallback) once a line needs them, whatever language the game is set to.
/// </summary>
internal static class ChatFonts
{
    private static bool _all;

    /// <summary>The fallback for the scripts this text uses.</summary>
    public static void Ensure(string text)
    {
        if (string.IsNullOrEmpty(text))
            return;
        bool hangul = false, kana = false, han = false;
        foreach (char c in text)
        {
            if (c is >= '가' and <= '힣' || c is >= 'ᄀ' and <= 'ᇿ' || c is >= '㄰' and <= '㆏')
                hangul = true;
            else if (c is >= '぀' and <= 'ヿ')
                kana = true;
            else if (c is >= '一' and <= '鿿' || c is >= '㐀' and <= '䶿' || c is >= '　' and <= '〿' || c is >= '＀' and <= '￯')
                han = true;
        }
        if (hangul)
            FontFallback.For("ko");
        if (kana)
            FontFallback.For("ja");
        if (han)
            FontFallback.For(Loc.Current == "zh-Hant" ? "zh-Hant" : Loc.Current == "ja" ? "ja" : "zh-Hans");
    }

    /// <summary>All three, when the chat line opens (an IME types the characters before the text changes).</summary>
    public static void EnsureAll()
    {
        if (_all)
            return;
        _all = true;
        FontFallback.For("zh-Hans");
        FontFallback.For("ja");
        FontFallback.For("ko");
    }
}
