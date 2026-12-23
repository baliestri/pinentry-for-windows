// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Cli.Modules;

/// <summary><c>pfw module install|update|list|remove</c>. Only the managed root is ever changed.</summary>
public sealed class ModuleCommand(
  ProductInfo product,
  ModuleCatalog catalog,
  Func<HttpClient, ModuleInstaller> createInstaller,
  TextWriter? output = null) : ICliCommand {
  public string Name => "module";
  public string Summary => "Install, update, list and remove modules";
  public CommandGroup Group => CommandGroup.Core;

  public void WriteHelp(IAnsiConsole console) {
    console.MarkupLine(
      $"[{ACCENT}]Usage:[/] [{COMMAND}]{Markup.Escape(product.Executable)} module[/] [{ARGUMENT}]<COMMAND>[/]");
    console.WriteLine();
    CliOutput.WriteList(console, "Commands:", [
      ($"[{COMMAND}]list[/]", "List installed modules and where they come from"),
      ($"[{COMMAND}]install[/] [{ARGUMENT}]<NAME>[[@VERSION]][/]",
        "Install the newest release this pfw supports, or that version"),
      ($"[{COMMAND}]install --path[/] [{ARGUMENT}]<FILE>[/] [{COMMAND}][[--allow-unverified]][/]",
        "Install a downloaded file; its release module.json must be next to it"),
      ($"[{COMMAND}]update[/] [{ARGUMENT}][[NAME]][/]", "Update one or every installed module"),
      ($"[{COMMAND}]remove[/] [{ARGUMENT}]<NAME>[/]", "Remove an installed module")
    ]);
    console.MarkupLine(
      "[dim]Modules in PFW_MODULES_DIR belong to your package manager: listed here, never changed.[/]");
  }

  public async Task<int> RunAsync(string[] args, CancellationToken ct) {
    switch (args) {
      case ["list"]:
        List();
        return 0;
      case ["install", .. var rest]:
        return await InstallAsync(rest, ct).ConfigureAwait(false);
      case ["update"]:
        return await UpdateAsync(null, ct).ConfigureAwait(false);
      case ["update", var name] when !name.StartsWith('-'):
        return await UpdateAsync(name, ct).ConfigureAwait(false);
      case ["remove", var name] when !name.StartsWith('-'):
        return Remove(name);
      case ["list" or "update" or "remove", ..]:
        return Usage(ErrorCode.InvalidOption);
      default:
        return Usage(ErrorCode.UnknownCommand);
    }
  }

  private async Task<int> InstallAsync(string[] args, CancellationToken ct) {
    string? target = null;
    string? path = null;
    var allowUnverified = false;
    for (var i = 0; i < args.Length; i++)
      switch (args[i]) {
        case "--path" when i + 1 < args.Length && path is null:
          path = args[++i];
          break;
        case "--allow-unverified":
          allowUnverified = true;
          break;
        case var value when !value.StartsWith('-') && target is null:
          target = value;
          break;
        default:
          return Usage(ErrorCode.InvalidOption);
      }

    if (path is null &&
        (target is null || allowUnverified)) {
      return Usage(ErrorCode.InvalidOption);
    }

    string? name = null;
    string? version = null;
    if (target is not null) {
      var at = target.IndexOf('@', StringComparison.Ordinal);
      name = at < 0 ? target : target[..at];
      version = at < 0 ? null : target[(at + 1)..];
      if (!ModuleName.IsValid(name) ||
          version is not null && !ModuleVersion.TryParse(version, out var _) ||
          version is not null && path is not null) {
        return Usage(ErrorCode.InvalidValue);
      }
    }

    using var http = ModuleHttp.Create(product);
    var installer = createInstaller(http);
    var module = path is null
      ? await installer.InstallAsync(name!, version, ct).ConfigureAwait(false)
      : await installer.InstallFromFileAsync(path, name, allowUnverified, ct).ConfigureAwait(false);
    var console = CliOutput.CreateConsole(output);
    console.MarkupLine(
      $"[green]✓[/] Installed [{COMMAND}]{Markup.Escape(module.Name)}[/] {Markup.Escape(module.Manifest.Version)} " +
      $"in {Markup.Escape(module.Directory)}");
    if (allowUnverified) {
      console.MarkupLine("[yellow]![/] Installed without checking its checksum or signature.");
    }

    return 0;
  }

  private async Task<int> UpdateAsync(string? name, CancellationToken ct) {
    if (name is not null &&
        !ModuleName.IsValid(name)) {
      return Usage(ErrorCode.InvalidValue);
    }

    using var http = ModuleHttp.Create(product);
    var updates = await createInstaller(http).UpdateAsync(name, ct).ConfigureAwait(false);
    var console = CliOutput.CreateConsole(output);
    if (updates.Count == 0) {
      console.MarkupLine("No modules installed.");
    }

    foreach (var update in updates)
      console.MarkupLine(update.To is null
        ? $"[{COMMAND}]{Markup.Escape(update.Name)}[/] {Markup.Escape(update.From ?? "?")} is the newest release"
        : $"[green]✓[/] [{COMMAND}]{Markup.Escape(update.Name)}[/] {Markup.Escape(update.From ?? "?")} -> " +
          Markup.Escape(update.To));

    return 0;
  }

  private int Remove(string name) {
    if (!ModuleName.IsValid(name)) {
      return Usage(ErrorCode.InvalidValue);
    }

    using var http = ModuleHttp.Create(product);
    createInstaller(http).Remove(name);
    CliOutput.CreateConsole(output).MarkupLine($"[green]✓[/] Removed [{COMMAND}]{Markup.Escape(name)}[/]");
    return 0;
  }

  private void List() {
    var console = CliOutput.CreateConsole(output);
    var listings = catalog.List();
    if (listings.Count == 0) {
      console.MarkupLine(
        $"No modules installed. See '[{COMMAND}]{Markup.Escape(product.Executable)} module --help[/]'.");
      return;
    }

    var grid = new Grid();
    grid.AddColumn(new GridColumn { Padding = new Padding(0, 0, 1, 0), NoWrap = true });
    grid.AddColumn(new GridColumn { Padding = new Padding(0, 0, 2, 0), NoWrap = true });
    grid.AddColumn(new GridColumn { Padding = new Padding(0, 0, 2, 0), NoWrap = true });
    grid.AddColumn(new GridColumn { Padding = new Padding(0, 0, 0, 0) });
    foreach (var listing in listings) {
      var status = listing.Problem is { } code
        ? $"[yellow]{ErrorCatalog.CodeText(code)}[/]"
        : "[green]✓[/]";
      var source = listing.External ? "external (PFW_MODULES_DIR)" : "managed";
      grid.AddRow(new Markup(status), new Markup($"[{COMMAND}]{Markup.Escape(listing.Name)}[/]"),
        new Markup(Markup.Escape(listing.Module?.Manifest.Version ?? "?")), new Markup($"[dim]{source}[/]"));
    }

    console.Write(grid);
  }

  private int Usage(ErrorCode code) {
    ErrorReporter.Report(code, fix: product.Executable + " module --help");
    return 2;
  }
}
