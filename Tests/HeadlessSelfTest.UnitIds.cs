// Tests/HeadlessSelfTest.UnitIds.cs
//
// PURPOSE: Self-test stage for the Script Extender errors in the GitLab #10 logs: "[TryGetUnitById] Tried to access unit
//          index that was out of range: [10000/9999]" + "[GetType] Could not find unit by id: 10000" (31 times) and
//          "[0/9999]" + "[GetOwner] Could not find unit by id: 0" (2371 times). Runs after the limits editor stage, or
//          alone with "-cdt-selftest-only unitids" (not passed by the shared runner yet).
//
// GAME FACTS: see Tests/UnitIdsHits.cs. In short: the projectile tick runs with context unit id = the unit table's
//   high-water mark = the highest unit slot in use + 1, which the units tick recomputes every tick; it is 10000 only
//   while unit slot 9999 is in use (a full unit table).
//
// WHAT IT DOES (editor map; the Script Extender's log lines are counted by a BepInEx log listener during the stage):
//   A. An Archer (player 1) shoots a pinned enemy Pikeman 10 tiles away. Every hit (OnUnitTakeProjectileDamageEx Pre,
//      raised inside the game's projectile tick) records its phase, the context unit id (Script Extender
//      GetCurrentContextUnitId), the high-water mark (GameUnitManager +0) and the highest slot in use.
//      Phase 1 (UnitIdsHitTarget hits): the mark the game keeps. Check: context id = mark, never the shooter.
//      Phase 2: the stage writes 10000 into the mark between two ticks, as DLL_LoadSaveGame does (RVA 0x7188B), and waits
//      for one hit. Check: the hit saw the mark the units tick recomputed, not 10000.
//      Phase 3: at the next hit the stage sets the context unit id itself to 10000 (what the projectile tick runs with
//      while slot 9999 is in use) and damages an enemy Apothecary by 1 through Script Extender Building.Damage, which
//      raises the tile damage event StructureDamageMultiplierHandler handles, the way a rock or a fire hits a building
//      in the projectile tick; then it puts the id back. For that one call DemolisherBuildingDamageMultiplier is 2 (the
//      handler returns before its attacker lookup while every structure multiplier is 1.0) and DebugLogging is on (the
//      handler then logs "[DBG-BldgDmg-4] attackingUnitId=10000", the proof it reached the lookup), both in memory with
//      BepInEx autosave off. Check: that line was logged, and no "[GetType] Could not find unit by id: 10000" or
//      "out of range: [10000/9999]".
//   B. Failed Knight spawns. The unit limit is set to the first free unit slot, so every slot the game may use is taken;
//      three Knights are spawned for the local player (RequiresHorse = true by default, so StableTracking runs for
//      them; the game's spawn returns 0 and OnUnitCreate Post still fires) and the limit is put back. Checks: the spawns
//      return 0 and no "[GetOwner] Could not find unit by id: 0" is logged.
//
// IMPORTANT FOR AI AGENTS:
// - The code under test is StructureDamageMultiplierHandler.AttackerType and StableTracking.TryLinkUnitToStable.
// - #34 (2.11.19 run, both context checks SKIP): the stage read the mark before its own spawns and counted only hits at
//   that mark, and it relied on a mark of 10000 written between ticks, which the units tick always recomputes. Hits are
//   counted by phase (Tests/UnitIdsHits.cs, on-load suite UnitIdsHits).
// - A check that cannot be measured is a "SKIP" note, never a PASS.
//
using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using CrusaderDETweaker.Config.BepInEx;
using CrusaderDETweaker.Config.BepInEx.Systems.Handlers;
using CrusaderDETweaker.Config.Core;
using CrusaderDETweaker.Config.Toml.Units.Properties;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace CrusaderDETweaker.Tests
{
    internal sealed partial class HeadlessSelfTest
    {
        private const int UnitIdsStage = 60;
        private const int UnitIdsX = 360, UnitIdsY = 430, UnitIdsHitTarget = 3, UnitIdsPhaseTicks = 900, UnitIdsKnights = 3;
        // DLL_LoadSaveGame -> 0x71670: "mov dword ptr [rip + x], 10000" at 0x7188B (game 2.8.2), x = GameUnitManager +0.
        private const ulong MarkStoreRva = 0x7188B;
        internal const string SeOutOfRange10000 = "out of range: [10000/9999]", SeGetType10000 = "[GetType] Could not find unit by id: 10000",
            SeOutOfRange0 = "out of range: [0/9999]", SeGetOwner0 = "[GetOwner] Could not find unit by id: 0",
            HandlerLine10000 = "[DBG-BldgDmg-4] attackingUnitId=10000";

        /// <summary>Counts log lines of one source containing given texts while it is in BepInEx's listener list.</summary>
        private sealed class LogProbe : ILogListener
        {
            private readonly string _source;
            private readonly string[] _texts;
            private readonly int[] _counts;

            internal LogProbe(string source, params string[] texts) { _source = source; _texts = texts; _counts = new int[texts.Length]; }

            public void LogEvent(object sender, LogEventArgs eventArgs)
            {
                if (eventArgs?.Source?.SourceName != _source) return;
                string text = eventArgs.Data?.ToString();
                if (text == null) return;
                for (int i = 0; i < _texts.Length; i++)
                    if (text.Contains(_texts[i])) System.Threading.Interlocked.Increment(ref _counts[i]);
            }

            internal int Count(string text) => System.Threading.Volatile.Read(ref _counts[Array.IndexOf(_texts, text)]);

            internal string Summary() => string.Join(", ", _texts.Select((t, i) => $"\"{t}\" x{Count(t)}"));

            public void Dispose() { }
        }

        private int _uStep, _uArcher, _uTarget, _uBuilding, _uMarkBefore, _uMarkAfterSpawns, _uPhaseTick, _uDamageContext = -1;
        private int _uHandlerLines = -1, _uGetType10000 = -1, _uOutOfRange10000 = -1;
        private LogProbe _uProbe, _uOwnProbe;
        private IDisposable _uSub;
        private volatile int _uPhase;
        private volatile bool _uDamaged;
        private string _uDamageError, _uDamageSetup;
        private readonly List<UnitIdsHit> _uHits = new List<UnitIdsHit>();

        private void StartUnitIds(float now)
        {
            _stage = UnitIdsStage; _deadline = now + 600;
            _uStep = 0;
            _watchTick = global::Director.instance.getSimTickCount(); _watchTime = now; _lastProgressNote = now;
        }

        private static unsafe uint* MarkPointer()
        {
            ulong va = Plugin.GlobalsApi?.GameUnitManagerVA ?? 0;
            return va != 0 ? (uint*)va : null;
        }

        private static unsafe int* ContextPointer()
        {
            ulong va = Plugin.GlobalsApi?.CurrentContextUnitIdVA ?? 0;
            return va != 0 ? (int*)va : null;
        }

        /// <summary>The highest unit slot in use (Script Extender AliveState, the game's +0x6E4 word), 0 for none.</summary>
        private static unsafe int HighestSlotInUse()
        {
            var units = GameUnitManagerAPI.Instance;
            for (int id = GameUnitManager.LastLiveUnitId; id > 0; id--)
                if (units.TryGetUnitById(id, out GameUnit* u) && u->r_AliveState != AliveState.None) return id;
            return 0;
        }

        private int HitsInPhase(int phase)
        {
            lock (_uHits) return UnitIdsHits.Count(_uHits, phase);
        }

        /// <summary>One frame of the stage; true when it is finished.</summary>
        private unsafe bool UnitIdsTick(float now)
        {
            int tick = global::Director.instance.getSimTickCount();
            uint* mark = MarkPointer();
            switch (_uStep)
            {
                case 0:
                    if (mark == null || ContextPointer() == null) { Note("SKIP unit id stage: the Script Extender found no GameUnitManager or context unit id"); return true; }
                    _uProbe = new LogProbe("SHCDE-SE", SeOutOfRange10000, SeGetType10000, SeOutOfRange0, SeGetOwner0);
                    _uOwnProbe = new LogProbe(Plugin.Logger.SourceName, HandlerLine10000);
                    BepInEx.Logging.Logger.Listeners.Add(_uProbe);
                    BepInEx.Logging.Logger.Listeners.Add(_uOwnProbe);
                    _uMarkBefore = (int)*mark;
                    ulong module = (ulong)(long)GetModuleHandleW("CrusaderDE.dll");
                    // "C7 05 disp32 imm32": the displacement counts from the end of the instruction, after the immediate.
                    ulong store = module != 0 ? RipTarget(module, MarkStoreRva, new byte[] { 0xC7, 0x05 }) : 0;
                    bool storeOk = store != 0 && store + 4 == (ulong)mark && *(int*)(module + MarkStoreRva + 6) == GameUnitManager.NativeUnitSlotCount;
                    Note($"Unit table high-water mark (GameUnitManager +0) {_uMarkBefore}; DLL_LoadSaveGame's store at RVA {MarkStoreRva:X} " +
                         (storeOk ? $"writes {GameUnitManager.NativeUnitSlotCount} there (checked in memory)" : "not found (different game build)"));

                    _uArcher = Spawn(eChimps.CHIMP_TYPE_ARCHER, UnitIdsX, UnitIdsY, 1);
                    _uTarget = Spawn(eChimps.CHIMP_TYPE_PIKEMAN, UnitIdsX + 10, UnitIdsY, 2);
                    Pin(_uTarget);
                    var buildings = GameBuildingManagerAPI.Instance;
                    buildings.CreatePrefab(2, UnitIdsX + 4, UnitIdsY + 12, eMappers.MAPPER_HEALER, BuildingScales.GetScale(eMappers.MAPPER_HEALER), 0, true, true);
                    var found = new List<int>();
                    buildings.GetAllBuildings(found, null, eStructs.STRUCT_HEALER, PlayerRelationship.Any, 1);
                    foreach (int id in found)
                        if (buildings.TryGetBuildingById(id, out GameBuilding* b) && b->r_AliveState != AliveState.MarkedForDeletion && b->r_PlayerIdOwner == 2 &&
                            b->r_TilePositionXBegin == UnitIdsX + 4 && b->r_TilePositionYBegin == UnitIdsY + 12)
                            _uBuilding = id;
                    _uMarkAfterSpawns = (int)*mark;
                    Note($"Unit id stage: Archer {_uArcher} (player 1) at {Pos(_uArcher)}, pinned Pikeman {_uTarget} (player 2) at {Pos(_uTarget)}, " +
                         $"Apothecary {(_uBuilding > 0 ? _uBuilding.ToString() : "not placed")} (player 2); mark {_uMarkAfterSpawns} after the spawns, " +
                         $"highest slot in use {HighestSlotInUse()}");
                    _uSub = UnitR3EventHooks.OnUnitTakeProjectileDamageEx.Observable
                        .Where(a => a.Phase == EventHookPhase.Pre)
                        .Subscribe(a => OnUnitIdsHit(a.AttackingUnitId));
                    _uPhaseTick = tick;
                    _uPhase = UnitIdsHits.PhaseGameMark;
                    _uStep = 1;
                    return false;

                case 1:   // hits with the mark the game keeps
                    if (HitsInPhase(UnitIdsHits.PhaseGameMark) < UnitIdsHitTarget && tick - _uPhaseTick < UnitIdsPhaseTicks) return false;
                    *mark = (uint)UnitIdsHits.SlotCount;   // between two ticks: Tick runs under the game's engine lock
                    Note($"Unit table high-water mark set to {*mark} between two ticks (as DLL_LoadSaveGame does) at tick {tick}");
                    _uPhaseTick = tick;
                    _uPhase = UnitIdsHits.PhaseMarkWritten;
                    _uStep = 2;
                    return false;

                case 2:   // one hit after that write
                    if (HitsInPhase(UnitIdsHits.PhaseMarkWritten) < 1 && tick - _uPhaseTick < UnitIdsPhaseTicks) return false;
                    _uPhaseTick = tick;
                    _uPhase = _uBuilding > 0 ? UnitIdsHits.PhaseContext10000 : 0;
                    _uStep = 3;
                    return false;

                case 3:   // the hit at which the building is damaged with context unit id 10000
                    if (_uBuilding > 0 && !_uDamaged && _uDamageError == null && tick - _uPhaseTick < UnitIdsPhaseTicks) return false;
                    _uPhase = 0;
                    _uSub?.Dispose(); _uSub = null;
                    FinishUnitIdsContext(mark, tick);
                    CheckFailedKnightSpawns();
                    BepInEx.Logging.Logger.Listeners.Remove(_uProbe);
                    BepInEx.Logging.Logger.Listeners.Remove(_uOwnProbe);
                    Note("Script Extender lines during the unit id stage: " + _uProbe.Summary() + "; the mod's own: " + _uOwnProbe.Summary());
                    return true;
            }
            return true;
        }

        /// <summary>Runs on the game's simulation thread, inside its projectile tick.</summary>
        private unsafe void OnUnitIdsHit(int shooter)
        {
            try
            {
                int phase = _uPhase;
                if (phase == 0) return;
                uint* mark = MarkPointer();
                var hit = new UnitIdsHit
                {
                    Phase = phase,
                    Context = GameUnitManagerAPI.Instance.GetCurrentContextUnitId(),
                    Mark = mark != null ? (int)*mark : -1,
                    Shooter = shooter,
                    Highest = HighestSlotInUse()
                };
                lock (_uHits) { hit.Index = _uHits.Count + 1; _uHits.Add(hit); }
                if (phase == UnitIdsHits.PhaseContext10000 && !_uDamaged && _uDamageError == null) DamageWithContext10000();
            }
            catch (Exception ex) { _uDamageError = ex.GetType().Name + ": " + ex.Message; }
        }

        /// <summary>Building damage in the projectile tick while the context unit id is 10000 (slot 9999 in use). Everything
        /// it changes is put back before it returns: the context unit id, the two config values and BepInEx autosave.</summary>
        private unsafe void DamageWithContext10000()
        {
            int* context = ContextPointer();
            ConfigEntry<float> demolisher = BepInExConfigManager.StructureMultipliers?.DemolisherBuildingDamageMultiplier;
            ConfigEntry<bool> debug = BepInExConfigManager.DebugLogging;
            if (context == null || demolisher == null || debug == null)
            {
                _uDamageError = $"setup missing: context id {(context != null)}, DemolisherBuildingDamageMultiplier {(demolisher != null)}, DebugLogging {(debug != null)}";
                return;
            }
            ConfigFile file = demolisher.ConfigFile, debugFile = debug.ConfigFile;
            bool save = file.SaveOnConfigSet, debugSave = debugFile.SaveOnConfigSet, debugBefore = debug.Value;
            float demolisherBefore = demolisher.Value;
            int contextBefore = *context;
            int lines = _uOwnProbe.Count(HandlerLine10000), types = _uProbe.Count(SeGetType10000), range = _uProbe.Count(SeOutOfRange10000);
            try
            {
                file.SaveOnConfigSet = false; debugFile.SaveOnConfigSet = false;
                if (Math.Abs(demolisher.Value - 1f) < 0.0001f) demolisher.Value = 2f;
                debug.Value = true;
                *context = UnitIdsHits.SlotCount;
                _uDamageContext = GameUnitManagerAPI.Instance.GetCurrentContextUnitId();
                GameBuildingManagerAPI.Instance.Damage(_uBuilding, 1, 1);
            }
            finally
            {
                *context = contextBefore;
                debug.Value = debugBefore;
                demolisher.Value = demolisherBefore;
                file.SaveOnConfigSet = save; debugFile.SaveOnConfigSet = debugSave;
            }
            _uHandlerLines = _uOwnProbe.Count(HandlerLine10000) - lines;
            _uGetType10000 = _uProbe.Count(SeGetType10000) - types;
            _uOutOfRange10000 = _uProbe.Count(SeOutOfRange10000) - range;
            _uDamageSetup = $"context id {contextBefore} -> {_uDamageContext} -> {*context}, DemolisherBuildingDamageMultiplier {demolisherBefore} " +
                            $"(2 for the call when 1), DebugLogging {debugBefore} (on for the call), autosave {save} (off for the call)";
            _uDamaged = true;
        }

        private unsafe void FinishUnitIdsContext(uint* mark, int tick)
        {
            List<UnitIdsHit> hits;
            lock (_uHits) hits = _uHits.ToList();
            var game = UnitIdsHits.InPhase(hits, UnitIdsHits.PhaseGameMark);
            var written = UnitIdsHits.InPhase(hits, UnitIdsHits.PhaseMarkWritten);
            string shooters = $"shooters reported [{string.Join(", ", hits.Select(h => h.Shooter).Distinct())}] (Archer {_uArcher})";

            if (game.Count == 0)
                Note($"SKIP context id at projectile hits: the Archer {_uArcher} did not hit within {UnitIdsPhaseTicks} ticks (mark {_uMarkAfterSpawns} after the spawns)");
            else
                Check("Context unit id in the projectile tick = the unit table's high-water mark (highest slot in use + 1), not the shooter",
                    UnitIdsHits.ContextIsMark(hits, UnitIdsHits.PhaseGameMark),
                    $"mark {_uMarkBefore} before the stage's spawns, {_uMarkAfterSpawns} after; {UnitIdsHits.Describe(game)}; {shooters}");

            if (written.Count == 0)
                Note($"SKIP mark of 10000 written between two ticks: no hit within {UnitIdsPhaseTicks} ticks after the write");
            else
                Check("A high-water mark of 10000 written between two ticks (as DLL_LoadSaveGame does) never reaches the projectile tick: the units tick sets it again",
                    UnitIdsHits.MarkRecomputed(hits, UnitIdsHits.PhaseMarkWritten, UnitIdsHits.SlotCount),
                    $"{UnitIdsHits.Describe(written)}");

            if (_uDamageError != null) Check("Building damage in the projectile tick with context unit id 10000", false, _uDamageError);
            else if (!_uDamaged) Note($"SKIP structure damage with context unit id 10000: {(_uBuilding > 0 ? $"no hit within {UnitIdsPhaseTicks} ticks" : "no Apothecary placed")}");
            else
            {
                eChimps attacker = StructureDamageMultiplierHandler.AttackerType(UnitIdsHits.SlotCount);
                Check("Structure damage while the projectile tick's context unit id is 10000 (unit slot 9999 in use): no Script Extender lookup of unit 10000",
                    UnitIdsHits.Context10000Clean(_uDamageContext, _uHandlerLines, _uGetType10000, _uOutOfRange10000, attacker == eChimps.CHIMP_TYPE_NULL),
                    $"{_uDamageSetup}; \"{HandlerLine10000}\" x{_uHandlerLines} (the handler reached its attacker lookup), " +
                    $"\"{SeGetType10000}\" x{_uGetType10000}, \"{SeOutOfRange10000}\" x{_uOutOfRange10000}; AttackerType(10000) = {attacker}");
            }

            var units = GameUnitManagerAPI.Instance;
            foreach (int id in new[] { _uArcher, _uTarget }) if (id > 0) units.DeleteUnitSafe(id);
            if (_uBuilding > 0) GameBuildingManagerAPI.Instance.DeleteBuildingSafe(_uBuilding);
            Note($"Unit table high-water mark {*mark} at the end of the stage (highest slot in use {HighestSlotInUse()}) at tick {tick}");
        }

        private void CheckFailedKnightSpawns()
        {
            var units = GameUnitManagerAPI.Instance;
            int local = Plugin.PlayerApi?.GetLocalPlayerId() ?? -1;
            bool horse = RequiresHorseProperty.HorseRequiringUnits.Contains(eChimps.CHIMP_TYPE_KNIGHT);
            if (local <= 0 || !horse)
            {
                Note($"SKIP failed Knight spawns: local player {local}, Knight RequiresHorse {horse} (the stable linking would not run)");
                return;
            }
            int pool = 0;
            unsafe
            {
                for (int id = 1; id < GameUnitManager.NativeUnitSlotCount && pool == 0; id++)
                    if (units.TryGetUnitById(id, out GameUnit* u) && u->r_AliveState == AliveState.None) pool = id;
            }
            if (pool < 2)
            {
                int filler = Spawn(eChimps.CHIMP_TYPE_PIKEMAN, UnitIdsX, UnitIdsY + 20, 2);
                Note($"Slot 1 was free (a unit limit of 1 still lets the game use it): Pikeman {filler} placed there");
                pool = 0;
                unsafe
                {
                    for (int id = 1; id < GameUnitManager.NativeUnitSlotCount && pool == 0; id++)
                        if (units.TryGetUnitById(id, out GameUnit* u) && u->r_AliveState == AliveState.None) pool = id;
                }
            }
            if (pool < 2) { Note("SKIP failed Knight spawns: no free unit slot found"); return; }
            UnitLimit.TryRead(out int limitBefore);
            int ownerBefore = _uProbe.Count(SeGetOwner0), zeroBefore = _uProbe.Count(SeOutOfRange0);
            UnitLimit.TryWrite(pool);
            var ids = new List<int>();
            for (int i = 0; i < UnitIdsKnights; i++) ids.Add((int)units.CreateUnitLocal(local, local, UnitIdsX + 2 * i, UnitIdsY + 6, 8, eChimps.CHIMP_TYPE_KNIGHT));
            UnitLimit.TryWrite(limitBefore);
            int owner = _uProbe.Count(SeGetOwner0) - ownerBefore, zero = _uProbe.Count(SeOutOfRange0) - zeroBefore;
            Check("Failed Knight spawns (no free unit slot): no Script Extender GetOwner(0)",
                ids.All(id => id == 0) && owner == 0,
                $"unit limit {pool} (slots 1-{pool - 1} in use), {UnitIdsKnights} Knights for player {local} returned [{string.Join(", ", ids)}]; " +
                $"\"{SeGetOwner0}\" x{owner}, \"{SeOutOfRange0}\" x{zero} (other plugins may log the bare error); unit limit back to {limitBefore}");
            foreach (int id in ids.Where(id => id > 0)) units.DeleteUnitSafe(id);
        }
    }
}
