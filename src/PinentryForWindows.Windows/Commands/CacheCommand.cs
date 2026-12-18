// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Windows.Cache;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Windows.Commands;

internal sealed class CacheCommand : ICliCommand {
  public string Name => "cache";
  public string Summary => "Manage the Windows Hello-protected passphrase cache";
  public CommandGroup Group => CommandGroup.Platform;

  public void WriteHelp(IAnsiConsole console) {
    console.MarkupLine($"[{ACCENT}]Usage:[/] [{COMMAND}]pfw cache clear[/] [{ARGUMENT}][[<KEY|DIR>]][/]");
    console.WriteLine();
    CliOutput.WriteList(console, "Commands:", [
      ($"[{COMMAND}]clear[/] [{ARGUMENT}][[<KEY|DIR>]][/]",
        "Clear all entries, a local 40-hex keygrip, or an explicit data dir")
    ]);
  }

  public async Task<int> RunAsync(string[] args, CancellationToken ct) {
    if (args is not ["clear", ..]) {
      ErrorReporter.Report(ErrorCode.UnknownCommand, fix: "pfw cache --help");
      return 2;
    }

    return await ClearAsync(args[1..], ct).ConfigureAwait(false);
  }

  private static async Task<int> ClearAsync(string[] tail, CancellationToken ct) {
    if (tail.Length > 1) {
      ErrorReporter.Report(ErrorCode.InvalidOption, "cache clear accepts at most one argument",
        "pfw cache --help");
      return 2;
    }

    var credentialRemoved = true;
    if (tail.Length == 0) {
      credentialRemoved = await PinentryPaths.CreateCache().ClearAllAsync(ct).ConfigureAwait(false);
    }
    else if (TryGrip(tail[0], out var grip)) {
      await PinentryPaths.CreateCache().RemoveAsync("windows", grip, ct).ConfigureAwait(false);
    }
    else if (LooksLikeDirectory(tail[0])) {
      credentialRemoved = await new WindowsPrfCache(Path.Combine(Path.GetFullPath(tail[0]), "cache"),
        new NativeWebAuthnPrf()).ClearAllAsync(ct).ConfigureAwait(false);
    }
    else {
      ErrorReporter.Report(ErrorCode.InvalidValue, "the argument is neither a 40-digit keygrip nor a directory",
        "pfw cache --help");
      return 2;
    }

    Console.WriteLine("Pinentry cache cleared (if present).");
    if (!credentialRemoved) {
      Console.WriteLine("The Windows Hello passkey could not be removed; if \"Pinentry for Windows\" is still " +
                        "listed under Settings > Accounts > Passkeys, delete it there.");
    }

    return 0;
  }

  private static bool TryGrip(string value, out string grip) {
    grip = value.Length == 42 && value[1] == '/' && value[0] is 'n' or 's' or 'u'
      ? value[2..]
      : value;
    if (grip.Length != 40 ||
        !grip.All(Uri.IsHexDigit)) {
      return false;
    }

    grip = grip.ToUpperInvariant();
    return true;
  }

  private static bool LooksLikeDirectory(string value)
    => Directory.Exists(value) || Path.IsPathFullyQualified(value) || value.StartsWith('.') || value.Contains('\\') ||
       value.Contains('/') &&
       !value.StartsWith("n/", StringComparison.Ordinal) &&
       !value.StartsWith("s/", StringComparison.Ordinal) &&
       !value.StartsWith("u/", StringComparison.Ordinal);
}
