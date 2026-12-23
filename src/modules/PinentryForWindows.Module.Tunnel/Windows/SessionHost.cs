// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Module.Tunnel.Config;

namespace PinentryForWindows.Module.Tunnel.Windows;

/// <summary>
///   <c>pfw-tunnel --pfw-session &lt;protocol&gt; &lt;origin&gt;</c>: one client session, already authenticated and
///   authorized by the broker, on stdin and stdout.
/// </summary>
internal static class SessionHost {
  public static async Task<int> RunAsync(string protocol, TunnelConfigStore store, CancellationToken ct) {
    if (TunnelTargets.FromProtocol(protocol) is not { } target) {
      ErrorReporter.Report(ErrorCode.InvalidValue);
      return 2;
    }

    var config = store.Load();
    if (!config.IsEnabled(target)) {
      throw new CodedException(target is TunnelTarget.Ssh
        ? ErrorCode.SshForwardingDisabled
        : ErrorCode.AgentForwardingDisabled);
    }

    ChildProcessGate.KeepStandardHandles();
    var input = Console.OpenStandardInput();
    var output = Console.OpenStandardOutput();
    if (target is TunnelTarget.Ssh) {
      var connector = new SshAgentConnector(config.SshPipe);
      await using var connectorScope = connector.ConfigureAwait(false);
      await SshAgentBridge.RunAsync(input, output, connector.ExchangeAsync, ct).ConfigureAwait(false);
      return 0;
    }

    var agent = await GpgExtraSocketConnector.ConnectAsync(config.GpgSocket, ct).ConfigureAwait(false);
    await using var agentScope = agent.ConfigureAwait(false);
    await RawStreamBridge.RunAsync(input, output, agent, ct).ConfigureAwait(false);
    return 0;
  }
}
