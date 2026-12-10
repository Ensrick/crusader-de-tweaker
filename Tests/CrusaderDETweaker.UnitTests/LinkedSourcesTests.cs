// Tests/CrusaderDETweaker.UnitTests/LinkedSourcesTests.cs
//
// PURPOSE: Keeps this project honest about what it tests:
// - every plugin file it links is one the plugin really compiles (CrusaderDETweaker.csproj), so a file dropped from
//   the mod cannot keep passing here as dead code;
// - the plugin compiles nothing from this folder, so test code and stand-ins never ship in the mod.
//
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace CrusaderDETweaker.UnitTests
{
    public class LinkedSourcesTests
    {
        private const string TestFolder = @"Tests\CrusaderDETweaker.UnitTests\";

        [Fact]
        public void Every_linked_file_is_compiled_by_the_plugin_and_the_plugin_compiles_nothing_from_here()
        {
            string root = RepoRoot();
            var plugin = CompileItems(Path.Combine(root, "CrusaderDETweaker.csproj"));
            var linked = CompileItems(Path.Combine(root, "Tests", "CrusaderDETweaker.UnitTests", "CrusaderDETweaker.UnitTests.csproj"))
                .Select(p => p.Replace('/', '\\'))
                .Where(p => p.StartsWith(@"..\..\", StringComparison.Ordinal))
                .Select(p => p.Substring(6))
                .ToList();

            Assert.NotEmpty(linked);
            Assert.All(linked, file => Assert.Contains(file, plugin));
            Assert.DoesNotContain(plugin, file => file.StartsWith(TestFolder, StringComparison.OrdinalIgnoreCase));
        }

        private static string[] CompileItems(string project) =>
            XDocument.Load(project).Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(i => i != null)
                .Select(i => i.Replace('/', '\\'))
                .ToArray();

        private static string RepoRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "CrusaderDETweaker.csproj")))
                    return dir.FullName;
            throw new InvalidOperationException("CrusaderDETweaker.csproj not found above " + AppContext.BaseDirectory);
        }
    }
}
