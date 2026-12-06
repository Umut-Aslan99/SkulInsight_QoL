using System;
using System.Collections.Generic;
using System.Linq;
using Characters;
using Characters.Gear.Synergy.Inscriptions;
using DamageInsight.Coop;
using DamageInsight.Describe;
using DamageInsight.Lang;
using DamageInsight.UI;
using UnityEngine;

namespace DamageInsight.Codex;

/// <summary>
/// The teammates' builds on the You page (COOP_LOG 80 o; a streamer's wish via Umut 2026-12-06: "see the other players
/// builds as well ... switch through or compare builds with others, watch their stats and items"). In a co-op session
/// a row of chips above the build names everyone: "You" and each teammate in their colour. A teammate's page shows
/// their skulls (held / swap), quintessence and items from their Loadout, their dark abilities, inscriptions and
/// stats from their TeammateBuild (sent every 2 s when it changed); their stats sheet shows this player's own value
/// beside each line to compare. A teammate on an older version shows gear only.
/// </summary>
public sealed partial class CodexWindow
{
    private int _youWho = -1; // -1: this player; else the teammate's slot
    private readonly List<(int Slot, UiKit.Chip Chip)> _whoChips = new();
    private string _whoKey = "";

    private static List<(int Slot, string Name, Loadout Loadout, TeammateBuild Build)> Mates() =>
        CoopRuntime.Instance?.TeammateBuilds() ?? new List<(int, string, Loadout, TeammateBuild)>();

    private void ForgetWhoChips()
    {
        _whoChips.Clear();
        _whoKey = "";
    }

    /// <summary>The chips for the party as it is (made again when someone joins or leaves).</summary>
    private void SyncWhoChips(List<(int Slot, string Name, Loadout Loadout, TeammateBuild Build)> mates)
    {
        if (_youContent == null)
            return;
        string key = string.Join(",", mates.Select(m => m.Slot + ":" + m.Name));
        if (key != _whoKey)
        {
            foreach (var (_, chip) in _whoChips)
                if (chip?.Background != null)
                    UnityEngine.Object.Destroy(chip.Background.gameObject);
            _whoChips.Clear();
            _whoKey = key;
            if (mates.Count > 0)
            {
                float x = WhoX;
                AddWho(-1, Loc.T("You"), Loc.T("You"), ref x);
                foreach (var mate in mates)
                    AddWho(mate.Slot, $"<color={History.CoopRunPages.Hex(mate.Slot)}>{mate.Name}</color>", mate.Name, ref x); // the chip's font has no square
            }
        }
        if (_youWho >= 0 && mates.All(m => m.Slot != _youWho))
            _youWho = -1;
        foreach (var (slot, chip) in _whoChips)
            chip.SetOn(slot == _youWho);
    }

    // On the "Skulls" heading's line, right of the word (the You tabs sit above: a first try at y 44 hid the chips
    // behind them, bot picture 2026-12-06 17:20).
    private const float WhoX = 200f, WhoY = 78f;

    private void AddWho(int slot, string label, string plain, ref float x)
    {
        float width = UiKit.ChipWidth(plain) + 24;
        if (x + width > PageWidth - 32)
            return; // a long party: the names that fit
        var chip = new UiKit.Chip(_youContent, label, x, WhoY, width, () =>
        {
            _youWho = slot;
            _listDirty = true;
            _nextRefresh = 0f;
            _textShownFor = null;
            RefreshSections();
        });
        _whoChips.Add((slot, chip));
        x += width + 8;
    }

    /// <summary>Tests (CoopCodexTest): the You page with a teammate's build (or this player's, -1), one entry picked.</summary>
    internal static bool TestShowBuild(int who, string id)
    {
        if (Instance == null)
            return false;
        var w = Instance;
        if (!IsOpen)
            w.SetOpen(true);
        w._nav.Go(new CodexNavigation.Place(CodexSection.You, CodexCategory.YouBuild, id));
        w.OnNavigated();
        w._youWho = who;
        w._listDirty = true;
        w._nextRefresh = 0f;
        w._textShownFor = null;
        w.RefreshSections();
        return who < 0 || Mates().Any(m => m.Slot == who);
    }

