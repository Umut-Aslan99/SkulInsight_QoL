using System.Collections.Generic;
using System.IO;
using DamageInsight.Coop;
using DamageInsight.Coop.Social;
using UnityEngine;
using UnityEngine.UI;

namespace DamageInsight.UI;

/// <summary>The stickers' pictures: the approved pixel art (tools/art/stickers.py, 32x32, own drawings), embedded in
/// the DLL and shown with point filtering so they stay sharp at x3.</summary>
internal static class StickerArt
{
    private static readonly Dictionary<int, Sprite> Cache = new();

    public static Sprite Get(int sticker)
    {
        if ((uint)sticker >= SocialRules.Stickers.Length)
            return null;
        if (Cache.TryGetValue(sticker, out var sprite) && sprite != null)
            return sprite;
        try
        {
            using var stream = typeof(StickerArt).Assembly.GetManifestResourceStream("DamageInsight.Stickers." + SocialRules.Stickers[sticker] + ".png");
            if (stream == null)
                return null;
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            if (!texture.LoadImage(memory.ToArray()))
                return null;
            texture.filterMode = FilterMode.Point;
            Object.DontDestroyOnLoad(texture);
            sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
            Object.DontDestroyOnLoad(sprite);
            Cache[sticker] = sprite;
            return sprite;
        }
        catch (System.Exception e)
        {
            Plugin.Log.LogWarning("[Coop] stickers: picture " + sticker + " could not be loaded (" + e.Message + ")");
            return null;
        }
    }
}

/// <summary>
/// The sticker wheel (SPECS_0.18.0 S3; Umut 2026-11-28: T): hold the key, a wheel of the 8 stickers opens in the middle
/// of the screen; point the mouse at one (or press 1-8) and let go: the sticker pops above this player's head on every
/// game (CoopSocial, message 54). Let go in the middle: nothing. The character keeps moving while the wheel is open.
/// Also draws every sticker and heart above the heads (<see cref="StickerView"/>).
/// </summary>
public sealed class StickerWheel : MonoBehaviour
{
    private const float Radius = 150f, Cell = 96f, DeadZone = 40f;

    private static StickerWheel _instance;
    public static bool IsOpen => _instance != null && _instance._open;

    private Canvas _canvas;
    private RectTransform _wheel;
    private readonly Image[] _cells = new Image[8];
    private readonly Image[] _icons = new Image[8];
    private bool _open, _axesBroken;
    private Vector2 _start, _virtual;
    private int _picked = -1;
    private readonly StickerView _view = new();

    private void Awake() => _instance = this;

    private void OnEnable()
    {
        CoopSocial.StickerHeard += OnSticker;
        CoopSocial.HeartHeard += OnHeart;
    }

    private void OnDisable()
    {
        CoopSocial.StickerHeard -= OnSticker;
        CoopSocial.HeartHeard -= OnHeart;
    }

    private void OnDestroy()
    {
        if (_canvas != null)
            Destroy(_canvas.gameObject);
        _view.Destroy();
        if (_instance == this)
            _instance = null;
    }

    private void OnSticker(int slot, int sticker) => _view.Show(slot, sticker, false);

    private void OnHeart(int from, int to)
    {
        var session = CoopSocial.Current?.Session;
        if (session == null)
            return;
        _view.Show(to, SocialRules.HeartSticker, true);
        if (to == session.LocalSlot)
        {
            string name = session.PlayerAt(from)?.Name ?? "";
            CoopChat.Notice(Lang.Loc.F("{0} gave you a heart!", name));
        }
    }

    /// <summary>The window test: the wheel open with a sticker picked, for a picture.</summary>
    internal static void TestOpen(int sticker)
    {
        if (_instance == null)
            return;
        _instance.Open();
        _instance._testHold = true; // no key is held in the test: the wheel stays open for the picture
        _instance._picked = sticker;
        _instance.Paint();
    }

    private bool _testHold;

