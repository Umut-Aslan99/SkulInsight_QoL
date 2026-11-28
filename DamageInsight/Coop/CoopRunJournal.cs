using System;
using System.Collections.Generic;
using System.Linq;
using DamageInsight.Coop.Net;
using DamageInsight.History;

namespace DamageInsight.Coop;

/// <summary>
/// Co-op runs in the run history (SPECS_0.17.4 K, package H step 3; Umut 2026-11-28: "build the match history / runs
/// visuals for multiplayer runs"). While a co-op run is recorded (<see cref="RunJournal.Current"/>) this puts a
/// <see cref="CoopRunRecord"/> on it, with the shared run id (<see cref="CoopWorld.RunId"/>): the party, every room,
/// downs / revives / returns (CoopRevive), door votes (CoopDoors), boss fights with the damage shares of the board, who
/// left and came back, the end. Each game counts its own player's numbers per room and sends its own part (the solo
/// run shape) to everyone at room changes (<see cref="SendSeconds"/> apart at most) and at the end; the others' parts
/// are merged into the run file (<see cref="RunJournal.MergeCoopPart"/>). The party clock (T) is this game's play time
/// since the run began: the games start a run together, so they differ by a second or two (keys, not T, merge events).
/// </summary>
// REVIEW(fable): a new relayed message (MessageType.CoopRunPart, REVIEW_QUEUE 32): only the run history reads it.
internal sealed class CoopRunJournal
{
    public const double SendSeconds = 30;

    public static CoopRunJournal Current { get; private set; }

    private readonly CoopSession _session;
    private readonly NetWriter _writer = new(4096);
    private readonly Dictionary<int, (string id, CoopPart part)> _pending = new();
    private RunRecord _run;
    private CoopRunRecord _coop;
    private int _room = -1, _bosses;
    private double _roomDealt, _nextTick, _nextSend;
    private bool _sendSoon;
    private string _roster = "";

    public CoopRunJournal(CoopSession session)
    {
        _session = session;
        Current = this;
        session.RegisterHandler(MessageType.CoopRunPart, OnPart);
        session.SetRelay(MessageType.CoopRunPart);
        session.PlayerJoined += OnJoined;
        session.PlayerLeft += OnLeft;
        RunJournal.Ending += OnEnding;
    }

    public void Dispose()
    {
        _session.PlayerJoined -= OnJoined;
        _session.PlayerLeft -= OnLeft;
        RunJournal.Ending -= OnEnding;
        if (Current == this)
            Current = null;
    }

    private bool Recording => _coop != null && _run != null && _run.Coop == _coop && _run.Result == RunResult.InProgress;

    private int T => _run == null ? 0 : Math.Max(0, Data.GameData.Progress.playTime - _run.StartPlay);

    // ------------------------------------------------------------------ every second

    public void Tick(double now)
    {
        if (now < _nextTick)
            return;
        _nextTick = now + 1;
        var run = RunJournal.Current;
        if (run == null || run.Result != RunResult.InProgress || CoopWorld.Current?.Active != true)
            return;
        if (run != _run || run.Coop == null || run.Coop != _coop)
            Start(run);
        if (!Recording)
            return;
        Players();
        Balance();
        Room();
        Bosses();
        if (_sendSoon && now >= _nextSend)
            Send(now);
    }

    private void Start(RunRecord run)
    {
        ulong id = CoopWorld.RunId;
        if (id == 0)
            return; // the host's run id comes with its first room report
        string key = DamageInsight.Crash.ReportPayload.RunKeyOf(id);
        _run = run;
        _roster = "";
        _room = -1;
        if (run.Coop != null && run.Coop.Id == key)
            _coop = run.Coop; // the same run continued (a rejoin, a new session)
        else
        {
            _coop = new CoopRunRecord
            {
                Id = key,
                Seed = run.Seed,
                Started = run.Started,
                DarkMirror = run.DarkMirror,
                Level = run.Level,
                Result = RunResult.InProgress,
            };
            Plugin.Log.LogInfo($"[Coop] run history: co-op run {key}");
        }
        _coop.Self = _session.LocalSlot;
        Players();
        _coop.Attach(run);
        _bosses = run.Events.Count(e => e.Kind == RunEvents.Boss);
        foreach (var slot in _pending.Keys.ToList())
        {
            var (pid, part) = _pending[slot];
            if (pid == key)
                _coop.MergePart(part);
        }
        _pending.Clear();
        RunJournal.Touch();
        _sendSoon = true;
    }