    private static CodexEntry GearByName(Characters.Gear.Gear.Type type, string name) =>
        string.IsNullOrEmpty(name) ? null : CodexPages.Entry(CodexCatalog.GearId(type, name));

    /// <summary>A teammate's left page; false when the chosen teammate isn't known (any more).</summary>
    private bool DrawMateList(List<(int Slot, string Name, Loadout Loadout, TeammateBuild Build)> mates)
    {
        var mate = mates.FirstOrDefault(m => m.Slot == _youWho);
        if (mate.Loadout == null)
            return false;
        _youEmpty.gameObject.SetActive(false);
        _youContent.gameObject.SetActive(true);
        var loadout = mate.Loadout;
        for (int i = 0; i < 2; i++)
        {
            string name = loadout.Weapons[i] ?? "";
            var entry = GearByName(Characters.Gear.Gear.Type.Weapon, name);
            SetSlot(_skullSlots[i], entry, name.Length == 0 ? "" :
                $"{NameOf(entry, name)}\n<size=80%><color=#8A7058>{(i == loadout.Current ? Loc.T("Held") : Loc.T("Swap"))}</color></size>");
        }
        var essence = GearByName(Characters.Gear.Gear.Type.Quintessence, loadout.Essence);
        SetSlot(_essenceSlot, essence, string.IsNullOrEmpty(loadout.Essence) ? $"<color=#8A7058>{Loc.T("None")}</color>" : NameOf(essence, loadout.Essence));
        var dark = mate.Build?.Dark ?? new List<string>();
        _darkHeading.gameObject.SetActive(dark.Count > 0);
        for (int i = 0; i < _darkSlots.Length; i++)
        {
            _darkSlots[i].Background.gameObject.SetActive(dark.Count > 0);
            SetSlot(_darkSlots[i], i < dark.Count ? CodexPages.Entry(CodexCatalog.DarkId(dark[i])) : null, "");
        }
        for (int i = 0; i < _itemSlots.Length; i++)
            SetSlot(_itemSlots[i], i < loadout.Items.Length ? GearByName(Characters.Gear.Gear.Type.Item, loadout.Items[i]) : null, "");
        var inscriptions = (mate.Build?.Inscriptions ?? new List<(int Key, int Count, bool Tuned)>())
            .OrderByDescending(x => x.Count).Take(_inscriptionSlots.Count).ToList();
        for (int i = 0; i < _inscriptionSlots.Count; i++)
        {
            var slot = _inscriptionSlots[i];
            bool shown = i < inscriptions.Count;
            slot.Background.gameObject.SetActive(shown);
            if (!shown)
                continue;
            var key = (Inscription.Key)inscriptions[i].Key;
            int count = inscriptions[i].Count;
            slot.Id = "you:insc:" + key;
            slot.Icon.sprite = SafeInscriptionIcon(key);
            slot.Icon.color = slot.Icon.sprite == null ? new Color(0, 0, 0, 0) : Color.white;
            string name = CodexPages.Entry("inscription:" + key)?.Name ?? key.ToString();
            string next = MateStepText(key, count, compact: true);
            slot.Label.text = $"{name}  <b>{count}</b>" + (next.Length > 0 ? $"  <size=80%><color=#8A7058>{next}</color></size>" : "");
            slot.Label.fontSize = 15;
            slot.Background.color = slot.Id == _selectedId ? RowSelected : PageShade;
        }
        _statsSlot.Background.color = _statsSlot.Id == _selectedId ? RowSelected : PageShade;
        return true;
    }

    /// <summary>A teammate's step text: the steps of the inscription (the same on every game) at their count.</summary>
    private static string MateStepText(Inscription.Key key, int count, bool compact)
    {
        var steps = CodexPages.InscriptionOf(key.ToString())?.steps;
        if (steps == null || steps.Count == 0)
            return "";
        int step = 0;
        for (int i = 0; i < steps.Count && count >= steps[i]; i++)
            step = i;
        return StepText(steps, step, count, compact);
    }

