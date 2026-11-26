using System;
using BepInEx;
using CrusaderDETweaker.Config.ModdedUnits;

namespace CrusaderDETweaker.ModdedUnitsExtension
{
    [BepInPlugin("CrusaderDETweaker.ModdedUnits", "Crusader DE Tweaker - Modded Units", "0.1.0")]
    [BepInDependency("CrusaderDETweaker")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private void Awake()
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly == typeof(ModdedUnitConfigApi).Assembly) continue;
                if (assembly.GetName().Name == "CrusaderDETweaker" &&
                    assembly.GetType(typeof(ModdedUnitConfigApi).FullName, false) != null)
                {
                    Logger.LogWarning("The installed Tweaker now contains the modded-unit API. Providers should use its API; this separate addon is no longer needed.");
                    return;
                }
            }
            if (ModdedUnitConfigApi.TryInitialize(out string diagnostic)) Logger.LogInfo(diagnostic);
            else Logger.LogError(diagnostic);
            Logger.LogInfo("Custom unit providers register stable IDs and supported settings. Configuration: " + ModdedUnitConfigApi.ConfigurationPath);
        }
    }
}
