// Config/DamageMatrix/CustomUnits/CustomUnitCatalog.cs
//
// PURPOSE: Optional bridge to the shared unit registry of APIShared (APIShared.Units.UnitCatalog), found by reflection.
//          The Tweaker keeps no compile-time reference to APIShared: without it (or with an APIShared that has no
//          UnitCatalog) every call here answers "no custom units" and the Tweaker behaves as before.
//
// WHAT APISHARED PROVIDES:
//   - every registered unit "variant" of every mod, with a unique key "<plugin GUID>:<unit>" and its native carrier type;
//   - name resolution for config files: full key, or a bare unit name only while exactly one mod registered it
//     (two mods with a "mamluk" never silently share a setting; the log names both full keys);
//   - which variant an exact unit (slot + GlobalId) is, whichever mod marked it.
//
using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace CrusaderDETweaker.Config.DamageMatrix.CustomUnits
{
    internal static class CustomUnitCatalog
    {
        private static bool _probed, _told;
        private static int _lastTry; // 0 = never tried
        private static Func<int> _count;
        private static Func<int, uint, string> _keyOf;
        private static MethodInfo _resolve;
        private static PropertyInfo _entryKey;

        /// <summary>True when an APIShared with UnitCatalog is loaded.</summary>
        internal static bool Available { get { Probe(); return _keyOf != null; } }

        /// <summary>Registrations so far (0 without APIShared); a change means names must be resolved again.</summary>
        internal static int Count { get { Probe(); return _count == null ? 0 : _count(); } }

        /// <summary>Key "&lt;GUID&gt;:&lt;unit&gt;" of an exact unit's variant, or null for a native unit. Lock-free, allocation only on a hit.</summary>
        internal static string KeyOf(int unitId, uint globalId)
        {
            return _keyOf == null || globalId == 0 ? null : _keyOf(unitId, globalId);
        }

        /// <summary>Resolves a config name to a full unit key (see APIShared UnitCatalog.TryResolve).</summary>
        internal static bool TryResolve(string name, out string key, out string reason)
        {
            key = null;
            Probe();
            if (_resolve == null) { reason = "APIShared with a unit catalog is not installed."; return false; }
            object[] args = { name, null, null };
            bool ok = (bool)_resolve.Invoke(null, args);
            reason = (string)args[2];
            if (ok) key = (string)_entryKey.GetValue(args[1]);
            return ok;
        }

        private static void Probe()
        {
            // Bound once. APIShared may load after the Tweaker, so a miss is retried, at most every 10 seconds.
            if (_probed || (_lastTry != 0 && unchecked(Environment.TickCount - _lastTry) < 10000)) return;
            _lastTry = Environment.TickCount | 1;
            try
            {
                var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "APIShared");
                Type catalog = asm?.GetType("APIShared.Units.UnitCatalog", false);
                Type entry = asm?.GetType("APIShared.Units.UnitCatalogEntry", false);
                Type snapshot = asm?.GetType("APIShared.Units.UnitIdentitySnapshot", false);
                if (catalog == null || entry == null || snapshot == null)
                {
                    if (!_told) Plugin.Logger.LogInfo("[CustomUnits] No APIShared unit catalog (yet); custom-unit melee damage waits for it.");
                    _told = true;
                    return;
                }
                _probed = true;
                _resolve = catalog.GetMethod("TryResolve", BindingFlags.Public | BindingFlags.Static);
                _entryKey = entry.GetProperty("Key");
                var countProp = catalog.GetProperty("Count", BindingFlags.Public | BindingFlags.Static);
                _count = Expression.Lambda<Func<int>>(Expression.Property(null, countProp)).Compile();

                // (unitId, globalId) => UnitCatalog.TryGet(unitId, globalId, out s) ? s.OwnerGuid + ":" + s.VariantId : null
                var id = Expression.Parameter(typeof(int), "unitId");
                var gid = Expression.Parameter(typeof(uint), "globalId");
                var s = Expression.Variable(snapshot, "s");
                var tryGet = catalog.GetMethod("TryGet", BindingFlags.Public | BindingFlags.Static);
                var concat = typeof(string).GetMethod(nameof(string.Concat), new[] { typeof(string), typeof(string), typeof(string) });
                var body = Expression.Block(new[] { s },
                    Expression.Condition(Expression.Call(tryGet, id, gid, s),
                        Expression.Call(concat, Expression.Property(s, "OwnerGuid"), Expression.Constant(":"), Expression.Property(s, "VariantId")),
                        Expression.Constant(null, typeof(string))));
                _keyOf = Expression.Lambda<Func<int, uint, string>>(body, id, gid).Compile();
                Plugin.Logger.LogInfo("[CustomUnits] APIShared unit catalog found.");
            }
            catch (Exception ex)
            {
                _probed = true;
                _keyOf = null; _resolve = null; _count = null;
                Plugin.Logger.LogWarning($"[CustomUnits] APIShared unit catalog could not be bound; custom-unit melee damage is off: {ex.Message}");
            }
        }
    }
}
