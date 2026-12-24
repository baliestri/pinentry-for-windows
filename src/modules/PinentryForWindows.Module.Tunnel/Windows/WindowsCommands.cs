// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Module.Tunnel.Commands;
using PinentryForWindows.Module.Tunnel.Config;

namespace PinentryForWindows.Module.Tunnel.Windows;

internal static class WindowsCommands {
  public static IEnumerable<ICliCommand> Create(TunnelConfigStore store, Func<ProcessStartInfo, Process?> start) {
    yield return Permission("allow", "grant", "Let a WSL2 client use a target", start);
    yield return Permission("deny", "revoke", "Take a target away from a WSL2 client", start);
    yield return new TunnelCommand("status", "Show which targets are enabled", string.Empty,
      (args, _) => Task.FromResult(args.Length == 0 ? Status(store) : TunnelCommand.Misuse("status")),
      CommandGroup.Platform);
    yield return new TunnelCommand("configure", "Choose what to forward", "[--yes]",
      (args, _) => Task.FromResult(args is [] or ["--yes" or "-y"]
        ? Configure(store, args.Length > 0)
        : TunnelCommand.Misuse("configure")));
  }

  /// <summary>The pfw command behind allow and deny, or <see langword="null" /> when the arguments are wrong.</summary>
  internal static string[]? GrantArguments(string verb, string[] args)
    => args is [var client, var name] && !client.StartsWith('-') && TunnelTargets.TryParse(name, out var target)
      ? ["client", verb, client, target.Protocol()]
      : null;

  /// <summary>pfw owns the permissions, so it makes the change and reports its own errors.</summary>
  private static TunnelCommand Permission(string name, string verb, string summary,
    Func<ProcessStartInfo, Process?> start)
    => new(name, summary, "<CLIENT> <gpg|ssh>", async (args, _) =>
    {
      if (GrantArguments(verb, args) is not { } arguments) {
        return TunnelCommand.Misuse(name);
      }

      using var pfw = start(CoreProcess.Command(arguments)) ??
                      throw new CodedException(ErrorCode.ExecutablePathUnavailable);
      await pfw.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
      return pfw.ExitCode;
    }, CommandGroup.Platform);

  private static int Status(TunnelConfigStore store) {
    var config = store.Load();
    TunnelSetup.WriteTargets(config);
    Console.WriteLine("'pfw client list' shows which clients may use them.");
    return config.EnabledTargets().Count > 0 ? 0 : 1;
  }

  private static int Configure(TunnelConfigStore store, bool assumeYes) {
    foreach (var target in TunnelSetup.ChooseTargets(store, assumeYes).EnabledTargets())
      Console.WriteLine($"Allow each WSL2 client to use it: pfw tunnel allow <client> {target.Name()}");

    Console.WriteLine("'pfw client list' shows the paired clients and what they may use.");
    return 0;
  }
}
