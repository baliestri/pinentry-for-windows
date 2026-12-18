// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.Versioning;
using PinentryForWindows.Cli.Commands;

namespace PinentryForWindows.Linux.Commands;

/// <summary>The commands of the Linux pfw, in the order help lists them within each group.</summary>
[SupportedOSPlatform("linux")]
internal static class AppCommands {
  internal static CommandRegistry CreateRegistry(ProductInfo product, TextWriter? output = null,
    TextWriter? error = null)
    => new CommandRegistry(product, output, error)
      .Add(new DoctorCommand(product))
      .Add(new ConfigureCommand())
      .Add(new IdentityCommand())
      .Add(new AgentCommand());
}