    private void Players()
    {
        string roster = string.Join("|", _session.Roster.Select(p => p.Slot + ":" + p.PlayerId + ":" + p.Name));
        if (roster == _roster)
            return;
        _roster = roster;
        foreach (var p in _session.Roster)
            // the lasting key, never the Steam id: the run file can be shared and goes into the co-op run logs (SPECS_0.18.0 S1)
            _coop.AddPlayer(p.Slot, Social.SocialRules.PlayerKey(p.PlayerId), p.Name, p.Slot, p.Slot == 0, T);
        RunJournal.Touch();
    }

    /// <summary>The run's balance mode and blind flag (the host's rules; they can come in after the run started).</summary>
    private void Balance()
    {
        var balance = CoopHostRules.Current?.Balance;
        if (balance == null || string.IsNullOrEmpty(balance.Mode) || (balance.Mode == _coop.Balance && balance.Blind == _coop.Blind))
            return;
        _coop.Balance = balance.Mode;
        _coop.Blind = balance.Blind;
        RunJournal.Touch();
    }

    private void Room()
    {
        int room = _run.Maps.Count - 1;
        if (room < 0)
            return;
        if (room != _room)
        {
            if (_room >= 0)
                CountRoom(_room);
            _room = room;
            _roomDealt = RunJournal.DealtSoFar;
            var map = _run.Maps[room];
            _coop.Add(CoopEvent.Entered(room, map.T - _run.StartPlay, map.Chapter, map.Stage, map.StageName, map.Map, map.Type));
            _coop.Rooms = Math.Max(_coop.Rooms, room + 1);
            RunJournal.Touch();
            _sendSoon = true;
        }
        else
            CountRoom(room);
    }

    /// <summary>This player's numbers in the room (its own game's count).</summary>
    private void CountRoom(int room)
    {
        if (room < 0 || room >= _run.Maps.Count || _coop.Part(_coop.Self) is not { } mine)
            return;
        var map = _run.Maps[room];
        var r = mine.RoomOf(room);
        double dealt = room == _room ? Math.Max(0, RunJournal.DealtSoFar - _roomDealt) : r.Dealt;
        if (r.Dealt == dealt && r.Taken == map.Lost && r.Hits == map.Hits && r.Kills == map.Kills)
            return;
        r.Dealt = dealt;
        r.Taken = map.Lost;
        r.Hits = map.Hits;
        r.Kills = map.Kills;
        RunJournal.Touch();
    }

    /// <summary>A boss fell (this game's run counted it): the fight with everyone's damage in the room (the board).</summary>
    private void Bosses()
    {
        var bosses = _run.Events.Where(e => e.Kind == RunEvents.Boss).ToList();
        if (bosses.Count <= _bosses)
            return;
        var shares = CoopDamageBoard.Current?.Players()
            .Where(p => p.Share != null)
            .Select(p => new CoopShare { Player = p.Slot, Dealt = p.Share.RoomTotal })
            .ToList();
        foreach (var boss in bosses.Skip(_bosses))
        {
            int seconds = _room >= 0 && _room < _run.Maps.Count ? _run.Maps[_room].Seconds : 0;
            _coop.Add(new CoopEvent
            {
                Kind = CoopEvents.Boss, Room = _room, T = boss.T - _run.StartPlay, Id = boss.Id, Name = boss.Name,
                Value = seconds, Shares = shares,
            });
        }
        _bosses = bosses.Count;
        RunJournal.Touch();
    }

    // ------------------------------------------------------------------ from the co-op systems

    /// <summary>Every game applies the host's revive events (CoopRevive.Apply).</summary>
    public void Revive(in ReviveMessage m)
    {
        if (!Recording)
            return;
        switch (m.Event)
        {
            case Rules.ReviveEventKind.Downed:
                _coop.Add(CoopEvent.Downed(_room, T, m.Slot, !m.CanBeRevived));
                break;
            case Rules.ReviveEventKind.Revived:
                _coop.Add(CoopEvent.Revived(_room, T, m.Slot, m.BySlot, m.HealthFraction));
                break;
            case Rules.ReviveEventKind.ReturnedAtClear:
                _coop.Add(CoopEvent.Returned(_room, T, m.Slot, m.HealthFraction));
                break;
            default:
                return;
        }
        RunJournal.Touch();
    }

