// Tests/HeadlessSelfTest.Throwers.cs
//
// PURPOSE: Self-test phases for the ranged soldiers whose aim state checks the game's range in their own code (2.12.2,
//          Nexus bug report 2026-11-16: "The range on fire throwers or ambushers does not work, they just bug out and
//          tweak"): the Fire Thrower, the Bedouin Ambusher and the Slinger. First part of the engines stage, so it runs in
//          the full run, with "-cdt-selftest-only engines" and with "-cdt-selftest-only engage" (test_headless.ps1 -Only
//          engage), before the engine phases.
//
// WHAT IT DOES (editor map; player 1 owns the shooter, player 2 the target; one map row per phase so fire left on the
// ground by an earlier phase cannot touch a later target):
//   For each phase the setting is applied through the Units-file path (UnitRanges.ApplyAttackRange / ApplyEngageRange),
//   or, for the "2.12.1 code" phases, the way 2.12.1 applied AttackRange (the Script Extender's AttackRange plus
//   EngageDistancePatch's engage scaling, no aim-range code). At each rung (distances in ThrLadder*, from 4 tiles above
//   the setting down) a fresh idle shooter and a pinned enemy Pikeman; up to ThrRungTicks per rung. Measured every frame:
//   aim starts (the shooter's state +0x918 becoming 4, the aim state whose range check the fix rewrites), the states seen,
//   tiles moved, and new projectiles fired by the shooter. The first rung with a throw is the first-throw distance; then up
//   to ThrDamageTicks for damage on that target. A rung with ThrStuckAims or more aim starts and no throw is the reported
//   "bug out and tweak" (acquired, dropped by the aim state, acquired again).
//   Checks: the game-range controls, the fixed phases' first-throw distance (min(EngageRange, AttackRange)), the damage
//   of that throw, no oscillating rung in the fixed phases, and the clamp of an AttackRange above 127 (Fire Thrower).
//   The 2.12.1-code phases are notes (the before measurement).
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
        private const int ThrX = 340, ThrY0 = 388, ThrRowStep = 4, ThrRungTicks = 400, ThrDamageTicks = 300, ThrStuckAims = 2;
        private const int ThrAimState = 4;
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
            internal int Row, HitAt = -1, ShotTick, MaxAimsNoThrow, AimsTotal;
            internal bool Damaged, Skipped;
            internal double ShotDistance;
            internal string Setting = "", Detail = "not run";
            internal readonly List<string> Rungs = new List<string>(), Projectiles = new List<string>();
        }

        private List<ThrPhase> _thr;
        private bool _thrActive;
        private int _tIdx = -1, _tRung, _tShooter, _tTarget, _tTargetHp, _tRungTick, _tStartX, _tStartY, _tLastX, _tLastY;
        private int _tAims, _tSteps, _tMoved, _tPrevState = int.MinValue;
        private readonly SortedSet<int> _tStates = new SortedSet<int>();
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

        private void SpawnThrRung(ThrPhase p)
        {
            var units = GameUnitManagerAPI.Instance;
            int d = p.Ladder[_tRung];
            _tShooter = Spawn(p.Unit, ThrX, p.Row, 1);
            _tTarget = Spawn(eChimps.CHIMP_TYPE_PIKEMAN, ThrX + d, p.Row, 2);
            Pin(_tTarget);
            _tTargetHp = units.GetCurrentHealth(_tTarget);
            var at = units.GetCurrentLocalTilePosition(_tShooter);
            _tStartX = _tLastX = at.X; _tStartY = _tLastY = at.Y;
            _tAims = _tSteps = _tMoved = 0;
            _tPrevState = int.MinValue;
            _tStates.Clear();
            _tRungTick = global::Director.instance.getSimTickCount();
            SnapshotProjectiles();
        }

        /// <summary>One frame of the thrower part; true when all its phases are done.</summary>
        private bool ThrowersTick(float now)
        {
            if (!_thrActive) return true;
            var units = GameUnitManagerAPI.Instance;
            var p = _thr[_tIdx];
            int tick = global::Director.instance.getSimTickCount();
            int state = GU16(_tShooter, 0x918);
            if (state != _tPrevState) { if (state == ThrAimState) _tAims++; _tPrevState = state; _tStates.Add(state); }
            var s = units.GetCurrentLocalTilePosition(_tShooter);
            if (s.X != _tLastX || s.Y != _tLastY) { _tSteps++; _tLastX = s.X; _tLastY = s.Y; }
            _tMoved = Math.Max(_tMoved, Math.Max(Math.Abs(s.X - _tStartX), Math.Abs(s.Y - _tStartY)));
            int d = p.Ladder[_tRung];

            if (p.HitAt < 0)
            {
                // A projectile fired by this shooter (ProjectileType.None never matches a live projectile's type).
                int shots = NewShots(_tShooter, ProjectileType.None, p.Projectiles);
                if (shots > 0)
                {
                    var t = units.GetCurrentLocalTilePosition(_tTarget);
                    p.HitAt = d;
                    p.ShotTick = tick;
                    p.ShotDistance = Math.Sqrt((double)(t.X - s.X) * (t.X - s.X) + (double)(t.Y - s.Y) * (t.Y - s.Y));
                    p.AimsTotal += _tAims;
                    p.Rungs.Add($"{d}: threw after {tick - _tRungTick} ticks, {_tAims} aim start(s), moved {_tMoved} tile(s), {p.ShotDistance:0.#} tiles apart at the throw");
                    p.Detail = $"first throw with the target placed {d} tiles away";
                    return false;
                }
                if (tick - _tRungTick < ThrRungTicks) return false;
                p.AimsTotal += _tAims;
                p.MaxAimsNoThrow = Math.Max(p.MaxAimsNoThrow, _tAims);
                p.Rungs.Add($"{d}: no throw in {ThrRungTicks} ticks, {_tAims} aim start(s){(_tAims >= ThrStuckAims ? " (OSCILLATES: aims and drops the target)" : "")}, " +
                            $"{_tSteps} step(s), moved {_tMoved} tile(s), states seen {string.Join("/", _tStates)}");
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
                    Note($"Before the fix ({p.Name}): {(p.HitAt > 0 ? $"first throw at {p.HitAt} tiles" : "no throw")}; most aim starts in a rung without a throw: {p.MaxAimsNoThrow}; {rungs}");
                    continue;
                }
                Check($"{p.Name}: first throw at {p.Expected} tiles", p.HitAt == p.Expected, $"{p.Detail}; {rungs}");
                Check($"{p.Name}: the throw from {p.HitAt} tiles damages the target", p.HitAt > 0 && p.Damaged, p.Detail);
                Check($"{p.Name}: no rung where it aims {ThrStuckAims} or more times without throwing", p.MaxAimsNoThrow < ThrStuckAims,
                      $"most aim starts in a rung without a throw: {p.MaxAimsNoThrow}; {rungs}");
            }
            Check($"Fire Thrower AttackRange {ThrClampAsked} is lowered to {EngineRangePatch.MaxTiles} in the Script Extender and in its aim range code", _tClampOk, _tClamp);
            Note("Thrower first-throw distances (tiles): " + string.Join("; ", _thr.Select(p => $"{p.Name}: {(p.Skipped ? "not run" : p.HitAt > 0 ? p.HitAt + (p.Damaged ? "" : " (no damage)") : "no throw")}" +
                                                                                                       (p.MaxAimsNoThrow > 0 ? $" [up to {p.MaxAimsNoThrow} aim starts without a throw in one rung]" : ""))));
        }

        private string ThrowersProgress() =>
            _thr == null || _tIdx < 0 || _tIdx >= _thr.Count ? "throwers not started"
                : $"thrower phase '{_thr[_tIdx].Name}', rung {_thr[_tIdx].Ladder[Math.Min(_tRung, _thr[_tIdx].Ladder.Length - 1)]}, shooter {Pos(_tShooter)} state {GU16(_tShooter, 0x918)}, aims {_tAims}";
    }
}
