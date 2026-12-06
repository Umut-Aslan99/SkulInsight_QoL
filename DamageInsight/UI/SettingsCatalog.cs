using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using BepInEx.Configuration;
using DamageInsight.Codex;
using DamageInsight.Lang;

namespace DamageInsight.UI;

public enum SettingKind
{
    /// <summary>Arrows step through <see cref="SettingItem.Values"/> (on/off, numbers, icons).</summary>
    Choice,
    /// <summary>A key: select the row and press the new key.</summary>
    Key,
    /// <summary>A button that does something (<see cref="SettingItem.Action"/>), e.g. reset.</summary>
    Action,
}

/// <summary>One row of the in-game settings page.</summary>
public sealed class SettingItem
{
    public string Section = "", Label = "", Help = "";
    /// <summary>The config section it belongs to ("Combat Log"; "All settings" for Reset everything): its feature.</summary>
    public string ConfigSection = "";
    /// <summary>Fine-tuning: shown only with "All settings" on (0.16, Umut 2026-10-30: "thin it out by a lot").</summary>
    public bool Advanced;
    public SettingKind Kind;
    public ConfigEntryBase Entry;
    /// <summary>Action rows: what the page does when the button is pressed (see <see cref="SettingsCatalog"/>).</summary>
    public string Action;
    /// <summary>Lists and on/off go round at the ends; numbers stop at their smallest and largest value.</summary>
    public bool Wraps = true;
    /// <summary>The value is an icon spec (see <see cref="IconLibrary"/>); the page shows the icon next to it.</summary>
    public bool ShowsIcon;
    /// <summary>Help made when the row is selected (the save state slot: what it holds); null: <see cref="Help"/>.</summary>
    public Func<string> HelpProvider;
    /// <summary>Action rows: the text on the button (null: the game's "Reset").</summary>
    public string ButtonLabel;
    /// <summary>Choice rows whose values change while playing (save state slots: as many as set); null: the steps.</summary>
    internal Func<List<object>> StepsProvider;

    public string CurrentHelp => HelpProvider?.Invoke() ?? Help;

    internal readonly List<object> Steps = new();
    internal Func<object, string> Formatter = v => Convert.ToString(v, CultureInfo.InvariantCulture);

    public string Format(object value) => value == null ? "" : Formatter(value);

    public string DefaultText => Entry == null ? "" : Format(Entry.DefaultValue);

    /// <summary>
    /// The values the arrows step through: the steps plus the entry's current value, in case a hand-edited
    /// config holds one between them (numbers keep their order).
    /// </summary>
    public List<object> Values()
    {
        var values = StepsProvider != null ? StepsProvider() : new List<object>(Steps);
        object current = Entry?.BoxedValue;
        if (current == null || values.Any(v => Same(v, current)))
            return values;
        if (IsNumber(current))
        {
            double c = Convert.ToDouble(current, CultureInfo.InvariantCulture);
            int at = values.FindIndex(v => IsNumber(v) && Convert.ToDouble(v, CultureInfo.InvariantCulture) > c);
            values.Insert(at < 0 ? values.Count : at, current);
        }
        else
        {
            values.Insert(0, current);
        }
        return values;
    }

    /// <summary>Where <paramref name="value"/> is in <paramref name="values"/> (0 if it isn't).</summary>
    public static int IndexOf(IList<object> values, object value)
    {
        for (int i = 0; i < values.Count; i++)
            if (Same(values[i], value))
                return i;
        return 0;
    }

    internal static bool Same(object a, object b)
    {
        if (IsNumber(a) && IsNumber(b))
            return Math.Abs(Convert.ToDouble(a, CultureInfo.InvariantCulture) - Convert.ToDouble(b, CultureInfo.InvariantCulture)) < 1e-4;
        return Equals(a, b);
    }

    private static bool IsNumber(object v) => v is float or double or int or long;
}

/// <summary>
/// What the in-game settings page shows: every entry of the mod's config file as a row (grouped by section, in a
/// fixed section order), with a short label, the values its arrows step through and the config's own description
/// as help text. Numbers get sensible ranges from <see cref="Specs"/>; the Codex unlock numbers take theirs from
/// <see cref="CodexBalance"/>. New config entries show up by themselves (on/off, keys and enums need nothing).
/// </summary>
public static class SettingsCatalog
{
    /// <summary>Action rows: put the combat log window back to its default place.</summary>
    public const string ResetWindow = "ResetWindow";
    /// <summary>Action rows: every setting back to its default.</summary>
    public const string ResetAll = "ResetAll";
    /// <summary>Action rows: delete everything the Codex gathered at the next game start (Codex/CodexReset).</summary>
    public const string ResetCodex = "ResetCodex";
    /// <summary>Action rows: open the crash reports folder (Crash/CrashReporter).</summary>
    public const string OpenCrashReports = "OpenCrashReports";
    public const string OpenReport = "OpenReport";
    /// <summary>Action rows: the changelog in the game (UI/Changelog, Tythos 2026-11-01).</summary>
    public const string OpenChangelog = "OpenChangelog";
    public const string OpenFeature = "OpenFeature"; // a feature without a main switch on the left: into its settings
    /// <summary>Action rows: save the run into the selected save state slot / load it / delete it.</summary>
    public const string SlotPlay = "SlotPlay", SlotCopy = "SlotCopy", SlotClear = "SlotClear";
    /// <summary>The config section of the save slots.</summary>
    public const string SaveSlotsSection = "Save Slots";
    public const string AllSettings = "All settings";

    // ---------------------------------------------------------------- features (the page's left side, 0.16)

    /// <summary>A feature of the page's left side: its main switch (null: none) and its settings for the right side.</summary>
    public sealed class Feature
    {
        public string Key = "", Title = "", Group = "", Description = "";
        public SettingItem Toggle;
        public readonly List<SettingItem> Items = new();
    }

    /// <summary>The left side's groups (Umut 2026-10-30: what only shows apart from what changes the game) and their
    /// features (config sections), in page order. Sections not named here join General.</summary>
    internal static readonly (string group, string heading, string[] sections)[] Groups =
    {
        ("Gameplay", Loc.N("Gameplay (changes the game)"), new[] { "Rewards", "Restart Room" }),
        ("Insight", Loc.N("Insight"), new[] { "Damage Numbers", "Boss Health Bar", "Descriptions", "Combat Log", "Mini Log", "Cooldown Ticker", "Codex", "Codex balance" }),
        ("Helpers", Loc.N("Helpers"), new[] { "Clear View", "Heal Orbs" }),
        ("Online", Loc.N("Online"), new[] { "Daily" }),
        ("General", Loc.N("General"), new[] { "General", SaveSlotsSection, "Save States", "Mods", "Developer", AllSettings }),
    };

    /// <summary>
    /// What most players change (Umut 2026-10-30: "what is important for the normal user? I would like to thin it out by
    /// a lot"): every feature's switch and the few settings people look for. Everything else (timings, opacities, the icon
    /// of each damage source, the Codex's films and unlock counts, the rewards' numbers, ...) shows with "All settings";
    /// a setting added later starts there too, so the short page stays short. "Section/Key", or "action:" + the action.
    /// </summary>
    internal static readonly HashSet<string> Basic = new()
    {
        "Rewards/Enabled", "Rewards/AchievementRewards", "Rewards/Coins", "Rewards/Quests", "Rewards/InscriptionActivations",
        "Restart Room/Enabled", "Restart Room/Key",
        "Damage Numbers/ShowSourceTag", "Damage Numbers/UseIcons", "Boss Health Bar/ShowNumbers",
        "Descriptions/ShowDamageNumbers", "Descriptions/PreviewPickup", "Combat Log/ToggleKey", "Mini Log/Enabled",
        "Cooldown Ticker/Enabled", "Codex/Enabled", "Codex/ToggleKey", "Codex/AchievementNotice", "Codex/AchievementSound",
        "Clear View/Enabled", "Clear View/LowestOpacity", "Heal Orbs/Look", "Heal Orbs/Reminder",
        "Daily/Enabled",
        "General/Language", "action:" + OpenChangelog, "General/PerformanceOverlay", "action:" + OpenCrashReports, "action:" + OpenReport,
        SaveSlotsSection + "/Slot", "action:" + SlotPlay, "action:" + SlotCopy, "action:" + SlotClear,
        "Mods/Enabled", AllSettings + "/Show", "action:" + ResetAll,
        "Coop/Enabled", "Coop/EnemyHealth", "Coop/TeammateOpacity", "Coop/TeammateOutline", "Coop/TeammateScreenEffects", "Outlines/EnemyShots", "Outlines/OwnShots",
    };

