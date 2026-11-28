# Night log 2026-11-28 (unattended work session: 0.17.4 from every log since 0.17.3)
Running log, updated after every step, so an auto-compaction or a new session loses nothing.
Decisions Claude made for Umut are marked **[DECISION]**: Umut may change any of them.
The previous night log (2026-11-24, 0.17.1) is in git (cc68f96).

## Setup (read first when resuming)
- Plan (Umut's words, 00:40): "start the /night-shift. Continue working on the logs, on the bugfixes, plannings and
  whatever else is going on in this current session until you hit around 95% usage. Check the monitor 2 for usage.
  And then prepare a handover for tomorrow to continue in case you dont finish everything. Lastly shut down the PC."
  Earlier (00:20): go through EVERY run log (82 runs) and every ticket since 0.17.3, in-depth, fix all that can be
  noticed; mark logs as checked + the Usefulness check (board.py --mark-file); halves whose other side landed under
  another key: find out why and fix (his idea: one run ID per run that every player puts in its logs).
- Evidence and status of every item: C:/Users/Umut/SkulModding/Reports/FINDINGS_2026-11-28.md (A = Umut's run +
  tickets, T = Tythos, S = SirG, E = error groups). Marks waiting to be posted: Reports/marks_2026-11-28.json.
  Scratch scripts (index, errors, kinds, census, aggro, scan): the session scratchpad (lost on reboot; rebuildable).
- Technical step log: docs/COOP_LOG.md step 74.
- Watcher: night-check.ps1 (skill night-shift), screen.txt = main (Umut's monitor 2), watchdog.txt = 60.
- Stop rule (Umut): Session about 95 %, then handover + shutdown. Weekly is fresh (4 %).
- Usage readings: 00:20 S 1 % / W 0 %; 00:44 S 31 % / W 4 %.

## Queue
1. T3/T5 client-made strays (Cannoneer, Recharge, LooseSubject, StickySubject splits): a client-side net at the wave
   attach + the on-death spawns of puppets.
2. Shared run ID for run logs (Umut's idea): the host's run start names the key; rejoins keep it.
3. T8 full-screen attacks (PlayerAttack reads the target only): prefab scan done, decide per use.
4. T4 Rebone swap, E1 SkulHeadController NRE; T1 kill counts; T2 dark skills on enemy health; T9 join mid-run gear;
   T10/T11 ch4 adventurer teleport, Dark Skul loot wait, blocked rooms + F6; A7 lantern puzzle; A9 name clip;
   A10 castle HP; A11 Genie opacity; S1 Pause.Controls NRE; E2-E10 error groups.
5. Tythos QoL: cooldown number (no "x 秒", smaller); DR score recap for normal runs (plan); Daily quests (plan).
6. Balance: early HP lower, late HP higher (plan + maybe a curve setting).
7. Translations of every new text (10 languages), tests, deploy Debug build, start check, docs, marks posted.

## Steps (newest last)
Before the night (00:20-00:44, COOP_LOG 74 a): board.py retry on 429 (ba688d7); A1 DM level after rejoin, A4 room
node after a catch-up, A5 items after a revive (#7), A8 down through a drop (#10 #11), A12 report limit 50/h
(89617da); A2 run log pauses through a rejoin, A3 stale Steam connection (9e14849); A6 damage board through a rejoin
(#8) + TQ1 combat log clears each run (f31497b); T7 aggro off a downed player for adventurers (3bfa0f8).
1. 00:44-00:51 T3/T5 client-made strays (1177144): the 82 logs show Cannoneer, Recharge, LooseSubject, StickySubject S/M
   and Servants unbound on CLIENTS only (census), beside the host's bound summon of the same; one client hit landed on
   both (023f81c4 t 5006). Causes: dark ability / lab tube (MonsterSpawner) / ServantPrison / death splits run on the
   client too; all end in waveContainer.Attach -> client net removes an attach the host did not send when the name is
   one the host shares as a summon (seed list + every host summon name). **[DECISION]** only those names (the First
   Hero's orbs, Leiana's walls, fire zones are attacks the host doesn't share: removing would hide them; traced once
   per name as client-attach). Untested in game. Morning: next logs should show stray-removed rows and no
   hit-unbound for these names.
2. (same span) Shared run id (61b8d26, Umut's idea): the host makes an id per run (new seed), sends it as an optional tail of
   every HostRoom (old readers stop before it), every side keys its run log with it (run-<16 hex>), also after a late
   join or a rejoin. Test: round trip + key rule.
3. (same span, logged 00:51) Why halves had no partner (002b06d): of 111 run segments named in the uploaded LogOutputs, 7 never reached the
   server: 5 = UBDuck's rejoin pieces (fixed before), 李逍遥CHEN's 105-room host run (Ask kept only the newest pending
   run; the next 1-room run replaced it) and wwke's 5-room piece (upload "Failed to receive data", no retry). Now: the
   newest 4 pending runs all go at Yes; a broken upload tries twice more (60 s, 120 s). The other halves: the partner
   never sent (setting No / Not now, or no SkulInsight run-log answer), nothing lost on our side.
   Usage 00:51: Session 37 %, Weekly 5 %.
4. 00:51-00:59 T4 + E1 (7da5b22, 76d1eb2): the game keeps ONE thrown head for everyone (SkulHeadToTeleport.instance,
   set in OnEnable), so with a teammate copy throwing heads Rebone took a player to the teammate's head (swap) and the
   copy's Rebone despawned this player's head. In co-op, Rebone and its "head is out" check use the newest head the
   user threw. E1: SkulHeadController.LateUpdate NRE swallowed (22,120x on wwke's side). Untested in game. Morning:
   two Little Bones, Rebone at once: each lands at their own head.
5. S1 (game bug, 9f3...: see git log "pause menu's Controls"): the Controls page subscribes to keyboard/controller
   changes on every open and never unsubscribes; old pages then threw (SirG's set_interactable NRE, 14,673 "Controls
   is inactive", 5,273 Dialogue.Focus NREs). Unsubscribe on close + before subscribing.
6. A9 (44806a7): HUD rows name / numbers in own columns (name shrinks to 12, then "..."). A10 (see git log "castle
   ends the run"): after everyone fell the castle counted as a calm room and stood everyone up with 10 % AFTER the
   game's reset (Umut's 16/150); IsRunOver never ended. ReviveRules.NewRun in a castle, no room-start return after
   run over; clients drop downs in a castle. Test added.
7. Translations of ClearEachRun (10 languages, 1cb2734). Marks posted to the server (12 items); [DECISION] the server
   REPLACES a mark, so marks of 11-24 are merged in first (2db149d9 restored; helper seeds from marks_2026-11-24).
8. Full tests 1281 green after two fixes the tests found (unguarded hook, ambiguous Rebone target). Debug build
   deployed 00:59 (game not running). Start check NOT run (no game at night): morning todo before any package.
9. T1 (2d545f8): a teammate's boss / adventurer kill runs every player's on-kill effects (host in SendDied, clients
   in CreditKill). **[DECISION]** bosses + adventurers only (normal enemies would fire every on-kill heal for all).
10. TQ3 (d3a304a): cooldown ticker shows only the number by default (setting Cooldown Ticker/ShowSecondsUnit, 10
    languages), largest size 30 (was 40). **[DECISION]** default off = Tythos's wish; minutes keep "2m+".
11. Specs for what needs a game look or Umut's choice: docs/coop/SPECS_0.17.4.md (T2 KingSlayer on clients, T8, T9,
    T10/T11, A7, A11, balance curve, recap for normal runs, daily quests). E6 check: 0.17.3's inscription fix holds
    (3 single lines left are another path: E6b DropFragments).
12. All 82 runs + 5 tickets marked on the server (48 with findings; Usefulness tab fed). CHANGELOG 0.17.4 draft,
    review queue 29, ROADMAP, COOP_LOG 74 b, FINDINGS statuses.

13. After the first wrap-up, on (Umut: "until around 95 %"): START HERE + memory note; A11 (fde7316): the Genie's
    dash runs 4 SummonOperationRunners (the pink clones, found with an offline bundle scan); a copy's runners now
    fade to the teammate opacity (untested). Balance measured from all host traces: DM ch1 rooms take 1.5x as long per
    multiplier unit as ch4; players mostly use the slider's max x4.5 (Tythos's 4p run x7.88). Curve numbers in SPECS.
    **[DECISION]** curve not built tonight: clients scale their puppets' max health too, so the switch must travel in
    the host-rules message (a protocol change for a fresh session).

## End of the night (01:13, Session ~76 %, Weekly ~10 %; last commit see git log)
Stopped at about 76 % on purpose: every open item left needs the game (T2 trace, T10/T11, A7 room prefab + test),
Umut's choice (T9, balance curve default) or Tythos's answer (T6, T8). Blind code for those would cost more later.

## Decisions made tonight (Umut: change any of them)
1. Stray net removes only client-made enemies whose names the host shares as summons (attacks like the First Hero's
   orbs stay; else they would vanish on the client).
2. T8 (full-screen attacks) not changed blind: ask Tythos which move.
3. Boss + adventurer kills count for every player; normal enemies stay with the killer.
4. Cooldown numbers without unit by default (setting to turn it back on).
5. Combat log clears at each new run by default (setting Combat Log/ClearEachRun).
6. A down survives a broken line; if the rejoin fails, the player stands up with the room-clear health (as before).
7. Run logs: the host's shared run id is the key; older hosts fall back to the old key.
8. The server replaces a mark: earlier marks are merged into new ones (board marks of 11-24 kept).
9. T2 no blind fix (trace first); T9 waits for Umut's choice.
10. Balance curve: numbers measured, not built (needs a host-rules field); Umut decides the default.

## Morning todos for Umut
1. Read the morning message in the chat (same list). The Debug build of all fixes is deployed in the game folder.
2. Co-op hand test with a friend (both on this build: friend package or the deployed DLL), what should happen:
   a. go down, get revived: items work again (an item with a visible effect);
   b. down until the room is cleared, then the downed player loses the connection and comes back: still down, a head
      on the floor, no standing copy at 0 HP on the others' screens;
   c. everyone down: back in the castle with FULL health;
   d. a rejoin in a Dark Mirror run: the log says "Dark Mirror level 10 (the host's)" again; one run log key;
   e. two Little Bones: Rebone at the same time, each lands at their own head;
   f. a long name in the team list: numbers stay left of the bar;
   g. a new run: the combat log starts empty; cooldown icons show only numbers;
   h. chapter 3 lab rooms and dark elites with Cannoneer / shrines: same enemy count on both games;
   i. a boss kill by the friend: your kill-count item counts it.
   Claude reads afterwards: both games' run logs (board.py) and LogOutput: stray-removed, down-kept, down-rejoined,
   kill-shared, abilities-kept rows.
3. Ask Tythos (message ready in the chat): which full-screen attack hit only one player (T8), which effects stayed
   after a run (T6, a screenshot helps), and whether a late joiner should start fresh or keep the old character (T9).
4. Decisions above: change any you disagree with.
