// Tests/HeadlessSelfTest.Throwers.cs
//
// PURPOSE: Self-test phases for the ranged soldiers whose aim state checks the game's range in their own code (2.12.2,
//          Nexus bug report 2026-11-16: "The range on fire throwers or ambushers does not work, they just bug out and
//          tweak"): the Fire Thrower, the Bedouin Ambusher and the Slinger. First part of the engines stage, so it runs in
//          the full run, with "-cdt-selftest-only engines" and with "-cdt-selftest-only engage" (test_headless.ps1 -Only
//          engage), before the engine phases.
//
// WHAT IT DOES (editor map; player 1 owns the shooter, player 2 the target; one map row per phase so fire left on the
// ground by an earlier phase cannot touch a later target; rows are picked from the map: flat, the same tile flags as the
// shooter's tile and no building for 2 tiles beyond the farthest rung, 3 tiles wide, because the throw state checks line of
// sight over the terrain (RVA 0xA06F0); in run-20261210-142854 every Slinger on rows 352-344 reached its throw state and
// never threw):
//   For each phase the setting is applied through the Units-file path (UnitRanges.ApplyAttackRange / ApplyEngageRange),
//   or, for the "2.12.1 code" phases, the way 2.12.1 applied AttackRange (the Script Extender's AttackRange plus
//   EngageDistancePatch's engage scaling, no aim-range code). At each rung (distances in ThrLadder*, from 4 tiles above
//   the setting down) a fresh shooter, alone for ThrIdleTicks (a just-spawned unit can carry its slot's old state, and its
//   nearest-enemy distance is not computed yet: in run-20261210-145032 a Fire Thrower with EngageRange 16 threw at 21
//   tiles), then a pinned enemy Pikeman; up to ThrRungTicks per rung (650: an idle thrower looks for a target only about
//   every 200 to 230 ticks, and a look can miss one in range; with 400 ticks run-20261212-164201 had one useful look
//   per rung and read 21 for 22 and 33 for 34). Measured every frame:
//   aim starts (the shooter's state +0x918 becoming 4, the aim state whose range check the fix rewrites), throw-state
//   entries (6), the states seen, tiles moved, a trace of state changes (ticks into the rung: state / target unit +0x99C /
//   target kind +0x9F4 / tile x / nearest-enemy distance +0x8FE in world units), and new projectiles fired by the shooter. The first rung with a throw gives the first throw; its distance
//   is the shooter-target distance when the projectile appears. Then up to ThrDamageTicks for damage on that target (a
//   note: pots and stones scatter). An aim dropped is state 4 -> 0 (the aim's range check failed); a rung with
//   ThrStuckAims or more is the reported "bug out and tweak" (acquired, dropped by the aim state, acquired again). An aim
//   completed is state 4 -> 5 (wind-up). In the throw state the animation index, frame, frame-step flag and pose are
//   recorded, and each rung without a throw notes the target's health.
//   Checks: the game-range controls, the fixed phases' first-throw distance (min(EngageRange, AttackRange)), no rung
//   with ThrStuckAims dropped aims in the fixed phases, and the clamp of an AttackRange above 127 (Fire Thrower). A unit
//   that does not throw in its game-range phase (the Slinger in run-20261210-152341: the throw state ends without a
//   projectile at every distance, with the Tweaker's values equal to the game's; GitLab #37) is judged on the first rung with a
//   completed aim instead, and the throw check is a SKIP note. With EngageRange below AttackRange (Fire Thrower 22 / 16)
//   the first throw is a note, not a check: it came at 16 tiles in two runs and at 21 in two others (GitLab #38). The
//   2.12.1-code phases are notes (the before measurement).
//
// IMPORTANT FOR AI AGENTS:
// - Game record offsets as in HeadlessSelfTest.Engines.cs (GU16 = game offset of the unit record); BeginEngines has
//   checked that layout before this part starts.
// - The Bedouin Ambusher has no EngageRange setting (EngageDistancePatch finds no engage constant in its update), so its
//   EngageRange phases are not run.
//
using System;
using System.Collections.Generic;
using System.Linq;
using CrusaderDETweaker.Config.Toml.Units.Properties;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace CrusaderDETweaker.Tests
{
    internal sealed partial class HeadlessSelfTest
    {
        private const int ThrX = 340, ThrY0 = 388, ThrYMin = 240, ThrRowStep = 4, ThrRungTicks = 650, ThrDamageTicks = 400, ThrStuckAims = 2;
        private const int ThrAimState = 4, ThrThrowState = 6, ThrSettleTicks = 1, ThrIdleTicks = 60, ThrTraceMax = 18;
        // Raised AttackRange (about twice the game's 11 / 22) and the Fire Thrower's EngageRange below and above it.
        internal const int ThrRaised = 22, SlingRaised = 34, ThrEngageLow = 16, ThrEngageHigh = 30, ThrClampAsked = 200;
        // Every expected first-throw distance and the tile above it are rungs.
        private static readonly int[] ThrLadder11 = { 26, 23, 22, 21, 17, 16, 15, 12, 11, 10, 8 };
        private static readonly int[] ThrLadder22 = { 38, 35, 34, 33, 28, 23, 22, 21, 16 };

        private sealed class ThrPhase
        {
            internal string Name;
            internal eChimps Unit;
            internal int Game, Attack, Engage;   // Attack / Engage 0 = -1 in the file
            internal bool OldCode;               // 2.12.1: Script Extender AttackRange + engage scaling only
            internal int[] Ladder;
            internal int Expected;               // first-throw rung (0 for the 2.12.1-code phases: notes)
            internal int Row, HitAt = -1, ShotTick, MaxAimsNoThrow, AimsTotal, HitMoved, MaxDrops, AimDoneAt = -1;
            internal bool Damaged, Skipped;
            internal double ShotDistance;
            internal string Setting = "", Detail = "not run";
            internal readonly List<string> Rungs = new List<string>(), Projectiles = new List<string>();
        }

        private List<ThrPhase> _thr;
        private bool _thrActive;
        private int _tIdleUntil;
        private int _tIdx = -1, _tRung, _tShooter, _tTarget, _tTargetHp, _tRungTick, _tStartX, _tStartY, _tLastX, _tLastY;
        private int _tAims, _tDrops, _tThrowStates, _tSteps, _tMoved, _tPrevState = int.MinValue;
        private readonly List<string> _tS6 = new List<string>();
        private bool _tSettled;
        private readonly SortedSet<int> _tStates = new SortedSet<int>();
        private readonly List<string> _tTrace = new List<string>();
        private string _tClamp;
        private bool _tClampOk;

        private static string ThrName(eChimps t) => t == eChimps.CHIMP_TYPE_ARAB_GRENADIER ? "Fire Thrower" : t == eChimps.CHIMP_TYPE_BEDOUIN_AMBUSHER ? "Bedouin Ambusher" : "Slinger";

        private void StartThrowers(float now)
        {
            _thrActive = true;
            _thr = new List<ThrPhase>();
            Note("Thrower aim ranges (2.12.2, Nexus report 2026-11-16): " + string.Join("; ", EngineRangePatch.Soldiers.Select(u =>
                $"{ThrName(u)}: game AttackRange {UnitRanges.GameAttackTiles(u)}, aim range code {EngineRangePatch.Describe(u)}, " +
                $"EngageRange {(UnitRanges.SupportsEngage(u) ? (EngageDistancePatch.TryGetGameTiles(u, out int e) ? e + " tiles (game)" : "?") : "not a setting")}")));
            foreach (eChimps u in EngineRangePatch.Soldiers)
                Check($"{ThrName(u)} aim range code found ({UnitRanges.GameAttackTiles(u)} tiles)", EngineRangePatch.Supports(u), EngineRangePatch.Describe(u));

            const eChimps fire = eChimps.CHIMP_TYPE_ARAB_GRENADIER, amb = eChimps.CHIMP_TYPE_BEDOUIN_AMBUSHER, sling = eChimps.CHIMP_TYPE_ARAB_SLINGER;
            AddThr(fire, 0, 0, false, ThrLadder11);
            AddThr(fire, ThrRaised, 0, true, ThrLadder11);
            AddThr(fire, ThrRaised, 0, false, ThrLadder11);
            AddThr(fire, 0, ThrEngageLow, false, ThrLadder11);
            AddThr(fire, ThrRaised, ThrEngageLow, false, ThrLadder11);
            AddThr(fire, ThrRaised, ThrEngageHigh, false, ThrLadder11);
            AddThr(amb, 0, 0, false, ThrLadder11);
            AddThr(amb, ThrRaised, 0, true, ThrLadder11);
            AddThr(amb, ThrRaised, 0, false, ThrLadder11);
            AddThr(sling, 0, 0, false, ThrLadder22);
            AddThr(sling, SlingRaised, 0, true, ThrLadder22);
            AddThr(sling, SlingRaised, 0, false, ThrLadder22);
            if (!UnitRanges.SupportsEngage(amb))
                Note("Bedouin Ambusher: no EngageRange phases (EngageRange is not a setting for it: no engage constant found in its update), only AttackRange");
            AssignThrowerRows();
            _tIdx = -1;
            NextThrPhase(now);
        }

        private void AddThr(eChimps unit, int attack, int engage, bool oldCode, int[] ladder)
        {
            int game = UnitRanges.GameAttackTiles(unit);
            int expected = oldCode ? 0 : Math.Min(attack > 0 ? attack : game, engage > 0 ? engage : int.MaxValue);
            string name = $"{ThrName(unit)}, " + (attack == 0 && engage == 0 ? $"game ranges ({game})"
                : $"AttackRange {(attack > 0 ? attack.ToString() : "-1")} / EngageRange {(engage > 0 ? engage.ToString() : "-1")}{(oldCode ? ", 2.12.1 code" : "")}");
            _thr.Add(new ThrPhase { Name = name, Unit = unit, Game = game, Attack = attack, Engage = engage, OldCode = oldCode, Ladder = ladder,
                                    Expected = expected, Row = ThrY0 - ThrRowStep * _thr.Count });
        }

        /// <summary>One clear, flat map row per phase (see the header); rows a phase cannot use are noted with the first reason.</summary>
        private void AssignThrowerRows()
        {
            int span = _thr.Max(p => p.Ladder[0]) + 2;
            var rows = new List<int>();
            var rejected = new List<string>();
            int last = int.MaxValue;
            for (int y = ThrY0; y >= ThrYMin && rows.Count < _thr.Count; y--)
            {
                if (last - y < ThrRowStep) continue;
                string why = ThrowerRowProblem(y, span);
                if (why == null) { rows.Add(y); last = y; }
                else if (rejected.Count < 10) rejected.Add($"{y}: {why}");
            }
            for (int i = 0; i < _thr.Count && i < rows.Count; i++) _thr[i].Row = rows[i];
            Note($"Thrower rows (x {ThrX} to {ThrX + span}, flat, shooter-tile flags, no building): {string.Join(", ", rows)}" +
                 (rows.Count < _thr.Count ? $"; only {rows.Count} found, the other phases keep rows {string.Join(", ", _thr.Skip(rows.Count).Select(p => p.Row))}" : "") +
                 $"; first rows passed over: {string.Join("; ", rejected)}");
        }

        private static string ThrowerRowProblem(int y, int span)
        {
            var tiles = GameTileManagerAPI.Instance;
            int id0 = tiles.GetTileId(ThrX, y);
            byte h0 = tiles.GetTileHeight(id0);
            TilePropertyFlag f0 = tiles.GetTilePropertyFlag(id0);
            for (int dy = -1; dy <= 1; dy++)
                for (int x = ThrX - 1; x <= ThrX + span; x++)
                {
                    int id = tiles.GetTileId(x, y + dy);
                    if (tiles.GetTileHeight(id) != h0) return $"height {tiles.GetTileHeight(id)} at {x},{y + dy} (shooter tile {h0})";
                    if (tiles.GetTilePropertyFlag(id) != f0) return $"tile flags 0x{(uint)tiles.GetTilePropertyFlag(id):X} at {x},{y + dy} (shooter tile 0x{(uint)f0:X})";
                    if (tiles.GetTileBuildingId(id) != 0) return $"building {tiles.GetTileBuildingId(id)} at {x},{y + dy}";
                }
            return null;
        }

        private void ResetThrowerRanges()
        {
            foreach (eChimps t in EngineRangePatch.Soldiers) { UnitRanges.ResetAttackRange(t); UnitRanges.ResetEngageRange(t); }
        }

        private void CleanThrRung()
        {
            var units = GameUnitManagerAPI.Instance;
            if (_tShooter > 0) { DeleteProjectilesOf(new[] { _tShooter }); units.DeleteUnitSafe(_tShooter); }
            if (_tTarget > 0) units.DeleteUnitSafe(_tTarget);
            _tShooter = _tTarget = 0;
        }

        private void NextThrPhase(float now)
        {
            CleanThrRung();
            if (_tIdx >= 0)
            {
                var done = _thr[_tIdx];
                Note($"Thrower phase '{done.Name}': {done.Detail}; rungs (tiles: outcome): {string.Join("; ", done.Rungs)}; projectiles seen: {string.Join(", ", done.Projectiles)}");
            }
            ResetThrowerRanges();
            if (++_tIdx >= _thr.Count) { CheckThrowerClamp(); ReportThrowers(); _thrActive = false; return; }
            var p = _thr[_tIdx];
            _deadline = now + 600;
            var units = GameUnitManagerAPI.Instance;
            if (p.Attack > 0)
            {
                if (p.OldCode)
                {
                    // 2.12.1: the Script Extender's AttackRange plus the engage scaling, nothing in the aim state.
                    units.SetUnitAttackRange(p.Unit, p.Attack);
                    EngageDistancePatch.SetAttackTiles(p.Unit, p.Attack, p.Game);
                }
                else UnitRanges.ApplyAttackRange("AttackRange", p.Unit, p.Attack);
            }
            if (p.Engage > 0)
            {
                if (!UnitRanges.SupportsEngage(p.Unit)) { p.Skipped = true; p.Detail = $"SKIP EngageRange is not a setting for {ThrName(p.Unit)}"; NextThrPhase(now); return; }
                UnitRanges.ApplyEngageRange(p.Unit, p.Engage);
            }
            EngageDistancePatch.TryGetCurrentWorld(p.Unit, out int engage);
            p.Setting = $"Script Extender AttackRange {units.GetUnitAttackRange(p.Unit)}, engage {(engage > 0 ? engage + " world units" : "game code (no setting)")}, aim range code {EngineRangePatch.Describe(p.Unit)}";
            Note($"Thrower phase '{p.Name}': {p.Setting}; row y {p.Row}");
            int top = Math.Max(p.Attack, p.Game) + 4;
            _tRung = Math.Max(0, Array.FindIndex(p.Ladder, d => d <= top));
            SpawnThrRung(p);
        }

        /// <summary>The shooter first, alone for ThrIdleTicks (an idle unit, no enemy near); ThrowersTick then places the target.</summary>
        private void SpawnThrRung(ThrPhase p)
        {
            _tShooter = Spawn(p.Unit, ThrX, p.Row, 1);
            _tTarget = 0;
            _tIdleUntil = global::Director.instance.getSimTickCount() + ThrIdleTicks;
        }

        private void PlaceThrTarget(ThrPhase p, int tick)
        {
            var units = GameUnitManagerAPI.Instance;
            int d = p.Ladder[_tRung];
            int idleState = GU16(_tShooter, 0x918);
            _tTarget = Spawn(eChimps.CHIMP_TYPE_PIKEMAN, ThrX + d, p.Row, 2);
            Pin(_tTarget);
            _tTargetHp = units.GetCurrentHealth(_tTarget);
            var at = units.GetCurrentLocalTilePosition(_tShooter);
            _tStartX = _tLastX = at.X; _tStartY = _tLastY = at.Y;
            _tAims = _tDrops = _tThrowStates = _tSteps = _tMoved = 0;
            _tS6.Clear();
            _tPrevState = int.MinValue;
            _tSettled = false;
            _tStates.Clear();
            _tTrace.Clear();
            _tTrace.Add($"ids {_tShooter}->{_tTarget} shooter x{at.X} s{idleState} after {ThrIdleTicks} idle ticks");
            _tRungTick = tick;
            SnapshotProjectiles();
        }

        /// <summary>One frame of the thrower part; true when all its phases are done.</summary>
        private bool ThrowersTick(float now)
        {
            if (!_thrActive) return true;
            var units = GameUnitManagerAPI.Instance;
            var p = _thr[_tIdx];
            int tick = global::Director.instance.getSimTickCount();
            if (_tTarget == 0)
            {
                if (tick < _tIdleUntil) return false;
                PlaceThrTarget(p, tick);
                return false;
            }
            int state = GU16(_tShooter, 0x918);
            var s = units.GetCurrentLocalTilePosition(_tShooter);
            int d = p.Ladder[_tRung];
            if (!_tSettled)
            {
                // Count from the tick after the target is placed.
                if (tick - _tRungTick < ThrSettleTicks) return false;
                _tSettled = true;
                _tStartX = _tLastX = s.X; _tStartY = _tLastY = s.Y;
            }
            if (state != _tPrevState)
            {
                if (state == ThrAimState) _tAims++;
                if (state == ThrThrowState) _tThrowStates++;
                // Aim dropped (the range check at the end of the aim failed: state 4 -> 0) or completed (4 -> 5, wind-up).
                if (_tPrevState == ThrAimState && state == 0) _tDrops++;
                if (_tPrevState == ThrAimState && state == ThrAimState + 1 && p.AimDoneAt < 0) p.AimDoneAt = d;
                _tPrevState = state;
                _tStates.Add(state);
                if (_tTrace.Count < ThrTraceMax) _tTrace.Add($"t{tick - _tRungTick}:s{state}/u{GU16(_tShooter, 0x99C)}/k{GU16(_tShooter, 0x9F4)}/x{s.X}/n{GU16(_tShooter, 0x8FE)}");
            }
            // Throw state: animation index +0x908, frame +0x6A0, frame-advanced flag +0x6A8, pose +0x9E2.
            if (state == ThrThrowState && _tS6.Count < 10)
                _tS6.Add($"t{tick - _tRungTick}:i{GU32(_tShooter, 0x908)}f{GU32(_tShooter, 0x6A0)}st{GU32(_tShooter, 0x6A8)}v{GU16(_tShooter, 0x9E2)}");
            if (s.X != _tLastX || s.Y != _tLastY) { _tSteps++; _tLastX = s.X; _tLastY = s.Y; }
            _tMoved = Math.Max(_tMoved, Math.Max(Math.Abs(s.X - _tStartX), Math.Abs(s.Y - _tStartY)));

            if (p.HitAt < 0)
            {
                // A projectile fired by this shooter (ProjectileType.None never matches a live projectile's type).
                int shots = NewShots(_tShooter, ProjectileType.None, p.Projectiles);
                if (shots > 0)
                {
                    var t = units.GetCurrentLocalTilePosition(_tTarget);
                    p.HitAt = d;
                    p.HitMoved = _tMoved;
                    p.ShotTick = tick;
                    p.ShotDistance = Math.Sqrt((double)(t.X - s.X) * (t.X - s.X) + (double)(t.Y - s.Y) * (t.Y - s.Y));
                    p.AimsTotal += _tAims;
                    p.MaxDrops = Math.Max(p.MaxDrops, _tDrops);
                    p.Rungs.Add($"{d}: threw after {tick - _tRungTick} ticks, {_tAims} aim start(s), {_tDrops} aim(s) dropped, moved {_tMoved} tile(s), {p.ShotDistance:0.#} tiles apart at the throw; trace {string.Join(" ", _tTrace)}");
                    p.Detail = $"first throw {p.ShotDistance:0.#} tiles from the target (placed {d} tiles away{(_tMoved > 0 ? $", the shooter moved {_tMoved} tile(s)" : "")})";
                    return false;
                }
                if (tick - _tRungTick < ThrRungTicks) return false;
                p.AimsTotal += _tAims;
                p.MaxAimsNoThrow = Math.Max(p.MaxAimsNoThrow, _tAims);
                p.MaxDrops = Math.Max(p.MaxDrops, _tDrops);
                p.Rungs.Add($"{d}: no throw in {ThrRungTicks} ticks, {_tAims} aim start(s), {_tDrops} aim(s) dropped{(_tDrops >= ThrStuckAims ? " (OSCILLATES: aims and drops the target)" : "")}, " +
                            $"{_tThrowStates} throw-state entries, {_tSteps} step(s), moved {_tMoved} tile(s), states seen {string.Join("/", _tStates)}, " +
                            $"target health {_tTargetHp} -> {units.GetCurrentHealth(_tTarget)}; trace {string.Join(" ", _tTrace)}" +
                            (_tS6.Count > 0 ? $"; throw state (index, frame, frame step, pose) {string.Join(" ", _tS6)}" : ""));
                CleanThrRung();
                if (++_tRung >= p.Ladder.Length)
                {
                    p.Detail = $"no throw at any distance down to {p.Ladder[p.Ladder.Length - 1]} tiles";
                    NextThrPhase(now);
                }
                else SpawnThrRung(p);
                return false;
            }

            // After the first throw: damage on the same target?
            bool damaged = units.GetCurrentHealth(_tTarget) < _tTargetHp;
            if (damaged || tick - p.ShotTick > ThrDamageTicks)
            {
                p.Damaged = damaged;
                p.Detail += damaged ? $"; target damaged {tick - p.ShotTick} ticks after the throw" : $"; no damage within {ThrDamageTicks} ticks of the throw";
                NextThrPhase(now);
            }
            return false;
        }

        /// <summary>An AttackRange above 127 for a thrower: both the Script Extender's value and the aim range code become 127.</summary>
        private void CheckThrowerClamp()
        {
            const eChimps u = eChimps.CHIMP_TYPE_ARAB_GRENADIER;
            var units = GameUnitManagerAPI.Instance;
            UnitRanges.ApplyAttackRange("AttackRange", u, ThrClampAsked);
            int se = units.GetUnitAttackRange(u), code = EngineRangePatch.CurrentTiles(u);
            UnitRanges.ResetAttackRange(u);
            int seAfter = units.GetUnitAttackRange(u), codeAfter = EngineRangePatch.CurrentTiles(u);
            _tClampOk = se == EngineRangePatch.MaxTiles && code == EngineRangePatch.MaxTiles && seAfter == UnitRanges.GameAttackTiles(u) && codeAfter == seAfter;
            _tClamp = $"AttackRange {ThrClampAsked}: Script Extender {se}, aim range code {code}; after the reset: {seAfter} and {codeAfter} (game {UnitRanges.GameAttackTiles(u)})";
        }

        private void ReportThrowers()
        {
            foreach (var p in _thr.Where(x => !x.Skipped))
            {
                string rungs = string.Join("; ", p.Rungs);
                if (p.OldCode)
                {
                    Note($"Before the fix ({p.Name}): {(p.HitAt > 0 ? $"first throw {p.ShotDistance:0.#} tiles from the target (placed {p.HitAt})" : "no throw")}; most aims dropped in a rung: {p.MaxDrops}; {rungs}");
                    continue;
                }
                // A unit that does not throw at its game ranges in this setup either: the throw cannot be judged, the aim can.
                var gamePhase = _thr.FirstOrDefault(x => x.Unit == p.Unit && !x.OldCode && x.Attack == 0 && x.Engage == 0);
                if (gamePhase != null && gamePhase.HitAt <= 0 && !gamePhase.Skipped)
                {
                    Note($"SKIP {p.Name}: first throw from {p.Expected} tiles: the unit does not throw at its game ranges in this setup either " +
                         $"(throw state ends without a projectile; see the phase note)");
                    Check($"{p.Name}: the aim is completed (state 4 -> 5) first at {p.Expected} tiles", p.AimDoneAt == p.Expected,
                          $"first rung with a completed aim: {(p.AimDoneAt > 0 ? p.AimDoneAt.ToString() : "none")}; {rungs}");
                }
                else if (p.Engage > 0 && p.Attack > 0 && p.Engage < p.Attack)
                    // EngageRange below AttackRange: in 2 of 4 runs the first throw came at 21 instead of 16 tiles (GitLab #38).
                    Note($"MEASURED (not checked, GitLab #38) {p.Name}: first throw {(p.HitAt > 0 ? $"{p.ShotDistance:0.#} tiles" : "none")} (EngageRange {p.Engage}); {p.Detail}; {rungs}");
                else
                    // Judged on the distance when the projectile appears (a unit may step a tile before it throws).
                    Check($"{p.Name}: first throw from {p.Expected} tiles", p.HitAt > 0 && Math.Abs(p.ShotDistance - p.Expected) < 0.5 && p.HitAt >= p.Expected,
                          $"{p.Detail}; {rungs}");
                Note($"{p.Name}: {(p.HitAt <= 0 ? "no throw" : p.Damaged ? "the first throw damaged the target" : $"the first throw did not damage the target within {ThrDamageTicks} ticks (pots and stones scatter)")}");
                Check($"{p.Name}: no rung where it drops its aim {ThrStuckAims} or more times", p.MaxDrops < ThrStuckAims,
                      $"most aims dropped in a rung: {p.MaxDrops}; {rungs}");
            }
            Check($"Fire Thrower AttackRange {ThrClampAsked} is lowered to {EngineRangePatch.MaxTiles} in the Script Extender and in its aim range code", _tClampOk, _tClamp);
            Note("Thrower first-throw distances (tiles): " + string.Join("; ", _thr.Select(p => $"{p.Name}: {(p.Skipped ? "not run" : p.HitAt > 0 ? $"{p.ShotDistance:0.#}" + (p.HitMoved > 0 ? $" (placed {p.HitAt}, moved {p.HitMoved})" : "") + (p.Damaged ? ", hit" : ", no hit") : "no throw")}" +
                                                                                                       (p.MaxAimsNoThrow > 0 ? $" [up to {p.MaxAimsNoThrow} aim starts without a throw in one rung]" : ""))));
        }

        private string ThrowersProgress() =>
            _thr == null || _tIdx < 0 || _tIdx >= _thr.Count ? "throwers not started"
                : $"thrower phase '{_thr[_tIdx].Name}', rung {_thr[_tIdx].Ladder[Math.Min(_tRung, _thr[_tIdx].Ladder.Length - 1)]}, shooter {Pos(_tShooter)} state {GU16(_tShooter, 0x918)}, aims {_tAims}";
    }
}
