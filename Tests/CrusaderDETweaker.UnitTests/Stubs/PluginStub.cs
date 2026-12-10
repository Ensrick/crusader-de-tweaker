// Tests/CrusaderDETweaker.UnitTests/Stubs/PluginStub.cs
//
// PURPOSE: Test-only stand-in for the plugin class. The linked plugin sources use exactly one member of it,
//          Plugin.Logger (LogInfo / LogWarning / LogError / LogDebug), so this replaces the BepInEx
//          ManualLogSource with a recorder the tests can read.
//
// IMPORTANT FOR AI AGENTS:
// - Never link Plugin.cs here: it is a BaseUnityPlugin and needs BepInEx, Unity and the Script Extender.
// - Stand in for logging (and BepInEx.Paths, see PathsStub.cs) only. A linked file that needs a game or Script
//   Extender type stays out of this project and goes on the refactor list in README.md instead.
//
using System.Collections.Generic;
using System.Linq;

namespace CrusaderDETweaker
{
    internal static class Plugin
    {
        internal static readonly TestLog Logger = new TestLog();
    }

    /// <summary>Records every log line, with its level, for assertions.</summary>
    internal sealed class TestLog
    {
        private readonly object _gate = new object();
        private readonly List<KeyValuePair<string, string>> _lines = new List<KeyValuePair<string, string>>();

        public string SourceName => "CrusaderDETweaker";

        public void LogInfo(object data) => Add("Info", data);
        public void LogWarning(object data) => Add("Warning", data);
        public void LogError(object data) => Add("Error", data);
        public void LogDebug(object data) => Add("Debug", data);

        private void Add(string level, object data)
        {
            lock (_gate) _lines.Add(new KeyValuePair<string, string>(level, data?.ToString() ?? string.Empty));
        }

        public void Clear()
        {
            lock (_gate) _lines.Clear();
        }

        public List<string> Lines(string level)
        {
            lock (_gate) return _lines.Where(l => l.Key == level).Select(l => l.Value).ToList();
        }

        public string Dump()
        {
            lock (_gate) return string.Join("\n", _lines.Select(l => "[" + l.Key + "] " + l.Value));
        }
    }
}
