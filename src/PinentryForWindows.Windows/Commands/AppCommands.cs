// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Windows.Modules;

namespace PinentryForWindows.Windows.Commands;

/// <summary>
///   The commands of the Windows pfw, in the order help lists them within each group. Not named Registry, which
///   would hide Microsoft.Win32.Registry inside this namespace.
/// </summary>
internal static class AppCommands {
  internal static CommandRegistry CreateRegistry(ProductInfo product, TextWriter? output = null,
    TextWriter? error = null)
    => new CommandRegistry(product, output, error)
      .Add(new DoctorCommand(product))
      .Add(new ConfigureCommand())
      .Add(new ModuleCommand(product, WindowsModules.CreateCatalog(), WindowsModules.CreateInstaller))
      .Add(new CacheCommand())
      .Add(new BrokerCommand(product))
      .Add(new ClientCommand())
      .UseFallback(new ModuleDispatcher(WindowsModules.CreateCatalog(), WindowsModules.CorePath,
        ChildProcessGate.Start));
}
