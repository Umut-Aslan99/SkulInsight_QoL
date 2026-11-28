using System.Globalization;
using DamageInsight.Coop;
using DamageInsight.Coop.Match;
using DamageInsight.Lang;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DamageInsight.UI;

/// <summary>
/// "A queue you don't have to watch" (SPECS_0.18.0 S5): while matchmaking searches and the Co-op window is closed, a
/// small strip at the top of the screen shows the search time and how many look, with a Stop button; also "searching
/// again" while a fallen-through match waits to search by itself. Setting Coop/QueueStrip. The match itself still
/// comes as the MatchFoundBox.
/// </summary>
public sealed class QueueStrip : MonoBehaviour
{
    private const float Width = 640f, Height = 46f;

    private static readonly Color Back = new Color32(0x14, 0x11, 0x27, 0xE8);
    private static readonly Color Amber = new Color32(0xFF, 0xC8, 0x5A, 0xFF);

    private Canvas _canvas;
    private TextMeshProUGUI _text;
    private UiKit.Chip _stop;
    private float _nextDraw;
    private int _language = -1;

    /// <summary>The window test shows the strip for a picture as if searching.</summary>
    internal static bool TestShown;

    private void Build()
    {
        _language = Loc.Version;
        _canvas = UiKit.OverlayCanvas("DamageInsight_QueueStrip", 2140);
        _canvas.gameObject.AddComponent<GraphicRaycaster>();
        var back = UiKit.Image("Strip", _canvas.transform, Back);
        var rt = back.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -10f);
        rt.sizeDelta = new Vector2(Width, Height);
        var outline = back.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color32(0x5A, 0x50, 0xC8, 0xFF);
        outline.effectDistance = new Vector2(1.5f, -1.5f);
        string stop = Loc.T("Stop searching");
        float sw = UiKit.ChipWidth(stop) + 24;
        _stop = new UiKit.Chip(rt, stop, Width - 8 - sw, 6, sw, OnStop, new Color32(0xE5, 0x62, 0x6A, 0xFF));
        _stop.Background.rectTransform.sizeDelta = new Vector2(sw, Height - 12);
        _stop.SetOn(true);
        _text = UiKit.Text("Text", rt, "", 17, TextAlignmentOptions.MidlineLeft, Amber);
        _text.rectTransform.Place(14, 0, Width - 14 - sw - 16, Height);
        _text.enableWordWrapping = false;
        _text.overflowMode = TextOverflowModes.Ellipsis;
        _canvas.gameObject.SetActive(false);
    }

    private static void OnStop()
    {
        CoopRuntime.Instance?.Matchmaking?.Cancel();
        Plugin.Log.LogInfo("[Coop] matchmaking: stopped from the search strip");
    }

    private void Update()
    {
        Patches.Guard.Run("Search strip", () =>
        {
            if (Time.unscaledTime < _nextDraw)
                return;
            _nextDraw = Time.unscaledTime + 0.25f;
            var matchmaking = CoopRuntime.Instance?.Matchmaking;
            var client = matchmaking?.Client;
            bool searching = client != null && client.State is MatchState.Queueing or MatchState.Queued;
            bool again = matchmaking?.RequeueReason != null;
            bool show = Plugin.CoopQueueStrip?.Value != false && !CoopWindow.IsOpen && (searching || again || TestShown);
            if (!show)
            {
                if (_canvas != null && _canvas.gameObject.activeSelf)
                    _canvas.gameObject.SetActive(false);
                return;
            }
            if (_canvas != null && _language != Loc.Version)
            {
                Destroy(_canvas.gameObject);
                _canvas = null;
            }
            if (_canvas == null)
                Build();
            if (!_canvas.gameObject.activeSelf)
            {
                ModEventSystem.Ensure();
                _canvas.gameObject.SetActive(true);
            }
            if (searching || TestShown)
            {
                int s = client?.SearchSeconds ?? 42;
                string time = (s / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
                _text.text = Loc.F("Searching for {0}. Players looking: {1}", time, client?.Last?.Looking ?? 0);
                _stop.Background.gameObject.SetActive(true);
            }
            else
            {
                _text.text = Loc.T("The match fell through. Searching again in a moment...");
                _stop.Background.gameObject.SetActive(true);
            }
        });
    }

    private void OnDestroy()
    {
        if (_canvas != null)
            Destroy(_canvas.gameObject);
    }
}
