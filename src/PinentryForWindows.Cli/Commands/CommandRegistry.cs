// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Cli.Commands;

/// <summary>Dispatches the first argument to a registered command and owns --help, help and --version.</summary>
public sealed class CommandRegistry(ProductInfo product, TextWriter? output = null, TextWriter? error = null) {
  private readonly List<ICliCommand> _commands = [];

  private ICommandFallback? _fallback;

  public IReadOnlyList<ICliCommand> Commands => _commands;

  /// <summary>Hands names no registered command claims to <paramref name="fallback" />; commands always win.</summary>
  public CommandRegistry UseFallback(ICommandFallback fallback) {
    _fallback = fallback;
    return this;
  }

  public CommandRegistry Add(ICliCommand command) {
    if (Find(command.Name) is not null) {
      throw new InvalidOperationException($"The command '{command.Name}' is registered twice.");
    }

    _commands.Add(command);
    return this;
  }

  public async Task<int> RunAsync(string[] args, CancellationToken ct) {
    args = CliOutput.StripGlobalOptions(args);
    switch (args) {
      case ["--version" or "-V"]:
        CliOutput.WriteHeaderLine(CliOutput.CreateConsole(output), product);
        return 0;
      case ["--help" or "-h"] or ["help"]:
        WriteHelp(output);
        return 0;
      case ["help", var name] when Find(name) is { } command:
        command.WriteHelp(CliOutput.CreateConsole(output));
        return 0;
      case [var name, "--help" or "-h"] when Find(name) is { } command:
        command.WriteHelp(CliOutput.CreateConsole(output));
        return 0;
      case [var name, ..] when Find(name) is { } command:
        return await command.RunAsync(args[1..], ct).ConfigureAwait(false);
      case ["help", var name] when _fallback is not null && !name.StartsWith('-'):
        return await RunFallbackAsync(name, ["--help"], ct).ConfigureAwait(false);
      case [var name, ..] when _fallback is not null && !name.StartsWith('-'):
        return await RunFallbackAsync(name, args[1..], ct).ConfigureAwait(false);
      default:
        return ReportUnknown();
    }
  }

  [SuppressMessage("ReSharper", "MemberCanBePrivate.Global",
    Justification = "Part of the registry contract, so a host can print the overview outside RunAsync.")]
  public void WriteHelp(TextWriter? target = null) {
    var console = CliOutput.CreateConsole(target);
    CliOutput.WriteHeaderLine(console, product);
    console.MarkupLine(Markup.Escape(product.Tagline));
    console.WriteLine();
    console.MarkupLine(
      $"[{ACCENT}]Usage:[/] [{COMMAND}]{product.Executable}[/] [{ARGUMENT}][[OPTIONS]][/] [{ARGUMENT}][[COMMAND]][/]");
    console.WriteLine();
    CliOutput.WriteList(console, "Options:", [
      ($"[{COMMAND}]-h, --help[/]", "Print help"),
      ($"[{COMMAND}]-V, --version[/]", "Print version and license"),
      ($"[{COMMAND}]--no-color[/]", "Disable colored output (applies to any command)")
    ]);
    CliOutput.WriteList(console, "Commands:", _commands.OrderBy(static command => command.Group)
      .Select(static command => ($"[{COMMAND}]{command.Name}[/]", command.Summary)).ToArray());
    if (_fallback?.ListCommands() is { Count: > 0 } modules) {
      CliOutput.WriteList(console, "Modules:", modules
        .Select(static module => ($"[{COMMAND}]{Markup.Escape(module.Name)}[/]", module.Summary)).ToArray());
    }

    console.MarkupLine(
      $"See '[{COMMAND}]{product.Executable} <command> --help[/]' for more information on a specific command.");
  }

  private async Task<int> RunFallbackAsync(string name, string[] args, CancellationToken ct)
    => await _fallback!.TryRunAsync(name, args, ct).ConfigureAwait(false) ?? ReportUnknown();

  private int ReportUnknown() {
    WriteError(ErrorReporter.Format(ErrorCode.UnknownCommand, fix: product.Executable + " --help"));
    WriteHelp(error ?? Console.Error);
    return 2;
  }

  private ICliCommand? Find(string name)
    => _commands.Find(command => string.Equals(command.Name, name, StringComparison.Ordinal));

  private void WriteError(string text) {
    try { (error ?? Console.Error).Write(text); }
    catch (Exception failure) when (failure is IOException or ObjectDisposedException) {
      // Reporting must not replace the original failure.
    }
  }
}
