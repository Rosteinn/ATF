using System.Reflection;

namespace ATF;

internal static class BuildInfo
{
    // The About page, request headers and published archive share the product version.
    public static readonly string Version = typeof(BuildInfo).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
    public static readonly string UserAgent = $"ATF/{Version} (AnimeTvFilmManager, Windows)";
}
