// Tests/UnitIdsHitsTest.cs
//
// PURPOSE: Unit tests for the unit id self-test stage's bookkeeping (Tests/UnitIdsHits.cs; GitLab #10 logs, #34).
//
// TESTS COVER:
// - #34 regression: hits that see a mark raised by the stage's own spawns (5 before, 7 at the hits) are counted;
//   the 2.11.18 way (hits whose mark equals the mark read before the spawns) counted none of them
// - Phase 1 verdict: context id = mark and never the shooter
// - Phase 2 verdict: a mark of 10000 written between two ticks is recomputed before the projectile tick
// - Phase 3 verdict: no Script Extender lookup of unit 10000, and no PASS without the handler's own line for 10000
//
// NOTE: pure logic - no game objects. Runs on every launch via CoreTestRunner. The in-game measurement is
// Tests/HeadlessSelfTest.UnitIds.cs.
//
using System.Collections.Generic;
using System.Linq;

namespace CrusaderDETweaker.Tests
{
    internal static class UnitIdsHitsTest
    {
        private static int _passedCount;
        private static int _failedCount;

        public static (bool passed, int testCount) RunTests()
        {
            Plugin.Logger.LogInfo("--- UnitIdsHits Test Suite ---");

            _passedCount = 0;
            _failedCount = 0;

            Test_HitsAfterSpawnsCounted();
            Test_ContextIsMark();
            Test_MarkRecomputed();
            Test_Context10000Clean();

            int totalTests = _passedCount + _failedCount;
            Plugin.Logger.LogInfo($"  UnitIdsHits: {_passedCount}/{totalTests} tests passed");
            return (_failedCount == 0, totalTests);
        }

        /// <summary>The 2.11.18 stage's run on 2026-12-07: mark 5 before the spawns, Archer 5 and Pikeman 6, hits at mark 7.</summary>
        private static List<UnitIdsHit> RunOf20261207()
        {
            var hits = new List<UnitIdsHit>();
            for (int i = 1; i <= 3; i++)
                hits.Add(new UnitIdsHit { Index = i, Phase = UnitIdsHits.PhaseGameMark, Context = 7, Mark = 7, Shooter = 5, Highest = 6 });
            hits.Add(new UnitIdsHit { Index = 4, Phase = UnitIdsHits.PhaseMarkWritten, Context = 7, Mark = 7, Shooter = 5, Highest = 6 });
            return hits;
        }

        private static void Test_HitsAfterSpawnsCounted()
        {
            var hits = RunOf20261207();
            const int markBeforeSpawns = 5;
            int old = hits.Count(h => h.Mark == markBeforeSpawns);   // what 2.11.18 counted
            int phase1 = UnitIdsHits.Count(hits, UnitIdsHits.PhaseGameMark), phase2 = UnitIdsHits.Count(hits, UnitIdsHits.PhaseMarkWritten);
            Check("HitsAfterSpawnsCounted", old == 0 && phase1 == 3 && phase2 == 1, $"2.11.18 way {old}, phase 1 {phase1}, phase 2 {phase2}");
        }

        private static void Test_ContextIsMark()
        {
            var hits = RunOf20261207();
            bool good = UnitIdsHits.ContextIsMark(hits, UnitIdsHits.PhaseGameMark);
            bool shooter = !UnitIdsHits.ContextIsMark(new[] { new UnitIdsHit { Phase = 1, Context = 5, Mark = 5, Shooter = 5 } }, 1);
            bool differs = !UnitIdsHits.ContextIsMark(new[] { new UnitIdsHit { Phase = 1, Context = 7, Mark = 8, Shooter = 5 } }, 1);
            bool empty = !UnitIdsHits.ContextIsMark(hits, UnitIdsHits.PhaseContext10000);
            Check("ContextIsMark", good && shooter && differs && empty, $"run {good}, context = shooter refused {shooter}, context != mark refused {differs}, no hits refused {empty}");
        }

        private static void Test_MarkRecomputed()
        {
            var hits = RunOf20261207();
            bool recomputed = UnitIdsHits.MarkRecomputed(hits, UnitIdsHits.PhaseMarkWritten, UnitIdsHits.SlotCount);
            bool kept = !UnitIdsHits.MarkRecomputed(new[] { new UnitIdsHit { Phase = 2, Context = 10000, Mark = 10000, Shooter = 5 } }, 2, UnitIdsHits.SlotCount);
            bool empty = !UnitIdsHits.MarkRecomputed(hits, UnitIdsHits.PhaseContext10000, UnitIdsHits.SlotCount);
            Check("MarkRecomputed", recomputed && kept && empty, $"run {recomputed}, mark 10000 seen refused {kept}, no hits refused {empty}");
        }

        private static void Test_Context10000Clean()
        {
            bool clean = UnitIdsHits.Context10000Clean(10000, 1, 0, 0, true);
            bool seLines = !UnitIdsHits.Context10000Clean(10000, 1, 1, 1, false);   // the 2.11.17 code: GetType(10000) logged
            bool notReached = !UnitIdsHits.Context10000Clean(10000, 0, 0, 0, true);   // handler returned before its lookup
            bool notSet = !UnitIdsHits.Context10000Clean(7, 1, 0, 0, true);
            Check("Context10000Clean", clean && seLines && notReached && notSet,
                $"clean {clean}, SE lookup refused {seLines}, handler not reached refused {notReached}, context not 10000 refused {notSet}");
        }

        private static void Check(string name, bool ok, string detail)
        {
            if (ok) { _passedCount++; Plugin.Logger.LogInfo($"    [PASS] {name}: {detail}"); }
            else { _failedCount++; Plugin.Logger.LogError($"    [FAIL] {name}: {detail}"); }
        }
    }
}
