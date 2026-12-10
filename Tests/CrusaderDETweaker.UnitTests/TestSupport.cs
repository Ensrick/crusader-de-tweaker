// Tests/CrusaderDETweaker.UnitTests/TestSupport.cs
//
// PURPOSE: Shared test plumbing.
// - The linked plugin code keeps static state (Plugin.Logger, TemplateBaseline, ConfigPaths flags), so the tests run
//   one at a time.
// - TempDir: a throw-away folder per test under the system temp directory.
//
using System;
using System.IO;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace CrusaderDETweaker.UnitTests
{
    internal sealed class TempDir : IDisposable
    {
        internal string Path { get; }

        internal TempDir()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cdt-unittests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        internal string File(string name) => System.IO.Path.Combine(Path, name);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