    internal static void TestSend(int sticker)
    {
        if (_instance == null)
            return;
        _instance._testHold = false;
        _instance.Close(send: false);
        CoopSocial.Current?.SendSticker(sticker);
    }

    private void Build()
    {
        _canvas = UiKit.OverlayCanvas("DamageInsight_StickerWheel", 2120);
        _wheel = UiKit.Rect("Wheel", _canvas.transform);
        _wheel.anchorMin = _wheel.anchorMax = _wheel.pivot = new Vector2(0.5f, 0.5f);
        _wheel.sizeDelta = new Vector2(Radius * 2 + Cell, Radius * 2 + Cell);
        var hub = UiKit.Image("Hub", _wheel, new Color(0f, 0f, 0f, 0.35f));
        hub.rectTransform.anchorMin = hub.rectTransform.anchorMax = hub.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        hub.rectTransform.sizeDelta = new Vector2(Radius * 2 + Cell + 20, Radius * 2 + Cell + 20);
        hub.raycastTarget = false;
        for (int i = 0; i < 8; i++)
        {
            float angle = i * 45f * Mathf.Deg2Rad;
            var cell = UiKit.Image("Cell " + i, _wheel, new Color32(0x14, 0x11, 0x27, 0xD8));
            var rt = cell.rectTransform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * Radius;
            rt.sizeDelta = new Vector2(Cell, Cell);
            cell.raycastTarget = false;
            var outline = cell.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color32(0x5A, 0x50, 0xC8, 0xFF);
            outline.effectDistance = new Vector2(2f, -2f);
            var icon = UiKit.Image("Sticker", rt, Color.white, StickerArt.Get(i));
            icon.preserveAspect = true;
            icon.raycastTarget = false;
            icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = icon.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            icon.rectTransform.sizeDelta = new Vector2(Cell - 12, Cell - 12);
            _cells[i] = cell;
            _icons[i] = icon;
        }
        _canvas.gameObject.SetActive(false);
    }

    private static bool CanUse => CoopSocial.Current != null && Plugin.CoopStickers?.Value != false;

    private void Update()
    {
        Patches.Guard.Run("Sticker wheel", () =>
        {
            _view.Tick();
            var key = Plugin.CoopStickerKey?.Value ?? default;
            if (!_open)
            {
                if (CanUse && key.MainKey != KeyCode.None && key.IsDown() && !TextInput.IsTyping() && !CoopChat.IsOpen &&
                    !SettingsPage.IsOpen && !CoopWindow.IsOpen && !Codex.CodexWindow.IsOpen)
                    Open();
                return;
            }
            if (!CanUse)
            {
                Close(send: false);
                return;
            }
            if (_testHold)
                return;
            Point();
            if (key.MainKey == KeyCode.None || !Input.GetKey(key.MainKey))
                Close(send: true);
        });
    }

    private void Open()
    {
        if (_canvas == null)
            Build();
        _open = true;
        _picked = -1;
        _start = Input.mousePosition;
        _virtual = Vector2.zero;
        _canvas.gameObject.SetActive(true);
        Paint();
    }

    private void Close(bool send)
    {
        _open = false;
        if (_canvas != null)
            _canvas.gameObject.SetActive(false);
        if (send && _picked >= 0)
            CoopSocial.Current?.SendSticker(_picked);
        _picked = -1;
    }

