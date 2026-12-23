using System.CommandLine;
using System.Text.RegularExpressions;
using DeveloperCli.Installation;
using DeveloperCli.Utilities;
using SharedKernel.Configuration;
using Spectre.Console;

namespace DeveloperCli.Commands;

/// <summary>
///     Lints the tool schemas the local MCP endpoint publishes with the MCP Inspector's command-line mode. It reuses the
///     sign-in the Inspector's web client did for this checkout and never starts one itself.
/// </summary>
public sealed partial class McpLintCommand : Command
{
    private const int AuthenticationExitCode = 3;

    private const int UnreachableExitCode = 4;

    public McpLintCommand() : base("mcp-lint", "Lints the local MCP endpoint's tool schemas with the MCP Inspector and fails on any finding")
    {
        var serverUrlOption = new Option<string?>("--server-url") { Description = "The MCP endpoint to lint (default: this checkout's local /mcp endpoint)" };

        Options.Add(serverUrlOption);

        SetAction(parseResult => Execute(parseResult.GetValue(serverUrlOption)));
    }

    // The Inspector ends its report with this line when a schema has a finding, and prints nothing for a clean list.
    [GeneratedRegex(@"\d+ errors?, \d+ warnings? across \d+ tools?")]
    private static partial Regex FindingsSummary();

    private static void Execute(string? serverUrl)
    {
        Prerequisite.Ensure(Prerequisite.Node);

        serverUrl ??= $"{Environment.GetEnvironmentVariable("PUBLIC_URL") ?? $"https://app.dev.localhost:{RunCommand.Ports.AppGateway}"}/mcp";
        AnsiConsole.MarkupLine($"[blue]Linting the tool schemas published by {Markup.Escape(serverUrl)}...[/]");

        // On Windows npx is a batch file, which only cmd can start. The URL is quoted so that cmd leaves an ampersand
        // in a query string alone.
        var result = ProcessHelper.ExecuteQuietly(
            $"{(Configuration.IsWindows ? "cmd /C npx" : "npx")} -y {McpInspector.Package} --cli --server-url \"{serverUrl}\" --transport http --method tools/list --stored-auth-only --strict",
            Configuration.SourceCodeFolder,
            ("MCP_STORAGE_DIR", McpInspector.GetStorageDirectory(Configuration.SourceCodeFolder)),
            ("NODE_EXTRA_CA_CERTS", McpInspector.DevelopmentCertificatePem)
        );

        if (result.ExitCode == AuthenticationExitCode)
        {
            AnsiConsole.MarkupLine("[red]The MCP Inspector has no usable sign-in for this endpoint[/]");
            AnsiConsole.MarkupLine("[yellow]Start the mcp-inspector resource in the Aspire dashboard, connect and sign in once, then run this command again[/]");
            Environment.Exit(1);
        }

        if (result.ExitCode == UnreachableExitCode)
        {
            AnsiConsole.MarkupLine($"[red]Could not reach {Markup.Escape(serverUrl)}[/]");
            AnsiConsole.MarkupLine($"[yellow]Start Aspire with '{Configuration.AliasName} restart' and run this command again[/]");
            Environment.Exit(1);
        }

        // The Inspector fails only on errors. Warnings are schemas that some AI clients handle and others reject, so
        // they fail this command too.
        var hasFindings = FindingsSummary().IsMatch(result.StdErr);
        if (result.Success && !hasFindings)
        {
            AnsiConsole.MarkupLine("[green]All published tool schemas passed the MCP Inspector lint[/]");
            return;
        }

        AnsiConsole.WriteLine(result.StdErr.Trim());
        AnsiConsole.MarkupLine(hasFindings
            ? "[red]Fix the tool schema findings above; warnings fail this command as well as errors[/]"
            : $"[red]The MCP Inspector failed with exit code {result.ExitCode}[/]"
        );
        Environment.Exit(1);
    }
}