    internal static bool IsBasic(SettingItem item) =>
        Basic.Contains(item.Entry != null ? item.Entry.Definition.Section + "/" + item.Entry.Definition.Key : "action:" + item.Action);

    /// <summary>Sections shown inside another feature (the damage icons belong to the damage numbers).</summary>
    private static readonly Dictionary<string, string> PartOf = new() { ["Damage Icons"] = "Damage Numbers" };

    /// <summary>A feature's main switch: its on/off on the left side.</summary>
    private static readonly Dictionary<string, string> Switches = new()
    {
        ["Rewards"] = "Enabled", ["Restart Room"] = "Enabled", ["Daily"] = "Enabled", ["Clear View"] = "Enabled",
        ["Mini Log"] = "Enabled", ["Codex"] = "Enabled", ["Cooldown Ticker"] = "Enabled", ["Mods"] = "Enabled",
        ["Boss Health Bar"] = "ShowNumbers", ["Damage Numbers"] = "ShowSourceTag", ["Descriptions"] = "ShowDamageNumbers",
        [AllSettings] = "Show",
    };

    /// <summary>What a feature without a main switch is about (shown above its settings).</summary>
    private static readonly Dictionary<string, string> FeatureHelp = new()
    {
        ["General"] = Loc.N("The mod as a whole: its language, What's new, the menu sounds, the run history, crash reports and performance."),
        [SaveSlotsSection] = Loc.N("Several games side by side, each with its own Codex: choose a slot, then play it, copy your game into it or clear it."),
        ["Combat Log"] = Loc.N("A window with every hit: who, what, how much and why (the calculation). Its key opens and closes it."),
        ["Heal Orbs"] = Loc.N("Healing orbs that are easier to see, and a reminder when a cleared room still has some while you are hurt."),
        ["Codex balance"] = Loc.N("How much the Codex needs to see before an entry shows more (kills, wins, picks)."),
        [AllSettings] = Loc.N("Puts every setting of this page back to its default."),
    };

    /// <summary>
    /// The settings grouped into the left side's features, in page order (plain logic, tested). <paramref name="all"/>
    /// false: only what most players change (<see cref="Basic"/>); a feature left with nothing to show goes.
    /// </summary>
    public static List<Feature> Features(IEnumerable<SettingItem> items, bool all = true)
    {
        var byKey = new Dictionary<string, Feature>();
        var order = new List<string>();
        foreach (var item in items)
        {
            if (!all && item.Advanced)
                continue;
            string section = item.ConfigSection.Length > 0 ? item.ConfigSection : item.Section;
            string key = PartOf.TryGetValue(section, out var owner) ? owner : section;
            if (!byKey.TryGetValue(key, out var feature))
            {
                var group = Groups.FirstOrDefault(g => g.sections.Contains(key));
                feature = byKey[key] = new Feature
                {
                    Key = key,
                    Title = key == AllSettings ? Loc.T("All settings") : key == "Codex balance" ? Loc.T("Codex unlocks") : Heading(key),
                    Group = group.group ?? "General",
                    Description = FeatureHelp.TryGetValue(key, out var help) ? Loc.T(help) : "",
                };
                order.Add(key);
            }
            if (feature.Toggle == null && Switches.TryGetValue(key, out var switchKey) && item.Entry?.Definition.Key == switchKey
                && item.Entry.Definition.Section == key)
            {
                feature.Toggle = item;
                feature.Description = item.Help;
                continue;
            }
            feature.Items.Add(item);
        }
        int GroupRank(Feature f) => Array.FindIndex(Groups, g => g.group == f.Group);
        int SectionRank(Feature f)
        {
            int rank = Array.IndexOf(Groups[Math.Max(0, GroupRank(f))].sections, f.Key);
            return rank < 0 ? int.MaxValue : rank;
        }
        return order.Select(k => byKey[k]).Where(f => f.Toggle != null || f.Items.Count > 0)
            .OrderBy(GroupRank).ThenBy(SectionRank).ToList();
    }

    /// <summary>A group's heading on the left side.</summary>
    public static string GroupHeading(string group) =>
        Loc.T(Groups.FirstOrDefault(g => g.group == group).heading ?? Loc.N("General"));

    /// <summary>
    /// What the save slot rows show, set by the game side (SaveSlots.SlotSwitcher); plain values in tests:
    /// how many slots there are, a slot's short value text ("2", "2 (empty)") and its details for the help panel.
    /// </summary>
    public static Func<int> SlotCount = () => 3;
    public static Func<int, string> SlotValue = slot => slot.ToString(CultureInfo.InvariantCulture);
    public static Func<int, string> SlotDetails = _ => "";

    private enum Unit { Plain, Seconds, Percent, Times }

    private sealed class Spec
    {
        public string Label, Help;
        public double Min, Max, Step;
        public Unit Unit;
        public bool Hidden;
    }

    // Config sections in page order, with the heading shown for them. Unknown sections follow in config order.
    private static readonly (string section, string heading)[] Sections =
    {
        // First on the page (Umut 2026-10-25: rewards on by default, "very far at the top ... to be able to be turned off").
        ("Rewards", Loc.N("Rewards")),
        ("Coop", Loc.N("Co-op")), // shown only where co-op is on (ShownWithCoop)
        ("General", Loc.N("General")),
        (SaveSlotsSection, Loc.N("Save slots")),
        ("Daily", Loc.N("Daily run")),
        ("Restart Room", Loc.N("Restart room")),
        ("Damage Numbers", Loc.N("Damage numbers")),
        ("Damage Icons", Loc.N("Damage icons")),
        ("Boss Health Bar", Loc.N("Boss health bars")),
        ("Descriptions", Loc.N("Descriptions")),
        ("Combat Log", Loc.N("Combat log")),
        ("Mini Log", Loc.N("Mini log")),
        ("Cooldown Ticker", Loc.N("Cooldown seconds")),
        ("Clear View", Loc.N("Clear view")),
        ("Outlines", Loc.N("Outlines")),
        ("Heal Orbs", Loc.N("Healing orbs")),
        ("Mods", Loc.N("Mods")),
        ("Codex", Loc.N("Codex")),
        ("Codex balance", Loc.N("Codex unlocks")),
        ("Developer", Loc.N("Developer")),
    };

    private static readonly Dictionary<string, string> BalanceGroups = new()
    {
        ["Enemies"] = Loc.N("Codex unlocks: enemies"),
        ["Bosses"] = Loc.N("Codex unlocks: bosses"),
        ["Elites"] = Loc.N("Codex unlocks: dark enemies"),
        ["Gear"] = Loc.N("Codex unlocks: gear"),
    };

    private static Spec On(string label, string help) => new() { Label = label, Help = help };

    private static Spec Number(string label, double min, double max, double step, Unit unit = Unit.Plain, string help = null) =>
        new() { Label = label, Min = min, Max = max, Step = step, Unit = unit, Help = help };