    /// <summary>The picked sticker: number keys, else the mouse's way from where it was when the wheel opened (or its
    /// movement, when the game holds the cursor still).</summary>
    private void Point()
    {
        int before = _picked;
        for (int i = 0; i < 8; i++)
            if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i))
                _picked = i;
        Vector2 way = (Vector2)Input.mousePosition - _start;
        if (!_axesBroken)
        {
            try
            {
                _virtual += new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 12f;
            }
            catch (System.ArgumentException)
            {
                _axesBroken = true; // no such axes in this game's input settings
            }
        }
        if (way.sqrMagnitude < _virtual.sqrMagnitude)
            way = _virtual;
        float scale = UiKit.CanvasScale > 0f ? UiKit.CanvasScale : 1f;
        int slot = SocialRules.WheelSlot(way.x / scale, way.y / scale, DeadZone);
        if (slot >= 0)
            _picked = slot;
        if (_picked != before)
        {
            MenuSounds.Play(MenuSounds.Kind.Select);
            Paint();
        }
    }

    private void Paint()
    {
        for (int i = 0; i < 8; i++)
        {
            bool on = i == _picked;
            _cells[i].color = on ? new Color32(0x5A, 0x50, 0xC8, 0xF0) : new Color32(0x14, 0x11, 0x27, 0xD8);
            _cells[i].rectTransform.localScale = Vector3.one * (on ? 1.15f : 1f);
        }
    }
}

/// <summary>Stickers and hearts above the players' heads (own too): pop in, stay 2.5 s, fade out, with a soft sound.
/// One per player at a time; a new one replaces the old.</summary>
internal sealed class StickerView
{
    private const float Stay = 2.5f, Pop = 0.15f, Fade = 0.4f, Size = 96f, Lift = 30f;

    private sealed class Shown
    {
        public Image Image;
        public float At;
    }

    private Canvas _canvas;
    private readonly Dictionary<int, Shown> _shown = new();

    public void Show(int slot, int sticker, bool heart)
    {
        var sprite = StickerArt.Get(sticker);
        if (sprite == null)
            return;
        if (_canvas == null)
            _canvas = UiKit.OverlayCanvas("DamageInsight_Stickers", 45);
        if (!_shown.TryGetValue(slot, out var shown) || shown.Image == null)
        {
            var image = UiKit.Image("Sticker " + slot, _canvas.transform, Color.white);
            image.preserveAspect = true;
            image.raycastTarget = false;
            var rt = image.rectTransform;
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0f);
            rt.sizeDelta = new Vector2(Size, Size);
            shown = new Shown { Image = image };
            _shown[slot] = shown;
        }
        shown.Image.sprite = sprite;
        shown.Image.color = heart ? new Color(1f, 0.75f, 0.78f, 1f) : Color.white; // a heart from a teammate: a pink tint
        shown.At = Time.unscaledTime;
        shown.Image.gameObject.SetActive(true);
        Coop.ReviveSound.Pop();
    }

    public void Tick()
    {
        if (_canvas == null || _shown.Count == 0)
            return;
        float now = Time.unscaledTime;
        foreach (var pair in _shown)
        {
            var shown = pair.Value;
            if (shown.Image == null || !shown.Image.gameObject.activeSelf)
                continue;
            float age = now - shown.At;
            var character = CoopRuntime.Instance?.CharacterOf(pair.Key);
            if (age > Stay)
            {
                shown.Image.gameObject.SetActive(false);
                continue;
            }
            if (character == null || !TeammateTags.Spot(character, out var at, out bool off, out _) || off)
            {
                var hidden = shown.Image.color;
                hidden.a = 0f; // off screen for now: back once the head is on screen again
                shown.Image.color = hidden;
                continue;
            }
            float scale = age < Pop ? Mathf.Lerp(0.3f, 1.2f, age / Pop) : age < Pop * 2 ? Mathf.Lerp(1.2f, 1f, (age - Pop) / Pop) : 1f;
            float alpha = age > Stay - Fade ? Mathf.Clamp01((Stay - age) / Fade) : 1f;
            var rt = shown.Image.rectTransform;
            rt.anchoredPosition = at + new Vector2(0f, TeammateTags.TagHeight + 8f + Lift * Mathf.Clamp01(age / Stay));
            rt.localScale = Vector3.one * scale;
            var color = shown.Image.color;
            color.a = alpha;
            shown.Image.color = color;
        }
    }

    public void Destroy()
    {
        if (_canvas != null)
            Object.Destroy(_canvas.gameObject);
        _canvas = null;
        _shown.Clear();
    }
}
