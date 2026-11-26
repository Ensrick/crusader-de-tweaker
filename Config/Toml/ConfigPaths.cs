// Config/Toml/ConfigPaths.cs
//
// PURPOSE: Centralizes file paths for TOML configuration files.
//
// USAGE:
// - Units: Path to unit properties TOML file
// - Structures: Path to structure properties TOML file
//
// IMPORTANT FOR AI AGENTS:
// - All TOML file paths should use this class (don't hardcode paths)
// - Uses BepInEx Paths.ConfigPath for consistent config directory resolution
// - File paths are in %APPDATA%\BepInEx\config\ (not game directory)
//
using System.IO;
using BepInEx;

namespace CrusaderDETweaker.Config.Toml
{
    /// <summary>
    /// File path management for TOML configuration files.
    ///
    /// Centralizes all TOML file paths to ensure consistency and enable easy path changes.
    ///
    /// Config files are located in: %APPDATA%\BepInEx\config\CrusaderDETweaker\
    /// Full path example: C:\Users\[Username]\AppData\Roaming\BepInEx\config\CrusaderDETweaker\CrusaderDETweaker_*.toml
    ///
    /// This uses BepInEx's Paths.ConfigPath which automatically resolves to the correct config directory.
    /// </summary>
    internal static class ConfigPaths
    {
        /// <summary>
        /// When set (multiplayer client with host config sync active), all TOML and CSV
        /// reads resolve into this directory instead of the live config folder, so the
        /// apply pipeline and session hooks consume the HOST's files unchanged. Generation
        /// only runs at init (before any lobby exists), so generated files never land here.
        /// Managed exclusively by Config.Sync.ConfigSyncManager.
        /// </summary>
        internal static string SessionOverrideDir;

        /// <summary>
        /// Base config directory path (from BepInEx Paths.ConfigPath + plugin subfolder).
        /// Typically: %APPDATA%\BepInEx\config\CrusaderDETweaker\
        /// </summary>
        private static string ConfigDir => SessionOverrideDir ?? Path.Combine(Paths.ConfigPath, "CrusaderDETweaker");

        internal static string Units => Path.Combine(ConfigDir, "CrusaderDETweaker_Units.toml");
        internal static string Structures => Path.Combine(ConfigDir, "CrusaderDETweaker_Structures.toml");
        internal static string Globals => Path.Combine(ConfigDir, "CrusaderDETweaker_GameplaySettings.toml");

        // Future file ideas
        //internal static string UnitsMilitary => Path.Combine(ConfigDir, "CrusaderDETweaker_Units_Military.toml");
        //internal static string UnitsWorkers => Path.Combine(ConfigDir, "CrusaderDETweaker_Units_Workers.toml");
        //internal static string UnitsAnimals => Path.Combine(ConfigDir, "CrusaderDETweaker_Units_Animals.toml");
    }
}
