namespace DeveloperCli.Utilities;

public static class DeveloperCliBuild
{
    /// <summary>
    ///     The CLI rebuilds itself with findings as warnings, so that a finding never stops it from starting. Building
    ///     and linting it set DeveloperCliStrict instead, which developer-cli/Directory.Build.props turns into warnings
    ///     as errors and an output folder of its own.
    /// </summary>
    public const string StrictBuildCommand = "dotnet build DeveloperCli.slnx -p:DeveloperCliStrict=true";
}