    /// <summary>
    /// Labels, help and number ranges per "Section/Key" (English; shown translated). The config file keeps its own
    /// English descriptions. Entries not listed get a label from their key and the config's description.
    /// </summary>
    private static readonly Dictionary<string, Spec> Specs = new()
    {
        ["Rewards/Enabled"] = On(Loc.N("Rewards"),
            Loc.N("Rewards for your achievements and the bestiary: small lasting bonuses, coins that summon gear, quests that pay dark quartz and gold. They change the game's balance a little and are never used in daily runs. Off: the game as it is; everything earned is kept and comes back when you turn them on.")),
        ["Rewards/AchievementRewards"] = On(Loc.N("Achievement rewards"),
            Loc.N("Each achievement of this save slot gives a small lasting bonus that fits it: more damage to a boss you beat (more if without getting hit), attack, speed, cooldowns, gold, less damage taken. Codex, You, Rewards shows them all.")),
        ["Rewards/Coins"] = On(Loc.N("Coins"),
            Loc.N("Breaking a legendary item or skull (or leaving it behind) gives its coin; every few wins over one adventurer give that adventurer's coin (its rare legendary item); a run ended with Omen items gives an Omen coin each. In a later run coins summon that gear at your feet (see Coins per summon).")),
        ["Rewards/Quests"] = On(Loc.N("Kill quests"),
            Loc.N("Every normal enemy has an endless quest: every few runs' worth of kills of it pays some dark quartz and gold at once. Dark enemies count double.")),
        ["Rewards/InscriptionActivations"] = On(Loc.N("Inscription activations"),
            Loc.N("Completing an inscription in a run (its last step) earns an activation when the run ends, won or lost. In a later run an activation makes an inscription you have count one more until that run ends (each one once per run), like the Dark Mirror's banners.")),
        ["Rewards/SummonsPerRun"] = Number(Loc.N("Summons per run"), 0, 3, 1, Unit.Plain,
            Loc.N("How many summons of each kind (legendary skull, legendary item, adventurer, Omen) you can make in one run.")),
        ["Rewards/CoinsPerSummon"] = Number(Loc.N("Coins per summon"), 1, 10, 1, Unit.Plain,
            Loc.N("How many coins a summon takes: of that legendary skull or item, or Omen coins for an Omen item. An adventurer's coin is enough on its own (it already takes several wins).")),
        ["Rewards/ActivationsPerRun"] = Number(Loc.N("Activations per run"), 0, 3, 1, Unit.Plain,
            Loc.N("How many inscription activations you can use in one run.")),
        ["Rewards/QuestRuns"] = Number(Loc.N("Quest length (runs)"), 0.5, 10, 0.5, Unit.Plain,
            Loc.N("How many runs' worth of an enemy one quest step takes (at least 10 kills, at most 150).")),
        ["Rewards/QuestDarkQuartz"] = Number(Loc.N("Quest dark quartz"), 0, 100, 5, Unit.Plain,
            Loc.N("Dark quartz each quest step pays.")),
        ["Rewards/QuestGold"] = Number(Loc.N("Quest gold"), 0, 300, 10, Unit.Plain,
            Loc.N("Gold each quest step pays (only inside a run).")),
        ["Rewards/AdventurerKills"] = Number(Loc.N("Adventurer wins per coin"), 1, 50, 1, Unit.Plain,
            Loc.N("How many wins over one adventurer give its coin.")),
        ["General/Language"] = On(Loc.N("Language"),
            Loc.N("The language of the mod's texts. \"Game language\" follows the game's own setting.")),
        ["Damage Numbers/ShowSourceTag"] = On(Loc.N("Show source"),
            Loc.N("Mark each damage number with where the damage came from: an icon or a short tag (ATK, SKILL, ITEM...).")),
        ["Damage Numbers/UseIcons"] = On(Loc.N("Use icons"),
            Loc.N("Use icons instead of text tags where an icon is set (see Damage icons below).")),
        ["Damage Numbers/HoldSeconds"] = Number(Loc.N("Stay visible"), 0, 5, 0.1, Unit.Seconds,
            Loc.N("How long a damage number stays fully visible after it pops up (the game's own: about 0.15 s).")),
        ["Damage Numbers/FadeSeconds"] = Number(Loc.N("Fade out"), 0.1, 5, 0.1, Unit.Seconds,
            Loc.N("How long a damage number takes to fade out.")),
        ["Boss Health Bar/ShowNumbers"] = On(Loc.N("HP numbers"),
            Loc.N("Show current / maximum HP as text on the health bars of bosses, adventurers and dark enemies.")),
        ["Descriptions/ShowDamageNumbers"] = On(Loc.N("Damage numbers"),
            Loc.N("Add your real damage (with your current stats) to the descriptions of skulls, skills, swaps, items, essences and inscriptions.")),
        ["Descriptions/Compact"] = On(Loc.N("Compact numbers"),
            Loc.N("On: the game's description boxes show one line per attack with its total. Off: every hit with its formula (base x hit % x attack %). The Codex always shows the formula.")),
        ["Descriptions/HoldToShow"] = On(Loc.N("Hold to show numbers"),
            Loc.N("The numbers in the game's description boxes show only while you hold the key below, so the boxes stay short. Off: always shown.")),
        ["Descriptions/HoldKey"] = On(Loc.N("Hold key"),
            Loc.N("The key to hold for the numbers in the inventory, on items on the ground, in shops and in the swap menu. Either Shift works.")),
        ["Descriptions/PreviewPickup"] = On(Loc.N("Pickup preview"),
            Loc.N("Items on the ground, in shops and in the swap menu show their numbers as if you had picked them up (their stats and inscription steps included).")),
        ["Combat Log/ToggleKey"] = On(Loc.N("Open / close key"), Loc.N("The key that opens and closes the combat log.")),
        ["Combat Log/UseDialogueBackground"] = On(Loc.N("Dialogue frame"),
            Loc.N("Use the NPC dialogue box artwork as the window background (off: a plain dark panel).")),
        ["Combat Log/BackgroundOpacity"] = Number(Loc.N("Background"), 0, 1, 0.05, Unit.Percent,
            Loc.N("How solid the dialogue background is (0% invisible, 100% solid).")),
        ["Combat Log/WindowRect"] = new Spec { Hidden = true },
        ["General/LastVersionSeen"] = new Spec { Hidden = true }, // kept by the "What's new" window
        ["Daily/Enabled"] = On(Loc.N("Daily runs (online)"),
            Loc.N("Everyone plays the same run each day, one try, with daily and monthly boards (Codex, Daily). Sends a random player id made by the mod, the name you enter and your daily run (its numbers, build, damage and timeline) to the daily run server; nothing else.")),
        ["Daily/Server"] = new Spec { Hidden = true },
        // Co-op isn't playable yet (phase 0): the switch shows once it is (0.17, with its label and help in every language).
        // 0.17 open beta (Umut 2026-11-21: "UPLOAD it to thunderstore this weekend"): the switch shows for everyone; the
        // other co-op settings show once it is on (ShownWithCoop).
        ["Coop/Enabled"] = new Spec { Label = Loc.N("Online co-op (open beta)"), Help = Loc.N("Play a run together over the internet: with Steam friends (invites) or with other players through matchmaking. Needs a restart of the game. Off: the game runs as it does without co-op.") },
        // Hidden with the switch; label and help are translated already, so 0.17 only takes Hidden away.
        ["Coop/ReviveSound"] = new Spec
        {
            Label = Loc.N("Revive sound"), Min = 0, Max = 1, Step = 0.05, Unit = Unit.Percent, Hidden = true,
            Help = Loc.N("Co-op: how loud the heartbeat while a teammate is revived and the sound of the revive are (0%: no sound). The game's master and effects volume apply too."),
        },
        ["Coop/TeammateOpacity"] = new Spec
        {
            Label = Loc.N("Teammates' opacity"), Min = 0.2, Max = 1, Step = 0.05, Unit = Unit.Percent, Hidden = true,
            Help = Loc.N("Co-op: how solid your teammates look (100% = like you, lower = see-through), so you tell them from yourself at a glance."),
        },
        ["Coop/TeammateOutline"] = new Spec
        {
            Label = Loc.N("Teammates' outline"), Hidden = true,
            Help = Loc.N("Co-op: your teammates have an outline in their colour (the colour of their name and damage numbers)."),
        },
        ["Outlines/EnemyShots"] = new Spec { Label = Loc.N("Enemy shot outline"), Help = Loc.N("Enemy projectiles that can hit you get a thin red outline that pulses gently, so you see them in a busy fight.") },
        ["Outlines/OwnShots"] = new Spec { Label = Loc.N("Your shot outline"), Hidden = true, Help = Loc.N("Co-op: your own projectiles get a thin green outline, so you tell them from your teammates' and the enemies'.") },
        ["Coop/TeammateScreenEffects"] = new Spec
        {
            Label = Loc.N("Teammates' screen effects"), Hidden = true,
            Help = Loc.N("Co-op: your teammates' moves and quintessences may shake your camera, flash or darken your screen, zoom and make your controller rumble. Off: only your own do."),
        },
        ["Coop/EnemyHealth"] = new Spec
        {
            Label = Loc.N("Enemy health (co-op)"), Min = Coop.Rules.BalanceSettings.MinTwoPlayers,
            Max = Coop.Rules.BalanceSettings.MaxTwoPlayers, Step = 0.1, Unit = Unit.Times, Hidden = true,
            Help = Loc.N("Co-op, when you host: enemy health for the whole group, every enemy alike (2x = twice their own health; 4x is about four players' worth). A change counts at once, for everyone and for enemies already there."),
        },
        ["Coop/EnemyHealthAuto"] = new Spec
        {
            Label = Loc.N("Enemy health follows the party size"),
            Help = Loc.N("Co-op, when you host: enemy health is 2x with two players, 3x with three and 4x with four, until you move the enemy health arrows in the Co-op window. Turn it on again to go back to that."),
        },
        ["Coop/DoorVoteSeconds"] = new Spec
        {
            Label = Loc.N("Door vote time"), Min = 3, Max = 60, Step = 1, Unit = Unit.Seconds, Hidden = true,
            Help = Loc.N("Co-op, when you host: how long the others have to pick a door after the first player picked one. Then the picks made so far decide."),
        },
        ["Coop/DoorVoteTakeBack"] = new Spec
        {
            Label = Loc.N("Take a door pick back"), Hidden = true,
            Help = Loc.N("Co-op: press the door you picked again to take your pick back. When nobody has a pick left, the countdown stops."),
        },
        ["Coop/OwnOutline"] = new Spec { Label = Loc.N("Your outline"), Help = Loc.N("Co-op: with teammates around, your own character gets a thick outline in your marker colour, so you find yourself among them.") },
        ["Coop/OwnArrow"] = new Spec { Label = Loc.N("Arrow over you"), Help = Loc.N("Co-op: with teammates around, an arrow over your own character's head follows you, in your marker colour.") },
        ["Coop/OwnColor"] = new Spec { Label = Loc.N("Your marker colour"), Help = Loc.N("Co-op: the colour of your own outline and arrow. Party colour = the colour your teammates see on your name.") },
        ["Coop/ExitVote"] = new Spec
        {
            Label = Loc.N("Leaving is a vote"), Hidden = true,
            Help = Loc.N("Co-op: in a room without doors (the Dark Mirror's Lands Between), choosing Exit at the Ghost is a vote like a door: the party leaves when everyone chose it, or when the door vote's time is up."),
        },
        ["Coop/SceneWaitsForRewards"] = new Spec
        {
            Label = Loc.N("Scenes wait for rewards"), Hidden = true,
            Help = Loc.N("Co-op, when you host: a scene that takes everyone on (like King Alexander's entrance) waits until every player has taken the reward lying in the room, at most as long as the reward wait."),
        },
        ["Coop/Balance"] = new Spec { Hidden = true }, // a table as text; a page of its own comes with the Co-op settings page
        ["Damage Numbers/TeammatesOnScreen"] = new Spec
        {
            Label = Loc.N("Teammates' numbers"), Hidden = true, // shows where co-op is on (ShownWithCoop)
            Help = Loc.N("Co-op: your teammates' hits show damage numbers on your screen too, in their colour. Off: fewer numbers on screen."),
        },
        ["Coop/UnstuckKey"] = new Spec
        {
            Label = Loc.N("Go to teammate"), Hidden = true,
            Help = Loc.N("Co-op: puts you where the nearest teammate stands in this room (once every 10 seconds), when you are stuck or far away."),
        },
        ["Coop/AutoUnstuck"] = new Spec
        {
            Label = Loc.N("Free me from walls"), Hidden = true,
            Help = Loc.N("Co-op: when you are stuck inside a wall and the game can't free you, you are put next to the nearest teammate by yourself (like the Go to teammate key)."),
        },
        ["Coop/ConnectionBox"] = new Spec
        {
            Label = Loc.N("Connection box"), Hidden = true,
            Help = Loc.N("Co-op: a small box at the top left, below the clock, with each teammate's ping (green, amber, red) and a warning when nothing arrives from them."),
        },
        ["Coop/SendRunLogs"] = new Spec
        {
            Label = Loc.N("Send co-op run logs"), Hidden = true,
            Help = Loc.N("Co-op: after each co-op run, send that run's logs to the developer (skul.umut-aslan.dev; never public, Steam ids and your account name hidden), so co-op bugs get found without a report. Ask: a window asks after your next co-op run."),
        },
        ["Coop/DetailedLog"] = new Spec
        {
            Label = Loc.N("Detailed co-op log"), Hidden = true,
            Help = Loc.N("Co-op: writes everything that happens in a co-op game to a file (the newest 10 games). For bug reports: switch it on, play until the problem shows, send the files."),
        },
        ["Coop/MenuButton"] = new Spec
        {
            Label = Loc.N("Co-op button"), Hidden = true,
            Help = Loc.N("Co-op: a Co-op button in the pause menu (below Mods) that opens the Co-op window: host, invite friends, leave, the players."),
        },
        ["Coop/WindowKey"] = new Spec
        {
            Label = Loc.N("Co-op window"), Hidden = true,
            Help = Loc.N("Co-op: opens and closes the Co-op window."),
        },
        ["Coop/FriendsCanJoin"] = new Spec
        {
            Label = Loc.N("Friends can join"), Hidden = true,
            Help = Loc.N("Co-op, when you host: your Steam friends can join from their friends list (Join game). Off: only friends you invite."),
        },
        ["Coop/MaxPlayers"] = new Spec
        {
            Label = Loc.N("Players"), Min = 2, Max = 4, Step = 1, Unit = Unit.Plain, Hidden = true,
            Help = Loc.N("Co-op, when you host with Steam friends: how many players your game takes, you included. 3 and 4 are experimental. Matchmaking always pairs two players."),
        },
        ["Coop/Matchmaking"] = new Spec
        {
            Label = Loc.N("Matchmaking"), Hidden = true,
            Help = Loc.N("Co-op: find a partner through the daily run server. Sends your player id, Steam id, name, mod version, mod list, wanted mode and Steam ping location; kept in memory only while you search."),
        },
        ["Coop/MaxPing"] = new Spec
        {
            Label = Loc.N("Highest ping"), Min = 50, Max = 1000, Step = 25, Unit = Unit.Plain, Hidden = true,
            Help = Loc.N("Co-op matchmaking: the highest ping (ms) a partner may have."),
        },
        ["Coop/MatchSameLanguage"] = new Spec
        {
            Label = Loc.N("Same language"), Hidden = true,
            Help = Loc.N("Co-op matchmaking: for the first minute of a search, only partners who play SkulInsight in your language. Off: anyone (finds a partner sooner)."),
        },
        ["Coop/SteamFriendButtons"] = new Spec
        {
            Label = Loc.N("Steam friend buttons"), Hidden = true,
            Help = Loc.N("Co-op: an add-friend button on each teammate's row in the Co-op window. With a matchmade partner it shows only after both of you agreed to share your Steam profiles."),
        },
        ["Coop/Hearts"] = new Spec
        {
            Label = Loc.N("Hearts"), Hidden = true,
            Help = Loc.N("Co-op matchmaking: give your partner a heart (once per match) and see how many hearts players got. Hearts are counted on the daily run server."),
        },
        ["Coop/Chat"] = new Spec
        {
            Label = Loc.N("Chat"), Hidden = true,
            Help = Loc.N("Co-op: a short chat with your teammates during the game (60 characters a line). Off: you neither see nor send lines."),
        },
        ["Coop/ChatKey"] = new Spec
        {
            Label = Loc.N("Chat key"), Hidden = true,
            Help = Loc.N("Co-op: opens the chat line; Enter sends, Esc closes."),
        },
        ["Coop/Stickers"] = new Spec
        {
            Label = Loc.N("Sticker wheel"), Hidden = true,
            Help = Loc.N("Co-op: the sticker wheel (hold its key, point at a sticker, let go): the sticker shows above your head for everyone."),
        },
        ["Coop/StickerKey"] = new Spec
        {
            Label = Loc.N("Sticker key"), Hidden = true,
            Help = Loc.N("Co-op: hold to open the sticker wheel."),
        },
        ["Coop/ShowStickers"] = new Spec
        {
            Label = Loc.N("Teammates' stickers"), Hidden = true,
            Help = Loc.N("Co-op: show your teammates' stickers above their heads."),
        },
        ["Coop/QueueStrip"] = new Spec
        {
            Label = Loc.N("Search strip"), Hidden = true,
            Help = Loc.N("Co-op matchmaking: while you search, a small strip at the top of the screen shows the search time, with a button to stop; the Co-op window can be closed."),
        },
        ["Coop/AutoRequeue"] = new Spec
        {
            Label = Loc.N("Search again by itself"), Hidden = true,
            Help = Loc.N("Co-op matchmaking: when a match falls through (your partner declined, did not answer or the connection failed), search again by itself."),
        },
        ["Coop/CanHost"] = new Spec
        {
            Label = Loc.N("Can host"), Hidden = true,
            Help = Loc.N("Co-op matchmaking: your game may be the host (the world runs on the host's game)."),
        },
        ["Coop/BalanceMode"] = new Spec
        {
            Label = Loc.N("Balance mode"), Hidden = true,
            Help = Loc.N("Co-op (host): how enemy health changes over the run, on top of the enemy health slider: Steady, Rising, Gentle start, Steep climb, Big fights, or random (nobody knows which until the run's survey). A change during a run applies from the next run."),
        },
        ["Coop/BalanceSurvey"] = new Spec
        {
            Label = Loc.N("Balance survey"),
            Help = Loc.N("Co-op: after each co-op run a small window asks how the run's balance felt (a rating, each chapter too easy or too hard, your favourite mode). The answers help choose the best balance for everyone."),
        },
        ["Coop/MatchMode"] = new Spec
        {
            Label = Loc.N("Mode to play"), Hidden = true,
            Help = Loc.N("Co-op matchmaking: what you want to play: normal, darkmirror or any."),
        },
        ["Coop/ReviveHoldSeconds"] = new Spec
        {
            Label = Loc.N("Revive hold time"), Min = 0.5, Max = 10, Step = 0.5, Unit = Unit.Seconds, Hidden = true,
            Help = Loc.N("Co-op, when you host: how long a teammate holds the interact key to revive a downed player."),
        },
        ["Coop/RevivesPerRoom"] = new Spec
        {
            Label = Loc.N("Revives per room"), Min = 0, Max = 10, Step = 1, Unit = Unit.Plain, Hidden = true,
            Help = Loc.N("Co-op, when you host: how often each player can be revived in one room. Who stays down comes back when the room is cleared."),
        },
        ["Coop/ReviveHealth"] = new Spec
        {
            Label = Loc.N("Health after a revive"), Min = 0.05, Max = 1, Step = 0.05, Unit = Unit.Percent, Hidden = true,
            Help = Loc.N("Co-op, when you host: the health a revived player stands up with."),
        },
        ["Coop/RoomClearHealth"] = new Spec
        {
            Label = Loc.N("Health back at the room's end"), Min = 0.05, Max = 1, Step = 0.05, Unit = Unit.Percent, Hidden = true,
            Help = Loc.N("Co-op, when you host: the health a player who stayed down comes back with when the room is cleared."),
        },
        ["Coop/RewardWaitSeconds"] = new Spec
        {
            Label = Loc.N("Reward wait"), Min = 0, Max = 180, Step = 5, Unit = Unit.Seconds, Hidden = true,
            Help = Loc.N("Co-op, when you host: how long the door vote waits for everyone to take their room reward. Picks made meanwhile count when the wait ends."),
        },
        ["Coop/ProblemSeconds"] = new Spec
        {
            Label = Loc.N("Connection problem after"), Min = 1, Max = 30, Step = 1, Unit = Unit.Seconds, Hidden = true,
            Help = Loc.N("Co-op: after this many seconds without data from a teammate, every game shows a connection problem."),
        },
        ["Coop/DropSeconds"] = new Spec
        {
            Label = Loc.N("Drop after"), Min = 5, Max = 120, Step = 1, Unit = Unit.Seconds, Hidden = true,
            Help = Loc.N("Co-op: after this many seconds without data, a teammate drops out of the party (votes and rewards no longer wait for them). They may come back."),
        },
        ["Coop/RejoinSeconds"] = new Spec
        {
            Label = Loc.N("Time to come back"), Min = 0, Max = 600, Step = 10, Unit = Unit.Seconds, Hidden = true,
            Help = Loc.N("Co-op: how long a player who lost the connection may come back to the run. Their game tries to join again meanwhile; after that each game plays on alone."),
        },
        ["General/FreezeStack"] = new Spec
        {
            Label = Loc.N("Where a freeze stood"), Hidden = true,
            Help = Loc.N("When the game stops for a while (a freeze), the session report also says where the game stood: the names of the code it was in. To read it, the game is paused for a moment."),
        },
        ["Coop/RejoinAfterCrash"] = new Spec
        {
            Label = Loc.N("Rejoin after a crash"), Hidden = true,
            Help = Loc.N("Co-op: after a crash or a lost connection, a player may come back into the run until it ends: continue the saved run from the title screen, then press Rejoin the run in the Co-op window. The host's setting decides."),
        },
        ["Coop/RetrySeconds"] = new Spec
        {
            Label = Loc.N("Next try after"), Min = 1, Max = 30, Step = 1, Unit = Unit.Seconds, Hidden = true,
            Help = Loc.N("Co-op: after the connection to the host is lost, the next try to join again starts this many seconds after the last one failed."),
        },
        ["Daily/Name"] = new Spec { Hidden = true }, // typed in the mod manager's config editor (the name box has the game's input)
        ["Daily/WinnerNames"] = On(Loc.N("Winners as adventurers"),
            Loc.N("The adventurers you meet in runs carry the names of yesterday's daily run winners (each board's first place). Needs daily runs on.")),
        ["General/WhatsNew"] = On(Loc.N("What's new"),
            Loc.N("After an update, show once (in the castle) what's new in this version.")), // the "Window position" reset row stands in for it
        // (The Changelog row follows it: Build adds it after General/WhatsNew.)
        ["General/UpdateNotice"] = On(Loc.N("Update notice"),
            Loc.N("At every start, a note in the castle when a newer SkulInsight QoL is out. Asks Thunderstore for the newest version number once per start.")),
        ["General/ReportsToServer"] = On(Loc.N("Send reports to the developer"),
            Loc.N("The \"Report a bug or idea\" window sends your report to the mod's server (skul.umut-aslan.dev): its title and text become a public GitHub issue, attached logs only reach the developer. Off: the window saves the logs and opens GitHub's page instead (needs a GitHub account).")),
        ["General/ReportLogs"] = On(Loc.N("Logs with bug reports"),
            Loc.N("A bug report starts with its logs attached (this game's logs, settings and co-op logs; Steam ids and your account name hidden). Ideas start without logs.")),
        ["General/ReportContact"] = new Spec { Hidden = true }, // typed in the report window
        ["General/CrashReports"] = On(Loc.N("Crash reports"),
            Loc.N("Keep a report of every game session in BepInEx/DamageInsight/CrashReports (the newest 20): errors, what happened before them, and whose code they were in (the game's, SkulInsight's or another mod's). Says so on screen when the game seems stuck or the last session ended unexpectedly. Send the report with a bug report.")),
        ["All settings/Show"] = On(Loc.N("All settings"),
            Loc.N("Off: only the settings most players change. On: every setting of the mod, also the fine-tuning (timings, opacities, the icon of each damage source, the Codex's films and unlock counts, the rewards' numbers, ...).")),
        ["Restart Room/Enabled"] = On(Loc.N("Restart room"),
            Loc.N("Press the restart key (F5) twice within 3 seconds: back to the moment you entered the room (health, gear, gold and everything else), as when you close the game and continue. Your rewards go back too. In a daily run it ends the run, like leaving the game.")),
        ["Restart Room/Key"] = On(Loc.N("Restart key"),
            Loc.N("Press it twice within 3 seconds to restart the room you are in.")),
        ["General/PerformanceLog"] = On(Loc.N("Performance in the reports"),
            Loc.N("The crash reports also note how smooth the game runs: frames per second and stutters each minute, how much of each frame SkulInsight takes (part by part), and what was going on if the game stands still for a few seconds. Send the report if the game lags.")),
        ["General/PerformanceOverlay"] = On(Loc.N("Show FPS"),
            Loc.N("A small line in the top left corner: frames per second and how many milliseconds of each frame SkulInsight takes.")),
        ["General/RunHistory"] = On(Loc.N("Run history"),
            Loc.N("Keep every run in the Codex: how it ended, the end screen's numbers, your build, the damage of each piece of gear, the maps and a timeline of skulls, items and inscriptions. Each save slot keeps its own.")),
        ["General/RunHistoryKeep"] = Number(Loc.N("Runs kept whole"), 20, 1000, 10, Unit.Plain,
            Loc.N("How many of your newest runs keep all their details (timeline, damage, picture). Older runs keep only their summary, unless you starred them.")),
        ["General/AutoUpdate"] = On(Loc.N("Update automatically"),
            Loc.N("At every start, look on Thunderstore for a newer SkulInsight QoL and install it; it runs from the next start. In an r2modman profile its mod list gets the new version too. The old version is kept in BepInEx/DamageInsight/Mods/Backup.")),
        ["General/MenuSounds"] = On(Loc.N("Menu sounds"),
            Loc.N("The mod's buttons play the game's menu sounds when the mouse moves onto them or clicks them.")),
        ["Combat Log/RecordCalculations"] = On(Loc.N("Calculations"),
            Loc.N("Record how every hit's number came about (stats, items, inscriptions, dark abilities, crits, debuffs); hover a log line to see it.")),
        ["Combat Log/SaveToFile"] = On(Loc.N("Save to file"),
            Loc.N("Also write every hit (with its calculation) to BepInEx/DamageInsight/CombatLogs, one file per game session (the newest 30 are kept).")),
        ["Combat Log/ClearEachRun"] = On(Loc.N("Clear each run"),
            Loc.N("Start the combat log empty when a new run begins, so All rooms shows this run only. Off: it keeps every run until you press Clear.")),
        ["Mini Log/Enabled"] = On(Loc.N("Show mini log"),
            Loc.N("Show a few log lines above the minimap. Can also be switched in the combat log window.")),
        ["Mini Log/Lines"] = Number(Loc.N("Lines"), 1, 8, 1, Unit.Plain, Loc.N("How many lines the mini log shows.")),
        ["Mini Log/HideAfterSeconds"] = Number(Loc.N("Hide after"), 1, 30, 1, Unit.Seconds,
            Loc.N("Hide the mini log when no new damage came in for this long.")),
        ["Mini Log/ShowPie"] = On(Loc.N("Pie chart"), Loc.N("Show a tiny pie chart at the right of the mini log.")),
        ["Mini Log/GapAboveMinimap"] = Number(Loc.N("Gap above map"), 0, 300, 5, Unit.Plain,
            Loc.N("Distance between the minimap and the mini log (in pixels at 1920x1080).")),
        ["Cooldown Ticker/Enabled"] = On(Loc.N("Show seconds"),
            Loc.N("Show the remaining seconds on the skill, swap, quintessence, item and ability icons (83s, 2m+, 10m). Cooldown speed bonuses are included.")),
        ["Cooldown Ticker/Opacity"] = Number(Loc.N("Opacity"), 0, 1, 0.05, Unit.Percent, Loc.N("How strongly the seconds are drawn.")),
        ["Cooldown Ticker/ShowSecondsUnit"] = On(Loc.N("Seconds unit"), Loc.N("Show a unit after the seconds (83s). Off: only the number (83), which fits small icons better.")),
#if THUNDERSTORE
        ["Mods/Enabled"] = On(Loc.N("Mod manager"),
            Loc.N("A Mods button in the pause menu: Thunderstore's Skul mods and yours side by side, with search, details and their Thunderstore pages. It only goes online (Thunderstore) when you open it.")),
#else
        ["Mods/Enabled"] = On(Loc.N("Mod manager"),
            Loc.N("A Mods button in the pause menu: your BepInEx mods (turn on / off, remove) and Thunderstore's Skul mods to install or update. It only goes online (Thunderstore) when you open it; changes need a restart of the game.")),
#endif
        ["Heal Orbs/Look"] = On(Loc.N("Healing orb look"),
            Loc.N("How the healing orbs enemies drop look: the game's purple orb, the game's Portable Potion (a bit bigger, with a green glow) or a big green plus. The run history counts the ones you leave behind while hurt.")),
        ["Heal Orbs/Reminder"] = On(Loc.N("Healing orb reminder"),
            Loc.N("When a map is cleared while you are hurt and healing orbs are left on it, a short text above you says so (once per map).")),
        ["Clear View/Enabled"] = On(Loc.N("Fade your effects"),
            Loc.N("Make the effects of your skills, items and summons fainter, so enemy attacks stay easy to see with a strong build. Enemy attacks and their warnings are never faded.")),
        ["Clear View/LowestOpacity"] = Number(Loc.N("Lowest opacity"), 0.1, 1, 0.05, Unit.Percent,
            Loc.N("How faint your effects get at most.")),
        ["Clear View/OverTheRun"] = On(Loc.N("Fade over the run"),
            Loc.N("Full in chapter 1, getting fainter chapter by chapter, the lowest opacity from chapter 5 on (the Dark Mirror's chapters the same).")),
        ["Clear View/WhenBusy"] = On(Loc.N("Fade when busy"),
            Loc.N("When many of your effects are on screen at once, they fade in any chapter (from 8 at once; the lowest opacity at 40). With both off, your effects always have the lowest opacity.")),
        ["Clear View/Projectiles"] = On(Loc.N("Your projectiles too"),
            Loc.N("Your projectiles and your summons' fade with your effects.")),
        ["Codex/Enabled"] = On(Loc.N("Record progress"),
            Loc.N("Record your progress for the Codex (enemies met and killed, gear found) and capture enemy pictures.")),
        ["Codex/ToggleKey"] = On(Loc.N("Open / close key"), Loc.N("The key that opens and closes the Codex book.")),
        ["Codex/ShowMoveHints"] = On(Loc.N("Move hints"),
            Loc.N("Under a boss move in the Codex: when the boss uses it (HP range, distance, cooldown...), read from its AI. Shown once you have beaten the boss.")),
        ["Codex/FilmBossAttacks"] = On(Loc.N("Film boss attacks"),
            Loc.N("Film each boss attack once (a small picture 10 times a second, effects included) to show it in the Codex.")),
        ["Codex/ProjectilePictures"] = On(Loc.N("Projectile pictures"),
            Loc.N("Add the projectile an enemy fires (arrow, bolt, ...) to its pictures in the Codex, the first time it fires one.")),
        ["Codex/CompactFilms"] = On(Loc.N("Compact films"),
            Loc.N("Save boss films as compact pictures (about a quarter of the size, nearly the same look). Off: lossless pictures, about 1 GB more once every boss is filmed.")),
        ["Codex/OpenOnYou"] = On(Loc.N("Open on You"),
            Loc.N("During a run, the Codex opens on the You page (your skulls, items, inscriptions and stats). Off: it opens on the page you read last.")),
        ["Codex/AchievementSound"] = Number(Loc.N("Achievement sound"), 0, 1, 0.05, Unit.Percent,
            Loc.N("How loud the little chime of the achievement notice is (0%: no sound). The game's master and effects volume apply too.")),
        ["Codex/AchievementNotice"] = On(Loc.N("Achievement notice"),
            Loc.N("When this save slot earns an achievement, a small box with it slides down from the top of the screen for a few seconds. Each slot earns its achievements on its own, also the ones your Steam account has.")),
        ["Codex/VeilSecretAchievements"] = On(Loc.N("Veil secret achievements"),
            Loc.N("Achievements that give the story away stay veiled in the Codex (You, Achievements) until you earn them, meet what they are about, or hold the mouse button on them for 4 seconds.")),
        ["Save Slots/Slot"] = Number(Loc.N("Slot"), 1, 5, 1, Unit.Plain,
            Loc.N("Left / right: choose a slot. Each slot is a whole game of its own: story, rescued NPCs, the Witch, Dark Mirror, your run and its own Codex.")),
        ["Save Slots/Slots"] = Number(Loc.N("Number of slots"), 3, 5, 1, Unit.Plain, Loc.N("How many save slots there are (3 to 5).")),
        ["Codex/CleanFilms"] = On(Loc.N("Clean films"),
            Loc.N("Boss films show only the boss: damage numbers, the effects of your skills and items, your summons and status effects on the boss (poison, burn, freeze, ...) are left out.")),
    };

