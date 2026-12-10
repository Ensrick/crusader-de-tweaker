// Tests/CrusaderDETweaker.UnitTests/OnLoadSuiteTests.cs
//
// PURPOSE: Runs the plugin's own on-load test suites (Tests/*Test.cs, normally started by CoreTestRunner at every game
//          launch) that need no game objects, so CI catches a regression before anyone launches the game.
//
// NOT HERE: the TemplateBaseline, TeamColors, ApothecaryHealing, LobbyMaxCounts, Economy, GameActionGate and UnitPatch
//           suites. They use Script Extender or Unity types and run only in the game (see README.md, refactor candidates).
//
using System;
using CrusaderDETweaker.Config.Core;
using CrusaderDETweaker.Tests;
using Xunit;
using Xunit.Abstractions;

namespace CrusaderDETweaker.UnitTests
{
    public class OnLoadSuiteTests
    {
        private readonly ITestOutputHelper _output;

        public OnLoadSuiteTests(ITestOutputHelper output) => _output = output;

        [Theory]
        [InlineData("PropertyHandler")]
        [InlineData("PropertyRegistry")]
        [InlineData("EntityProcessor")]
        [InlineData("CsvHelper")]
        [InlineData("ConfigSync")]
        [InlineData("UnitIdsHits")]
        public void Suite_passes_outside_the_game(string suite)
        {
            Func<(bool passed, int testCount)> run = Lookup(suite);

            Plugin.Logger.Clear();
            // Same as CoreTestRunner: the suites' mock handlers must not enter the game-wide baseline.
            TemplateBaseline.Recording = false;
            (bool passed, int testCount) result;
            try
            {
                result = run();
            }
            finally
            {
                TemplateBaseline.Recording = true;
            }

            _output.WriteLine(suite + ": " + result.testCount + " checks, " + (result.passed ? "passed" : "FAILED"));
            Assert.True(result.testCount > 0, suite + " ran no checks");
            // Some checks provoke an error log on purpose, so the suite's own verdict decides, not the log.
            Assert.True(result.passed, suite + " failed:\n" + Plugin.Logger.Dump());
        }

        private static Func<(bool, int)> Lookup(string suite)
        {
            switch (suite)
            {
                case "PropertyHandler": return PropertyHandlerTest.RunTests;
                case "PropertyRegistry": return PropertyRegistryTest.RunTests;
                case "EntityProcessor": return EntityProcessorTest.RunTests;
                case "CsvHelper": return CsvHelperTest.RunTests;
                case "ConfigSync": return ConfigSyncTest.RunTests;
                case "UnitIdsHits": return UnitIdsHitsTest.RunTests;
                default: throw new ArgumentOutOfRangeException(nameof(suite), suite, null);
            }
        }
    }
}
