// Config/Sync/ConfigSyncManager.cs
//
// PURPOSE: Multiplayer config sync - clients receive and apply the HOST's config files
// so nobody has to share TOML/CSV files manually before a multiplayer match.
//
// HOW IT WORKS (rides SHCDE-SE 1.41.0's Lobby Mod Settings sync):
// 1. HOST: after ConfigManager.Initialize(), the 10 config files (3 TOML + 7 CSV) are
//    packed into one gzipped blob and stored on ConfigSyncLobbySettings.HostConfigBlob
//    ([SyncHostOnly]). SE pushes it to every client that joins the lobby, with sender
//    identity verification.
// 2. CLIENT: the blob setter fires (authorized-write window), Reconcile() runs. If we
//    are a networked non-host and the host's SyncEnabled is on, the blob is unpacked to
//    BepInEx/config/CrusaderDETweaker/SessionSync/ and the template tiers are re-applied
//    from there (units, structures, damage matrices). ConfigPaths.SessionOverrideDir
//    stays set so the OnStartMap/OnLoadMap session hooks also read the host's Globals.
// 3. CLEANUP: at OnStartMap (Pre) of any session where we are NOT a multiplayer client
//    (singleplayer or hosting), the override is cleared so our own files apply again.
//    Template-table values written from a host blob persist until game restart - that
//    residue is logged as a warning.
//
// IMPORTANT FOR AI AGENTS:
// - NOT synced (v1 limitation): CrusaderDETweaker_GlobalMultipliers.cfg (BepInEx
//   real-time multipliers). Clients keep their own multipliers.
// - Do NOT clear the override from OnUnloadMap: the game fires an unload DURING map
//   start (between the start handler and OnStartMap), which would strip the host
//   globals before they ever apply. The OnStartMap (Pre) guard is the correct spot.
//
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using CrusaderDETweaker.Config.DamageMatrix;
using CrusaderDETweaker.Config.DamageMatrix.Core;
using CrusaderDETweaker.Config.Toml;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;

namespace CrusaderDETweaker.Config.Sync
{
    /// <summary>
    /// Packs the host's config files into a lobby-synced blob and applies a received
    /// host blob on clients by re-running the existing template apply pipeline against
    /// a session override directory.
    /// </summary>
    internal static class ConfigSyncManager
    {
        /// <summary>Set by Plugin after the ViewModel is constructed; used for status text.</summary>
        internal static ConfigSyncLobbySettings LobbySettings;

        private static bool _initialized;
        private static bool _hostConfigApplied;

        /// <summary>Refuse absurd blobs (Steam reliable messages cap at 512 KB anyway).</summary>
        private const int MaxBlobBytes = 256 * 1024;

        private static string SessionSyncDir =>
            Path.Combine(global::BepInEx.Paths.ConfigPath, "CrusaderDETweaker", "SessionSync");

        /// <summary>
        /// Relative names inside the blob. TOMLs sit at the root, CSVs under DamageMatrices/,
        /// mirroring the live config folder so the override directory can reuse the same layout.
        /// </summary>
        private static IEnumerable<KeyValuePair<string, string>> EnumerateSyncedFiles()
        {
            yield return new KeyValuePair<string, string>(Path.GetFileName(ConfigPaths.Units), ConfigPaths.Units);
            yield return new KeyValuePair<string, string>(Path.GetFileName(ConfigPaths.Structures), ConfigPaths.Structures);
            yield return new KeyValuePair<string, string>(Path.GetFileName(ConfigPaths.Globals), ConfigPaths.Globals);

            yield return new KeyValuePair<string, string>("DamageMatrices/" + Path.GetFileName(MatrixPaths.MeleeDamage), MatrixPaths.MeleeDamage);
            yield return new KeyValuePair<string, string>("DamageMatrices/" + Path.GetFileName(MatrixPaths.RangedDamage), MatrixPaths.RangedDamage);
            yield return new KeyValuePair<string, string>("DamageMatrices/" + Path.GetFileName(MatrixPaths.EunuchAoeDamage), MatrixPaths.EunuchAoeDamage);
            yield return new KeyValuePair<string, string>("DamageMatrices/" + Path.GetFileName(MatrixPaths.BallistaDamage), MatrixPaths.BallistaDamage);
            yield return new KeyValuePair<string, string>("DamageMatrices/" + Path.GetFileName(MatrixPaths.UnitFireDamage), MatrixPaths.UnitFireDamage);
            yield return new KeyValuePair<string, string>("DamageMatrices/" + Path.GetFileName(MatrixPaths.BedouinHeal), MatrixPaths.BedouinHeal);
            yield return new KeyValuePair<string, string>("DamageMatrices/" + Path.GetFileName(MatrixPaths.BuildingFireDamage), MatrixPaths.BuildingFireDamage);
        }