    /// <summary>Whether "Section/Key" has its own label and range here (tests: every number in Plugin.cs must).</summary>
    public static bool HasSpec(string section, string key) =>
        Specs.ContainsKey(section + "/" + key) || (section == "Codex balance" && CodexBalance.All.Any(s => s.Key == key));

    /// <summary>
    /// The rows for <paramref name="config"/>, in the current language. <paramref name="inscriptionIcons"/>: the
    /// game's inscription icon names (Arms, Mutation...), the choices for the damage icons;
    /// <paramref name="inscriptionName"/>: their names in the game's language (null: made from the key).
    /// </summary>
    public static List<SettingItem> Build(ConfigFile config, IEnumerable<string> inscriptionIcons, Func<string, string> inscriptionName = null)
    {
        var icons = (inscriptionIcons ?? Enumerable.Empty<string>())
            .Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

        var items = new List<(int rank, int order, SettingItem item)>();
        var unknownSections = new List<string>();
        int order = 0;
        foreach (var pair in config)
        {
            string section = pair.Key.Section;
            int rank = Array.FindIndex(Sections, s => s.section == section);
            if (rank < 0)
            {
                if (!unknownSections.Contains(section))
                    unknownSections.Add(section);
                rank = Sections.Length + unknownSections.IndexOf(section);
            }

            if (section == "Combat Log" && pair.Key.Key == "WindowRect")
            {
                // Stands in for the hidden WindowRect entry.
                items.Add((rank, order++, new SettingItem
                {
                    Section = Heading(section), ConfigSection = section, Label = Loc.T("Window position"), Kind = SettingKind.Action, Action = ResetWindow,
                    Help = Loc.T("Puts the combat log window back to its default place and size (you can drag it and pull its corners; it remembers where you left it)."),
                }));
                continue;
            }

            var item = Item(pair.Value, icons, inscriptionName);
            if (item != null)
                items.Add((rank, order++, item));

            if (section == "General" && pair.Key.Key == "WhatsNew")
            {
                items.Add((rank, order++, new SettingItem
                {
                    Section = Heading(section), ConfigSection = section, Label = Loc.T("Changelog"), Kind = SettingKind.Action, Action = OpenChangelog,
                    ButtonLabel = Loc.T("Open"),
                    Help = Loc.T("Every version's changes in your language, newest first; what is new in the box at the top."),
                }));
            }

            if (section == "General" && pair.Key.Key == "CrashReports")
            {
                items.Add((rank, order++, new SettingItem
                {
                    Section = Heading(section), ConfigSection = section, Label = Loc.T("Crash reports folder"), Kind = SettingKind.Action, Action = OpenCrashReports,
                    ButtonLabel = Loc.T("Open"),
                    Help = Loc.T("Opens the folder with the crash reports (one file per game session, named by its start time). Add the newest one to your bug report."),
                }));
                // The report form (REPORTS.md): also in the Co-op window and the Codex.
                items.Add((rank, order++, new SettingItem
                {
                    Section = Heading(section), ConfigSection = section, Label = Loc.T("Report a bug or idea"), Kind = SettingKind.Action, Action = OpenReport,
                    ButtonLabel = Loc.T("Open"),
                    Help = Loc.T("A form for bugs, ideas and wishes. The developer gets it as a ticket; its title and text become a public GitHub issue."),
                }));
            }

            if (section == SaveSlotsSection && pair.Key.Key == "Slot" && item != null)
            {
                // The slot row lists as many slots as set and shows what the selected one holds; Save, Load and Delete
                // follow it.
                var slotEntry = pair.Value;
                item.StepsProvider = () => Enumerable.Range(1, SlotCount()).Select(i => (object)i).ToList();
                item.Formatter = v => SlotValue(Convert.ToInt32(v, CultureInfo.InvariantCulture));
                item.Wraps = true;
                string slotHelp = item.Help;
                item.HelpProvider = () => SlotDetails(Convert.ToInt32(slotEntry.BoxedValue, CultureInfo.InvariantCulture)) + "\n\n" + slotHelp;
                foreach (var (action, label, button, help) in new[]
                         {
                             (SlotPlay, Loc.N("Play this slot"), Loc.N("Play"),
                                 Loc.N("Switches to the selected slot. Your current game stays in its own slot (a run too, at the room you entered last) and the game goes back to the title screen. An empty slot starts a new game.")),
                             (SlotCopy, Loc.N("Copy my game here"), Loc.N("Copy"),
                                 Loc.N("Copies the game you are playing, with its Codex, into the selected slot. What the slot held is replaced.")),
                             (SlotClear, Loc.N("Clear this slot"), Loc.N("Clear"),
                                 Loc.N("Empties the selected slot: its game and its Codex are deleted. The slot you are playing can't be cleared.")),
                         })
                {
                    items.Add((rank, order++, new SettingItem
                    {
                        Section = Heading(section), ConfigSection = section, Label = Loc.T(label), Kind = SettingKind.Action, Action = action,
                        ButtonLabel = Loc.T(button),
                        HelpProvider = () => Loc.T(help) + "\n\n" + SlotDetails(Convert.ToInt32(slotEntry.BoxedValue, CultureInfo.InvariantCulture)),
                    }));
                }
            }
        }
        int codexRank = Array.FindIndex(Sections, s => s.section == "Codex");
        items.Add((codexRank < 0 ? int.MaxValue - 1 : codexRank, int.MaxValue, new SettingItem
        {
            Section = Heading("Codex"), ConfigSection = "Codex", Label = Loc.T("Reset Codex"), Kind = SettingKind.Action, Action = ResetCodex,
            Help = Loc.T("Deletes everything the Codex has gathered (progress, films, pictures) the next time the game starts, so you can fill it again from the start. The move notes stay. Select it again before restarting to keep everything."),
        }));
        items.Add((int.MaxValue, order, new SettingItem
        {
            Section = Loc.T("All settings"), ConfigSection = AllSettings, Label = Loc.T("Reset everything"), Kind = SettingKind.Action, Action = ResetAll,
            Help = Loc.T("Puts every setting on this page back to its default. Your Codex progress stays as it is."),
        }));
        var list = items.OrderBy(i => i.rank).ThenBy(i => i.order).Select(i => i.item).ToList();
        foreach (var item in list)
            item.Advanced = !IsBasic(item);
        return list;
    }

