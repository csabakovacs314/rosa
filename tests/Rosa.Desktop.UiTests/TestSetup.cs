using System.Runtime.CompilerServices;

namespace Rosa.Desktop.UiTests;

internal static class TestSetup
{
    /// <summary>The library tests start in the library; the Home tests open Home themselves.</summary>
    [ModuleInitializer]
    internal static void Init() => AppSettings.DefaultStartOnHome = false;
}