    /// <summary>A door vote is over (every game sees the host's resolved state once or more: kept once per room).</summary>
    public void Door(DoorVoteMessage state)
    {
        if (!Recording || !state.Resolved || _coop.Events.Any(e => e.Kind == CoopEvents.Door && e.Room == _room))
            return;
        _coop.Add(CoopEvent.DoorResult(_room, T, state.Votes, state.Door, state.CoinFlip, state.TimedOut, state.Chance));
        RunJournal.Touch();
    }

    private void OnJoined(RosterEntry player)
    {
        if (!Recording)
            return;
        // castle-only co-op (J): in a run a player comes back only into their kept slot
        bool known = _coop.Player(player.Slot) is { } p && p.PlayerId == Social.SocialRules.PlayerKey(player.PlayerId);
        if (known)
        {
            _coop.Add(new CoopEvent { Kind = CoopEvents.Rejoin, Room = _room, T = T, Player = player.Slot });
            RunJournal.Touch();
        }
        _sendSoon = true; // the newcomer gets this game's part
        _nextSend = 0;
    }

    private void OnLeft(RosterEntry player, LeaveReason why)
    {
        if (!Recording)
            return;
        string how = why switch
        {
            LeaveReason.Goodbye => "quit",
            LeaveReason.Kicked => "kicked",
            _ => "timeout",
        };
        _coop.Add(new CoopEvent { Kind = CoopEvents.Left, Room = _room, T = T, Player = player.Slot, How = how });
        RunJournal.Touch();
    }

    private void OnEnding(RunRecord run)
    {
        if (run != _run || _coop == null || run.Coop != _coop)
            return;
        if (_room >= 0)
            CountRoom(_room);
        _coop.Add(CoopEvent.RunEnd(_room, Math.Max(0, run.EndPlay - run.StartPlay), run.Result));
        _coop.Result = run.Result;
        _coop.Ended = run.Ended;
        _coop.Rooms = Math.Max(_coop.Rooms, run.Maps.Count);
        Send(0);
        // one line for the players' run logs (0.18.0 test): what the record holds at the end; the teammates' final
        // parts come right after (see OnPart's "final part" line)
        int parts = _coop.Players.Count(p => _coop.Part(p.Slot)?.Run != null);
        Plugin.Log.LogInfo($"[Coop] run history: run {_coop.Id} ended ({run.Result}, {_coop.Rooms} rooms, slot {_coop.Self}): "
            + $"{parts}/{_coop.Players.Count} parts, {_coop.Events.Count} events, balance {(_coop.Balance.Length > 0 ? _coop.Balance : "?")}{(_coop.Blind ? " (blind)" : "")}");
    }

    // ------------------------------------------------------------------ the parts

    private void Send(double now)
    {
        _sendSoon = false;
        _nextSend = now + SendSeconds;
        if (_coop == null || _coop.Self < 0 || _session.Roster.Count < 2)
            return;
        var part = _coop.OwnPart(_run);
        CoopRunMessages.Write(_writer, _coop.Id, part.ToJson());
        _session.Broadcast(MessageType.CoopRunPart, _writer, Delivery.Reliable);
        CoopTrace.Write("run-part-sent", what: _coop.Id + " v" + part.Version, amount: _writer.Length);
    }

    private void OnPart(GameMessage message, NetReader payload)
    {
        if (!CoopRunMessages.Read(payload, out string id, out string json) || CoopPart.FromJson(json) is not { } part)
        {
            Plugin.Log.LogWarning("[Coop] run history: a teammate's part could not be read");
            return;
        }
        part.Slot = message.FromSlot; // the session says who sent it
        bool merged = RunJournal.MergeCoopPart(id, part);
        if (!merged)
            _pending[part.Slot] = (id, part); // this game's record of the run isn't there yet
        CoopTrace.Write("run-part-got", what: id + " v" + part.Version + (merged ? "" : " (kept for later)"), slot: part.Slot);
        if (part.Run != null && part.Run.Result != RunResult.InProgress)
            Plugin.Log.LogInfo($"[Coop] run history: slot {part.Slot}'s final part v{part.Version} ({part.Run.Result}, end numbers "
                + $"{(part.Run.Numbers.ContainsKey(RunNumbers.Kills) ? "yes" : "no")}) {(merged ? "merged" : "kept for later")}");
    }
}