    /// <summary>The co-op settings stay hidden until co-op is public (0.17), but show where co-op is switched on (the
    /// friend test builds: Umut 2026-11-21 wants players to set the enemy health themselves). Never: the switch itself,
    /// the balance table as text (the slider sets it).</summary>
    private static bool ShownWithCoop(string section, string key) =>
        Plugin.CoopEnabled?.Value == true
        && (section == "Coop" && key != "Enabled" && key != "Balance" || section == "Damage Numbers" && key == "TeammatesOnScreen" || section == "Outlines" && key == "OwnShots");

    private static SettingItem Item(ConfigEntryBase entry, List<string> icons, Func<string, string> inscriptionName)
    {
        var def = entry.Definition;
        Specs.TryGetValue(def.Section + "/" + def.Key, out var spec);
        if (spec?.Hidden == true && !ShownWithCoop(def.Section, def.Key))
            return null;

        var item = new SettingItem
        {
            Entry = entry,
            Section = Heading(def.Section),
            ConfigSection = def.Section,
            Label = spec?.Label != null ? Loc.T(spec.Label) : Words(def.Key),
            Help = spec?.Help != null ? Loc.T(spec.Help) : entry.Description?.Description ?? "",
        };

        if (def.Section == "Codex balance" && CodexBalance.All.FirstOrDefault(s => s.Key == def.Key) is { } balance)
        {
            item.Section = BalanceGroups.TryGetValue(balance.Group, out var heading) ? Loc.T(heading) : balance.Group;
            item.Label = Loc.T(balance.Label);
            item.Help = (balance.Help.Length > 0 ? Loc.T(balance.Help) + " " : "") + Loc.T("Takes effect in the Codex at once.");
            spec = Number(balance.Label, balance.Min, balance.Max, balance.Step, Unit.Plain, balance.Help);
        }

        Type type = entry.SettingType;
        if (type == typeof(bool))
        {
            item.Steps.Add(false);
            item.Steps.Add(true);
            item.Formatter = v => v is true ? Loc.T("On") : Loc.T("Off");
        }
        else if (type == typeof(KeyboardShortcut))
        {
            item.Kind = SettingKind.Key;
            item.Formatter = v => v is KeyboardShortcut k && k.MainKey != UnityEngine.KeyCode.None ? k.ToString() : Loc.T("Not set");
            item.Help = (item.Help.Length > 0 ? item.Help + " " : "") + Loc.T("Select it and press the new key (Esc keeps the old one).");
        }
        else if (type.IsEnum)
        {
            foreach (var v in Enum.GetValues(type))
                item.Steps.Add(v);
            item.Formatter = v => Loc.Name(Words(v.ToString()));
        }
        else if (type == typeof(float) || type == typeof(int))
        {
            spec ??= Fallback(entry);
            bool whole = type == typeof(int);
            foreach (double v in NumberSteps(spec.Min, spec.Max, spec.Step))
                item.Steps.Add(whole ? (object)(int)Math.Round(v) : (float)v);
            item.Wraps = false;
            var unit = spec.Unit;
            item.Formatter = v => FormatNumber(Convert.ToDouble(v, CultureInfo.InvariantCulture), unit);
        }
        else if (type == typeof(string) && def.Section == "Damage Icons")
        {
            string source = IconRowLabel(def.Key);
            item.Label = spec?.Label != null ? Loc.T(spec.Label) : source;
            item.Help = Loc.F("The icon next to {0} damage numbers. \"Text tag\" shows a short word instead (ATK, SKILL, ITEM...). Other icons (skill:Name, item:Name...) can be typed into the config file.", source);
            item.ShowsIcon = true;
            item.Steps.Add("none");
            foreach (var name in icons)
                item.Steps.Add("inscription:" + name);
            item.Formatter = v => IconText((string)v, inscriptionName);
        }
        else if (type == typeof(string) && def.Section == "Heal Orbs" && def.Key == "Look")
        {
            foreach (var v in new[] { "Game", "Potion", "Plus" })
                item.Steps.Add(v);
            item.Formatter = v => (string)v switch
            {
                "Game" => Loc.T("The game's orb"),
                "Plus" => Loc.T("Green plus"),
                _ => Loc.T("Portable Potion"),
            };
        }
        else if (def.Section == "Coop" && def.Key == "OwnColor")
        {
            foreach (var v in new[] { "Green", "White", "Cyan", "Yellow", "Player" })
                item.Steps.Add(v);
            item.Formatter = v => (string)v switch
            {
                "White" => Loc.T("White"),
                "Cyan" => Loc.T("Cyan"),
                "Yellow" => Loc.T("Yellow"),
                "Player" => Loc.T("Party colour"),
                _ => Loc.T("Bright green"),
            };
        }
        else if (type == typeof(string) && entry.Description?.AcceptableValues is AcceptableValueList<string> list)
        {
            foreach (var v in list.AcceptableValues)
                item.Steps.Add(v);
            item.Formatter = def.Section == "General" && def.Key == "Language" ? LanguageName : v => Loc.Name(Words((string)v));
        }
        else
        {
            return null; // free text has no arrows; nothing else in the config is free text today
        }
        return item;
    }

