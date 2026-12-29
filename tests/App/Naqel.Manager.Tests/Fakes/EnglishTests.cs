using System.Globalization;
using System.Runtime.CompilerServices;

namespace Naqel.Manager.Tests.Fakes;

/// <summary>
/// Has a test project's tests run in English, as they expect what a plugin says in it, whatever language the computer is in.
/// </summary>
internal static class EnglishTests
{
    [ModuleInitializer]
    internal static void Use()
    {
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
    }
}