    /// <summary>A teammate's right page; false when the chosen teammate isn't known (any more).</summary>
    private bool DrawMateDetail(List<(int Slot, string Name, Loadout Loadout, TeammateBuild Build)> mates, string id)
    {
        var mate = mates.FirstOrDefault(m => m.Slot == _youWho);
        if (mate.Loadout == null)
            return false;
        string whose = Loc.F("{0}'s build", mate.Name);
        var loadout = mate.Loadout;
        var build = mate.Build;
        if (id == "you:stats")
        {
            var held = GearByName(Characters.Gear.Gear.Type.Weapon, loadout.Weapons[Math.Max(0, Math.Min(1, loadout.Current))]);
            if (build == null)
            {
                ShowYou(held == null ? null : IconOf(held), StatsTitle(), whose, $"<color=#8A7058>{Loc.T("Their stats need the newest SkulInsight.")}</color>", id);
                return true;
            }
            var me = Player;
            Func<Stat.Kind, double> you = me != null && me.stat != null ? kind => me.stat.GetFinal(kind) : null;
            var mine = me != null ? GearDescriptions.CurrentStats(ignorePreview: true) : null;
            build.Stats.TryGetValue(TeammateBuild.SkullMin, out float skullMin);
            build.Stats.TryGetValue(TeammateBuild.SkullMax, out float skullMax);
            string sheet = StatsSheet(kind => build.Stats.TryGetValue(kind.index, out float v) ? v : double.NaN, skullMin, skullMax,
                you, mine?.SkullMin ?? 0, mine?.SkullMax ?? 0);
            ShowYou(held == null ? null : IconOf(held), StatsTitle(), whose, sheet, id);
            return true;
        }
        if (id.StartsWith("you:insc:", StringComparison.Ordinal))
        {
            string key = id.Substring("you:insc:".Length);
            var entry = CodexPages.Entry("inscription:" + key);
            if (entry == null || !Enum.TryParse(key, out Inscription.Key k))
            {
                ShowYou(null, "", whose, "", id);
                return true;
            }
            var found = build?.Inscriptions.FirstOrDefault(x => x.Key == (int)k) ?? default;
            var p = CodexTracker.Page(entry.Id);
            string head = $"<b>{Loc.F("Count: {0}", found.Count)}</b>  ·  {MateStepText(k, found.Count, compact: false)}" +
                          (found.Tuned ? $"  ·  <color=#9C3B2A>{Loc.T("Tuned")}</color>" : "") + "\n" + ArsenalLink(entry) + "\n";
            ShowYou(IconOf(entry), entry.Name, whose, head + CodexPages.Text(entry, p, Math.Max(2, CodexTiers.Tier(entry.Category, p, entry.Id))), id);
            return true;
        }
        CodexEntry gear = null;
        if (id.StartsWith("you:skull", StringComparison.Ordinal) && int.TryParse(id.Substring("you:skull".Length), out int s) && s is >= 0 and < 2)
            gear = GearByName(Characters.Gear.Gear.Type.Weapon, loadout.Weapons[s]);
        else if (id == "you:essence")
            gear = GearByName(Characters.Gear.Gear.Type.Quintessence, loadout.Essence);
        else if (id.StartsWith("you:item", StringComparison.Ordinal) && int.TryParse(id.Substring("you:item".Length), out int i) && i >= 0 && i < loadout.Items.Length)
            gear = GearByName(Characters.Gear.Gear.Type.Item, loadout.Items[i]);
        else if (id.StartsWith("you:dark", StringComparison.Ordinal) && int.TryParse(id.Substring("you:dark".Length), out int d) && build != null && d >= 0 && d < build.Dark.Count)
            gear = CodexPages.Entry(CodexCatalog.DarkId(build.Dark[d]));
        if (gear == null)
        {
            ShowYou(null, Loc.T("Empty"), whose, $"<color=#8A7058>{Loc.T("Nothing here yet.")}</color>", id);
            return true;
        }
        var progress = CodexTracker.Page(gear.Id);
        int tier = Math.Max(2, CodexTiers.Tier(gear.Category, progress, gear.Id));
        ShowYou(IconOf(gear), gear.Name, whose + " · " + CategoryName(gear.Category),
            ArsenalLink(gear) + "\n\n" + CodexPages.Text(gear, progress, tier), id);
        return true;
    }
}