    /// <summary>"auto" → "Game language", a code → the language's own name ("Deutsch").</summary>
    private static string LanguageName(object value)
    {
        string code = value as string ?? "";
        if (code == "auto")
            return Loc.T("Game language");
        foreach (var (c, name) in Loc.Languages)
            if (c == code)
                return name;
        return code;
    }

    private static string Heading(string section)
    {
        foreach (var (s, heading) in Sections)
            if (s == section)
                return Loc.T(heading);
        return section;
    }

    /// <summary>A range for a number nobody described: up to four times its default.</summary>
    private static Spec Fallback(ConfigEntryBase entry)
    {
        if (entry.Description?.AcceptableValues is AcceptableValueRange<float> fr)
            return Number(null, fr.MinValue, fr.MaxValue, NiceStep((fr.MaxValue - fr.MinValue) / 20.0));
        if (entry.Description?.AcceptableValues is AcceptableValueRange<int> ir)
            return Number(null, ir.MinValue, ir.MaxValue, Math.Max(1, Math.Round(NiceStep((ir.MaxValue - ir.MinValue) / 20.0))));
        double d = Math.Abs(Convert.ToDouble(entry.DefaultValue, CultureInfo.InvariantCulture));
        double max = Math.Max(1, d * 4);
        double step = entry.SettingType == typeof(int) ? Math.Max(1, Math.Round(NiceStep(max / 20))) : NiceStep(max / 20);
        return Number(null, 0, max, step);
    }

