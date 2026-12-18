// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Windows.Broker;

internal sealed record BrokerOptions(
  bool EnableGpgAgent = false,
  string? GpgExtraSocketPath = null,
  bool EnableSshAgent = false,
  string? SshAgentPipe = null
) {
  /// <summary>Command-line arguments that reproduce these options in <c>pfw broker run</c> or <c>start</c>.</summary>
  public IReadOnlyList<string> ToArguments() {
    var arguments = new List<string>();
    if (EnableGpgAgent) {
      arguments.Add("--enable-gpg-agent");
      if (!string.IsNullOrWhiteSpace(GpgExtraSocketPath)) {
        arguments.Add("--gpg-extra-socket");
        arguments.Add(Path.GetFullPath(GpgExtraSocketPath));
      }
    }

    if (EnableSshAgent) {
      arguments.Add("--enable-ssh-agent");
      if (!string.IsNullOrWhiteSpace(SshAgentPipe)) {
        arguments.Add("--ssh-agent-pipe");
        arguments.Add(SshAgentPipe);
      }
    }

    return arguments;
  }
}
