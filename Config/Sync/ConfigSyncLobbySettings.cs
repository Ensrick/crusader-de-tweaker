// Config/Sync/ConfigSyncLobbySettings.cs
//
// PURPOSE: Lobby Mod Settings ViewModel for multiplayer config sync (SHCDE-SE 1.41.0+).
// Registered in Plugin.Awake() as the "Unit Stat Editor" tab of SE's lobby mod-settings
// hub. Backing XAML: Override/ScriptExtenderUI/CDTLobbySettings.xaml.
//
// SYNC MODEL:
// - SyncEnabled  [SyncHostOnly]: host's on/off switch for the whole feature.
// - HostConfigBlob [SyncHostOnly]: the host's packed config files (built by
//   ConfigSyncManager.BuildLocalBlob). SE broadcasts it to clients and pushes it to
//   late joiners automatically; SE's authorized-write window lets the verified host
//   value through this setter on clients.
// - Status (no attribute): local-only UI text, never synced or persisted.
//
// IMPORTANT FOR AI AGENTS:
// - Both setters funnel into ConfigSyncManager.Reconcile so property ARRIVAL ORDER does
//   not matter (SE may deliver SyncEnabled before or after the blob).
// - SetLocalBlob writes the backing field directly WITHOUT OnPropertyChanged: at init
//   there is no lobby to broadcast to, and SE's join-push reads current values via
//   reflection, so a change notification is unnecessary and would be pure noise.
//
using SHCDESE.API.Components.Network;
using SHCDESE.ViewModels;

namespace CrusaderDETweaker.Config.Sync
{
    /// <summary>
    /// Host-authoritative lobby settings for config sync. See file header for the model.
    /// </summary>
    public class ConfigSyncLobbySettings : LobbyModSettingsBaseViewModel
    {
        private bool _syncEnabled = true;
        private byte[] _hostConfigBlob;
        private string _status = "Join a lobby to sync with the host.";

        /// <summary>
        /// Host switch: when on, joining players receive and use the host's Unit Stat
        /// Editor configs for the session. When off, everyone plays on their own files.
        /// </summary>
        [SyncHostOnly]
        public bool SyncEnabled
        {
            get => _syncEnabled;
            set
            {
                SetSynced(ref _syncEnabled, value);
                ConfigSyncManager.Reconcile(_hostConfigBlob, _syncEnabled);
            }
        }

        /// <summary>
        /// The host's packed config files (gzip container, see ConfigSyncManager).
        /// On clients the verified host broadcast lands here and triggers the apply.
        /// </summary>
        [SyncHostOnly]
        public byte[] HostConfigBlob
        {
            get => _hostConfigBlob;
            set
            {
                SetSynced(ref _hostConfigBlob, value);
                ConfigSyncManager.Reconcile(_hostConfigBlob, _syncEnabled);
            }
        }

        /// <summary>Local-only status line shown in the panel. Not synced, not persisted.</summary>
        public string Status
        {
            get => _status;
        }

        /// <summary>Update the panel status text (called by ConfigSyncManager).</summary>
        internal void SetStatus(string text)
        {
            _status = text;
            OnPropertyChanged(nameof(Status));
        }

        /// <summary>
        /// Install this machine's own blob at init without broadcasting (see file header).
        /// </summary>
        internal void SetLocalBlob(byte[] blob)
        {
            if (blob != null && blob.Length > 0)
                _hostConfigBlob = blob;
        }
    }
}
