// Tests/CrusaderDETweaker.UnitTests/Stubs/PathsStub.cs
//
// PURPOSE: Test-only stand-in for BepInEx.Paths. Config/Toml/ConfigPaths.cs (and through it
//          Config/DamageMatrix/Core/MatrixPaths.cs) build every config path on Paths.ConfigPath; in the game that is
//          <game>\BepInEx\config. Here it is a per-run folder under the system temp directory, so a test can never
//          touch a real game install.
//
using System;
using System.IO;

namespace BepInEx
{
    internal static class Paths
    {
        internal static readonly string ConfigPath =
            Path.Combine(Path.GetTempPath(), "cdt-unittests-" + Guid.NewGuid().ToString("N"), "config");
    }
}
