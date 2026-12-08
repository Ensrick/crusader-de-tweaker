// Tests/UnitIdsHits.cs
//
// PURPOSE: The bookkeeping of the unit id self-test stage (Tests/HeadlessSelfTest.UnitIds.cs, GitLab #10 logs, #34): the
//          projectile hits it records and the verdicts drawn from them. Pure logic, no game objects, so the on-load
//          suite Tests/UnitIdsHitsTest.cs covers it.
//
// GAME FACTS (CrusaderDE.dll of game 2.8.2, read from its disassembly on 2026-12-07; the stage measures the first two):
// - Each simulation step calls the units tick (RVA 0x182B00, with GameUnitManager) and then the projectile tick
//   (0x9F960); the calls are at 0xCE239 and 0xCE245.
// - The units tick zeroes the unit table's high-water mark (GameUnitManager +0, store at 0x182C86) and sets it again to
//   the highest unit slot in use + 1 in a pass over all 10000 slots (0x182CB0). Its later loops run the context unit id
//   (the global the Script Extender's GetCurrentContextUnitId reads) from 1 up to that mark, so the projectile tick
//   runs with context unit id = mark = highest unit slot in use + 1.
// - So a mark written between two ticks (DLL_LoadSaveGame's 10000 at 0x7188B, or this stage) never reaches the
//   projectile tick, and the projectile tick's context id is 10000 only while unit slot 9999 is in use: a full unit
//   table, the same state in which spawns fail with unit id 0.
//
// IMPORTANT FOR AI AGENTS:
// - #34: the 2.11.18 stage compared every hit with the mark it had read BEFORE it spawned its Archer and Pikeman (5,
//   while the hits saw 7) and so counted no hit at all. Hits are counted by the phase they fell in, never by an
//   expected mark value.
// - A verdict that saw nothing is a SKIP in the stage, never a PASS: Context10000Clean needs the handler's own debug
//   line for unit 10000, or an all-1.0 multiplier set (the handler returns before the lookup) would pass it.
//
using System.Collections.Generic;
using System.Linq;

namespace CrusaderDETweaker.Tests
{
    /// <summary>One projectile hit the unit id stage saw (raised inside the game's projectile tick).</summary>
    internal sealed class UnitIdsHit
    {
        internal int Index, Phase, Context, Mark, Shooter, Highest;

        public override string ToString() => $"hit {Index}: context {Context}, mark {Mark}, highest slot in use {Highest}";
    }

    internal static class UnitIdsHits
    {
        /// <summary>Unit slots 1-9999; a mark of 10000 means slot 9999 is in use (Script Extender NativeUnitSlotCount).</summary>
        internal const int SlotCount = 10000;

        /// <summary>Phase 1: the mark the game keeps. Phase 2: after the stage wrote 10000 into the mark between two ticks.
        /// Phase 3: the hit at which the stage damages a building with the context unit id set to 10000.</summary>
        internal const int PhaseGameMark = 1, PhaseMarkWritten = 2, PhaseContext10000 = 3;

        internal static List<UnitIdsHit> InPhase(IEnumerable<UnitIdsHit> hits, int phase) => hits.Where(h => h.Phase == phase).ToList();

        internal static int Count(IEnumerable<UnitIdsHit> hits, int phase) => hits.Count(h => h.Phase == phase);

        internal static string Describe(IReadOnlyList<UnitIdsHit> hits, int max = 6) =>
            hits.Count == 0 ? "no hits" : string.Join("; ", hits.Take(max)) + (hits.Count > max ? $" (+{hits.Count - max})" : "");

        /// <summary>Every hit of the phase ran with context unit id = the high-water mark, and that id is not the shooter.</summary>
        internal static bool ContextIsMark(IEnumerable<UnitIdsHit> hits, int phase)
        {
            var list = InPhase(hits, phase);
            return list.Count > 0 && list.All(h => h.Context == h.Mark && h.Context != h.Shooter);
        }

        /// <summary>The mark written between two ticks did not reach the projectile tick: every hit of the phase saw a
        /// mark other than the written one, and the context id equal to the mark the units tick set.</summary>
        internal static bool MarkRecomputed(IEnumerable<UnitIdsHit> hits, int phase, int written)
        {
            var list = InPhase(hits, phase);
            return list.Count > 0 && list.All(h => h.Mark != written && h.Context == h.Mark);
        }

        /// <summary>Building damage inside the projectile tick with the context unit id at 10000: the mod's structure damage
        /// handler reached its attacker lookup with 10000 (its debug line), the Script Extender logged no lookup of unit
        /// 10000, and the handler's attacker type for 10000 is none.</summary>
        internal static bool Context10000Clean(int contextAtDamage, int handlerLines10000, int seGetType10000, int seOutOfRange10000, bool attackerTypeNone) =>
            contextAtDamage == SlotCount && handlerLines10000 > 0 && seGetType10000 == 0 && seOutOfRange10000 == 0 && attackerTypeNone;
    }
}
