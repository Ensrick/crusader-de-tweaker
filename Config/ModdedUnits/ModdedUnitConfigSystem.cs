using CrusaderDETweaker.Config.Core;

namespace CrusaderDETweaker.Config.ModdedUnits
{
    internal sealed class ModdedUnitConfigSystem : IConfigSystem
    {
        public string Name => "Modded Unit Provider Config";
        public bool IsLoaded { get; private set; }

        public void GenerateDefaults()
        {
            if (!ModdedUnitConfigApi.TryInitialize(out string diagnostic)) Plugin.Logger.LogWarning(diagnostic);
        }

        public void Load()
        {
            IsLoaded = ModdedUnitConfigApi.TryInitialize(out string diagnostic);
            if (IsLoaded) Plugin.Logger.LogInfo(diagnostic);
            else Plugin.Logger.LogWarning(diagnostic);
        }

        public bool Validate() => IsLoaded;
    }
}