        /// <summary>
        /// Register the session guard. Called once from Plugin after ConfigManager.Initialize().
        /// </summary>
        internal static void Initialize()
        {
            if (_initialized) return;
            _initialized = true;

            // Starting any session in which we are NOT a multiplayer client (singleplayer
            // or hosting) must run on our OWN configs. Pre fires before the session hooks
            // (Post) read the Globals file, so clearing here is race-free.
            MapLoaderR3EventHooks.OnStartMap.Observable
                .Where(args => args.Phase == EventHookPhase.Pre)
                .Subscribe(_ =>
                {
                    if (_hostConfigApplied && !IsNetworkedClient())
                        ClearSessionOverride("session is not a multiplayer client session");
                });

            Plugin.Logger.LogInfo("[ConfigSync] Initialized (session guard registered).");
        }

        private static bool IsNetworkedClient()
        {
            try
            {
                return GameNetworkAPI.IsNetworkedEnvironment() && !GameNetworkAPI.IsLocalHost();
            }
            catch (Exception ex)
            {
                // Fail toward "not a client": never apply someone else's config on an
                // indeterminate network state.
                Plugin.Logger.LogWarning($"[ConfigSync] Network state query failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Pack this machine's current config files into a gzipped blob.
        /// Called on every machine after config generation; only the lobby host's copy
        /// is ever broadcast (the property is [SyncHostOnly]).
        /// </summary>
        internal static byte[] BuildLocalBlob()
        {
            try
            {
                using (var ms = new MemoryStream())
                {
                    using (var gz = new GZipStream(ms, CompressionMode.Compress, leaveOpen: true))
                    using (var writer = new BinaryWriter(gz))
                    {
                        var present = new List<KeyValuePair<string, byte[]>>();
                        foreach (var file in EnumerateSyncedFiles())
                        {
                            if (!File.Exists(file.Value)) continue;
                            present.Add(new KeyValuePair<string, byte[]>(file.Key, File.ReadAllBytes(file.Value)));
                        }

                        writer.Write(present.Count);
                        foreach (var entry in present)
                        {
                            writer.Write(entry.Key);
                            writer.Write(entry.Value.Length);
                            writer.Write(entry.Value);
                        }
                    }

                    var blob = ms.ToArray();
                    Plugin.Logger.LogInfo($"[ConfigSync] Local config blob built ({blob.Length / 1024.0:F1} KB).");
                    return blob;
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"[ConfigSync] Failed to build local config blob: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Decide what to do with the current (blob, syncEnabled) pair. Called from both
        /// ViewModel setters so property arrival order does not matter.
        /// </summary>
        internal static void Reconcile(byte[] blob, bool syncEnabled)
        {
            // Hosts and singleplayer never apply a received blob (their own copy is the
            // authority). This also covers the startup path where LobbyModSettingsStorage
            // restores persisted values through the same setters.
            if (!IsNetworkedClient()) return;

            if (!syncEnabled)
            {
                if (_hostConfigApplied) ClearSessionOverride("host disabled config sync");
                LobbySettings?.SetStatus("Host has config sync disabled - your local stats apply.");
                return;
            }

            if (blob == null || blob.Length == 0) return;
            ApplyHostBlob(blob);
        }

        private static void ApplyHostBlob(byte[] blob)
        {
            if (blob.Length > MaxBlobBytes)
            {
                Plugin.Logger.LogError($"[ConfigSync] Host blob rejected: {blob.Length} B exceeds {MaxBlobBytes} B cap.");
                return;
            }

            try
            {
                int fileCount = UnpackToSessionDir(blob);

                ConfigPaths.SessionOverrideDir = SessionSyncDir;
                ConfigLoader.ApplyAllUnitConfigs();
                ConfigLoader.ApplyAllStructureConfigs();
                DamageMatrixManager.LoadAll();
                // Globals are NOT applied here (no session exists in the lobby). The
                // OnStartMap/OnLoadMap session hooks read ConfigPaths.Globals, which now
                // resolves into SessionSync, so the host's globals apply at map start.

                _hostConfigApplied = true;
                Plugin.Logger.LogInfo($"[ConfigSync] Applied host config ({fileCount} files). Host stats are in effect for this session.");
                LobbySettings?.SetStatus($"Synced: host config applied ({fileCount} files).");
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"[ConfigSync] Failed to apply host config: {ex.Message}");
                ClearSessionOverride("apply failed");
                LobbySettings?.SetStatus("Sync FAILED - your local stats apply. See log.");
            }
        }

        private static int UnpackToSessionDir(byte[] blob)
        {
            // Refresh the staging dir file-by-file (no recursive delete by policy).
            Directory.CreateDirectory(SessionSyncDir);
            Directory.CreateDirectory(Path.Combine(SessionSyncDir, "DamageMatrices"));

            int fileCount;
            using (var ms = new MemoryStream(blob))
            using (var gz = new GZipStream(ms, CompressionMode.Decompress))
            using (var reader = new BinaryReader(gz))
            {
                fileCount = reader.ReadInt32();
                if (fileCount < 0 || fileCount > 64)
                    throw new InvalidDataException($"Implausible file count {fileCount}");

                for (int i = 0; i < fileCount; i++)
                {
                    string relName = reader.ReadString();
                    int length = reader.ReadInt32();
                    if (length < 0 || length > MaxBlobBytes)
                        throw new InvalidDataException($"Implausible entry size {length} for [{relName}]");

                    // The blob only ever contains our fixed file set, but never trust
                    // received paths: strip any directory traversal.
                    if (relName.Contains("..") || Path.IsPathRooted(relName))
                        throw new InvalidDataException($"Rejected path [{relName}]");

                    byte[] data = reader.ReadBytes(length);
                    string dest = Path.Combine(SessionSyncDir, relName.Replace('/', Path.DirectorySeparatorChar));
                    File.WriteAllBytes(dest, data);
                }
            }

            return fileCount;
        }

        /// <summary>
        /// Stop reading from the host's files. Template values already written from a host
        /// blob remain in the game's tables until restart - warned, not silently wrong.
        /// </summary>
        internal static void ClearSessionOverride(string reason)
        {
            if (ConfigPaths.SessionOverrideDir == null && !_hostConfigApplied) return;

            ConfigPaths.SessionOverrideDir = null;

            if (_hostConfigApplied)
            {
                // Re-apply our own template files so explicit local overrides win again.
                // Properties the HOST overrode that our files leave at the -1 sentinel keep
                // the host's value until the game restarts (the sentinel means "don't touch").
                try
                {
                    ConfigLoader.ApplyAllUnitConfigs();
                    ConfigLoader.ApplyAllStructureConfigs();
                    DamageMatrixManager.LoadAll();
                }
                catch (Exception ex)
                {
                    Plugin.Logger.LogError($"[ConfigSync] Re-applying local configs failed: {ex.Message}");
                }

                Plugin.Logger.LogWarning(
                    $"[ConfigSync] Host config override cleared ({reason}). Local configs re-applied; " +
                    "stats the host changed but your files leave at -1 keep the host's values until the game restarts.");
                LobbySettings?.SetStatus("Local configs restored (restart clears all host residue).");
            }

            _hostConfigApplied = false;
        }
    }
}
