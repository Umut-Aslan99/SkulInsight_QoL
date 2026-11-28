using System;
using DamageInsight.Coop.Net;
using DamageInsight.Coop.Rules;

namespace DamageInsight.Coop;

/// <summary>
/// The host's numbers for the rules every game plays by (COOP_PLAN 4: "host settings, like the balance numbers"):
/// the enemy health table (CoopHealthScaling) and the revive numbers (CoopRevive: hold time, reach, health after a
/// revive and after the room's clear, revives per room). On the host they come from its settings (Coop/Balance,
/// Coop/ReviveHoldSeconds, ...); each client gets them when it joins and again whenever the host changes one
/// (MessageType.HostRules). Until then a client plays by the defaults (the same as an unchanged host). The settings
/// objects are shared: the rules that hold them see a change at once.
/// </summary>
// REVIEW(fable): a host -> client message (MessageType.HostRules, REVIEW_QUEUE entry 4); a client's own revive hold
// now runs on the host's hold time and reach.
internal sealed class CoopHostRules
{
    public static CoopHostRules Current { get; private set; }

    public BalanceSettings Balance { get; } = new();
    public ReviveSettings Revive { get; } = new();

    private readonly CoopSession _session;
    private readonly NetWriter _writer = new(96);

    public CoopHostRules(CoopSession session)
    {
        _session = session;
        Current = this;
        session.RegisterHandler(MessageType.HostRules, OnMessage);
        Balance.SetUniform(BalanceSettings.DefaultTwoPlayers); // a client until the host's numbers come
        if (!session.IsHost)
            return;
        LoadOwn();
        SyncMode();
        session.PlayerJoined += OnJoined;
        session.PlayerLeft += OnLeft;
        Watch(true);
    }

    public void Dispose()
    {
        _session.PlayerJoined -= OnJoined;
        _session.PlayerLeft -= OnLeft;
        Watch(false);
        if (Current == this)
            Current = null;
    }

    private void Watch(bool on)
    {
        Toggle(Plugin.CoopBalanceText, on);
        Toggle(Plugin.CoopEnemyHealth, on);
        Toggle(Plugin.CoopEnemyHealthAuto, on);
        Toggle(Plugin.CoopBalanceMode, on);
        Toggle(Plugin.CoopReviveHoldSeconds, on);
        Toggle(Plugin.CoopRevivesPerRoom, on);
        Toggle(Plugin.CoopReviveHealth, on);
        Toggle(Plugin.CoopRoomClearHealth, on);
    }

    private void Toggle<T>(BepInEx.Configuration.ConfigEntry<T> entry, bool on)
    {
        if (entry == null)
            return;
        entry.SettingChanged -= OnSettingChanged;
        if (on)
            entry.SettingChanged += OnSettingChanged;
    }

    private void LoadOwn()
    {
        // one value for the whole group (Umut 2026-11-28); Coop/Balance's old per-size table is no longer read
        Balance.SetUniform(Plugin.CoopEnemyHealthAuto?.Value != false
            ? BalanceSettings.AutoValue(_session.Roster.Count)
            : Plugin.CoopEnemyHealth?.Value ?? BalanceSettings.DefaultTwoPlayers);
        Choice = BalanceModes.Choice(Plugin.CoopBalanceMode?.Value);
        Revive.HoldSeconds = Plugin.CoopReviveHoldSeconds?.Value ?? ReviveSettings.DefaultHoldSeconds;
        Revive.RevivesPerRoom = Plugin.CoopRevivesPerRoom?.Value ?? ReviveSettings.DefaultRevivesPerRoom;
        Revive.ReviveHealth = Plugin.CoopReviveHealth?.Value ?? ReviveSettings.DefaultReviveHealth;
        Revive.RoomClearHealth = Plugin.CoopRoomClearHealth?.Value ?? ReviveSettings.DefaultRoomClearHealth;
        Revive.Clamp();
    }

