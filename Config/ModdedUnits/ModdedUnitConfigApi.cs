using System.Collections.Generic;
using System.IO;

namespace CrusaderDETweaker.Config.ModdedUnits
{
    /// <summary>
    /// Reflection-friendly provider contract; no dependency on a particular unit pack or native enum allocation.
    /// Register once at startup, then consume a copied snapshot. The provider owns native application and save identity.
    /// </summary>
    public static class ModdedUnitConfigApi
    {
        public const int ContractVersion = 1;
        private static readonly ModdedUnitConfigStore Store = new ModdedUnitConfigStore(
            Path.Combine(global::BepInEx.Paths.ConfigPath, "CrusaderDETweaker", "CrusaderDETweaker_ModdedUnits.toml"));

        public static string ConfigurationPath => Store.ConfigurationPath;

        /// <summary>
        /// Defaults must contain exactly supportedKeys, including Enabled. A duplicate ID is rejected.
        /// Existing user sections/comments are preserved. Unregistered sections are inert.
        /// False means keep the provider's defaults and surface diagnostic; never partially apply a failed registration.
        /// </summary>
        public static bool TryRegisterUnit(string unitId, IDictionary<string, object> defaults,
            string[] supportedKeys, out string diagnostic)
        {
            return Store.TryRegisterUnit(unitId, defaults, supportedKeys, out diagnostic);
        }

        /// <summary>
        /// Returns only the registered provider's supported keys: bool Enabled; Int64 GoldCost/MovementPercent;
        /// Double HealthMultiplier; String MeleeSource; String[] RecruitmentGoods. Each call returns a defensive copy.
        /// Values remain frozen until process restart. No game state is read or changed here.
        /// </summary>
        public static bool TryGetUnit(string unitId, out IDictionary<string, object> settings, out string diagnostic)
        {
            return Store.TryGetUnit(unitId, out settings, out diagnostic);
        }

        internal static bool TryInitialize(out string diagnostic) => Store.TryInitialize(out diagnostic);
    }
}