    /// <summary>1, 2 or 5 times a power of ten, at least <paramref name="raw"/>.</summary>
    internal static double NiceStep(double raw)
    {
        if (raw <= 0)
            return 1;
        double pow = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (double m in new[] { 1.0, 2.0, 5.0, 10.0 })
            if (m * pow >= raw - 1e-9)
                return m * pow;
        return 10 * pow;
    }

    /// <summary>
    /// The values from <paramref name="min"/> to <paramref name="max"/> in steps of <paramref name="step"/>. Long
    /// ranges get coarser as the numbers grow (up to 10 one by one, then by 5, from 100 by 50, from 1000 by 500),
    /// so holding an arrow gets anywhere in a few seconds. Both ends are always included.
    /// </summary>
    public static List<double> NumberSteps(double min, double max, double step)
    {
        var values = new List<double>();
        if (step <= 0 || max < min)
        {
            values.Add(min);
            return values;
        }
        bool coarse = (max - min) / step > 60;
        double v = min;
        while (v < max - 1e-9 && values.Count < 1000)
        {
            values.Add(Math.Round(v, 6));
            double s = step;
            if (coarse && v >= 10)
                s = Math.Max(step, Math.Pow(10, Math.Floor(Math.Log10(v + 1e-9))) / 2);
            v = Math.Round((Math.Floor(v / s + 1e-9) + 1) * s, 6); // next multiple of the step
        }
        values.Add(Math.Round(max, 6));
        return values;
    }