    /// <summary>The host's chosen balance mode (a mode or "random"); <see cref="BalanceSettings.Mode"/> is the run's.</summary>
    public string Choice { get; private set; } = BalanceModes.Flat;
    private int _modeSeed;

    /// <summary>
    /// Host: the run's balance mode is fixed when a run begins (a new run seed in a run chapter): the choice, or the
    /// blind draw for "random". A change of the choice during a run applies from the next run (docs/coop/
    /// BALANCE_VOTE.md: one mode per run, so the survey rates one). In a castle the mode follows the choice at once.
    /// True when the run's mode changed (sent to every client).
    /// </summary>
    public bool FixRunMode(int chapter, int seed)
    {
        if (!_session.IsHost)
            return false;
        string mode;
        bool blind = Choice == BalanceModes.Random;
        if (chapter == 0)
        {
            _modeSeed = 0;
            mode = blind ? Balance.Mode : Choice;
        }
        else if (seed != _modeSeed)
        {
            _modeSeed = seed;
            mode = BalanceModes.ForRun(Choice, seed);
        }
        else
            return false;
        if (mode == Balance.Mode && blind == Balance.Blind)
            return false;
        Balance.Mode = mode;
        Balance.Blind = blind;
        CoopTrace.Write("balance-mode", what: mode + (blind ? " (blind)" : ""));
        Plugin.Log.LogInfo($"[Coop] balance mode for this run: {mode}{(blind ? " (random, blind)" : "")}");
        foreach (var player in _session.Roster)
            if (player.Slot != _session.LocalSlot)
                Send(player.Slot);
        return true;
    }

    /// <summary>Host: the run's mode from where this game is now (a castle: the choice; a run: fixed per seed).</summary>
    private void SyncMode()
    {
        try
        {
            var chapter = Singletons.Singleton<Services.Service>.Instance?.levelManager?.currentChapter;
            int number = chapter == null ? 0 : BalanceModes.ChapterOf((int)chapter.type);
            FixRunMode(number, number == 0 ? 0 : Data.GameData.Save.instance.randomSeed);
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning("[Coop] balance mode: " + e.Message);
        }
    }

    private void OnJoined(RosterEntry player)
    {
        if (Plugin.CoopEnemyHealthAuto?.Value != false)
            OnSettingChanged(null, EventArgs.Empty); // the party grew: x per player, for everyone
        else
            Send(player.Slot);
    }

    private void OnLeft(RosterEntry player, LeaveReason why)
    {
        if (Plugin.CoopEnemyHealthAuto?.Value != false)
            OnSettingChanged(null, EventArgs.Empty);
    }

    private void OnSettingChanged(object sender, EventArgs e)
    {
        LoadOwn();
        SyncMode(); // in a castle the next run's mode shows at once on every game (window test 2026-11-28)
        CoopHealthScaling.Current?.Rescale(); // live: the enemies already there too (and on every client when it arrives)
        foreach (var player in _session.Roster)
            if (player.Slot != _session.LocalSlot)
                Send(player.Slot);
    }

    private void Send(int slot)
    {
        _writer.Reset();
        HostRulesMessages.Write(_writer, HostRules.From(Balance, Revive));
        _session.Send(slot, MessageType.HostRules, _writer, Delivery.Reliable);
    }

    private void OnMessage(GameMessage message, NetReader payload)
    {
        if (_session.IsHost || message.FromSlot != 0)
            return; // only the host's numbers count
        if (!HostRulesMessages.TryRead(payload, out var rules))
            return;
        if (!rules.ApplyTo(Balance, Revive))
            Plugin.Log.LogWarning("[Coop] the host's balance numbers could not be read: " + rules.Balance);
        CoopHealthScaling.Current?.Rescale();
        CoopTrace.Write("host-rules", what: rules.Balance + $" | hold {Revive.HoldSeconds:0.0} s, {Revive.RevivesPerRoom} per room");
    }
}
