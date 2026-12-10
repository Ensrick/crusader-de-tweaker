// Tests/CrusaderDETweaker.UnitTests/Stubs/NamespaceStubs.cs
//
// PURPOSE: Two linked files carry a using directive they never use:
//          Config/DamageMatrix/Core/CsvHelper.cs          -> using SHCDESE.Interop;
//          Config/Toml/Core/Helpers/ErrorHandlingHelper.cs -> using BepInEx.Logging;
//          A namespace exists for the compiler only when it holds a type, so each gets one empty placeholder.
//
// IMPORTANT FOR AI AGENTS:
// - Do NOT add game, Script Extender or BepInEx types here. If one of those files starts to use a real type from
//   these namespaces, this project stops compiling on purpose: move the pure part out, or drop the file from the
//   project and list it as a refactor candidate in README.md.
//
namespace SHCDESE.Interop
{
    internal static class UnusedUsingPlaceholder { }
}

namespace BepInEx.Logging
{
    internal static class UnusedUsingPlaceholder { }
}