    private static string FormatNumber(double v, Unit unit) => unit switch
    {
        Unit.Seconds => v.ToString("0.##", CultureInfo.InvariantCulture) + " s",
        Unit.Percent => Math.Round(v * 100).ToString(CultureInfo.InvariantCulture) + "%",
        Unit.Times => v.ToString("0.0", CultureInfo.InvariantCulture) + "x",
        _ => v.ToString("0.##", CultureInfo.InvariantCulture),
    };

    /// <summary>The damage source a damage icon row is for, in the current language.</summary>
    private static string IconRowLabel(string source) => source switch
    {
        "Basic" => Loc.T("Basic attacks"),
        "Skill" => Loc.T("Skills"),
        "Item" => Loc.T("Items"),
        "Quintessence" => Loc.T("Quintessences"),
        "Poison" => Loc.T("Poison"),
        "Burn" => Loc.T("Burn"),
        "Bleed" => Loc.T("Bleed"),
        "Shock" => Loc.T("Shock"),
        "Ember" => Loc.T("Ember"),
        "Status" => Loc.T("Other statuses"),
        "Dash" => Loc.T("Dash"),
        "Swap" => Loc.T("Swap"),
        "DarkAbility" => Loc.T("Dark abilities"),
        "Other" => Loc.T("Other"),
        _ => Words(source),
    };

    /// <summary>"inscription:ExcessiveBleeding" → "Excessive bleeding" (or the game's name for it), "none" → "Text tag".</summary>
    internal static string IconText(string spec, Func<string, string> inscriptionName = null)
    {
        if (string.IsNullOrWhiteSpace(spec) || spec.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
            return Loc.T("Text tag");
        int colon = spec.IndexOf(':');
        if (colon < 0)
            return Words(spec.Trim());
        string kind = spec.Substring(0, colon).Trim(), name = spec.Substring(colon + 1).Trim();
        if (!kind.Equals("inscription", StringComparison.OrdinalIgnoreCase))
            return $"{name} ({kind})";
        string named = inscriptionName?.Invoke(name);
        return string.IsNullOrEmpty(named) ? Words(name) : named;
    }

    /// <summary>"ExcessiveBleeding" → "Excessive bleeding", "HPBar" → "HP bar".</summary>
    internal static string Words(string camel)
    {
        if (string.IsNullOrEmpty(camel))
            return "";
        var sb = new StringBuilder();
        for (int i = 0; i < camel.Length; i++)
        {
            char c = camel[i];
            bool upper = char.IsUpper(c);
            bool wordStart = i > 0 && upper &&
                             (!char.IsUpper(camel[i - 1]) || (i + 1 < camel.Length && char.IsLower(camel[i + 1])));
            if (wordStart && camel[i - 1] != ' ')
                sb.Append(' ');
            // Lower-case words after the first, but keep abbreviations (HP, UI) as they are.
            bool abbreviation = upper && ((i + 1 < camel.Length && char.IsUpper(camel[i + 1])) ||
                                          (i > 0 && char.IsUpper(camel[i - 1]) && (i + 1 == camel.Length || !char.IsLower(camel[i + 1]))));
            sb.Append(wordStart && !abbreviation ? char.ToLowerInvariant(c) : c);
        }
        return sb.ToString();
    }
}
