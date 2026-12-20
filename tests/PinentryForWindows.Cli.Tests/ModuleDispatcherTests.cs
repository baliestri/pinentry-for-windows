// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Contracts;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Tests.Shared;
using Spectre.Console;

namespace PinentryForWindows.Cli.Tests;

public sealed class ModuleDispatcherTests : IDisposable {
  private readonly static ProductInfo _product = new("pfw", "tests", "3.0.0", "abc1234", "2026-12-20");
  private readonly FakeModuleRoot _root = new();

  public void Dispose()
    => _root.Dispose();

  [Fact]
  public async Task Passes_arguments_unchanged_and_returns_the_module_exit_code() {
    var directory = _root.Install(FakeModuleRoot.Manifest());

    var exit = await Registry().RunAsync(["fake", "status", "--json", "a b", "exit=3"],
      TestContext.Current.CancellationToken);

    Assert.Equal(3, exit);
    var received = FakeModuleRoot.Received(directory);
    Assert.Contains("args=status\u001f--json\u001fa b\u001fexit=3\n", received, StringComparison.Ordinal);
    Assert.Contains("PFW_CORE_PATH=core-for-tests\n", received, StringComparison.Ordinal);
    Assert.Contains($"PFW_CONTRACT_VERSION={ContractVersion.CURRENT}\n", received, StringComparison.Ordinal);
    Assert.Contains("PFW_COLOR=", received, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("help", "fake")]
  [InlineData("fake", "--help")]
  public async Task Help_for_a_module_is_written_by_the_module(string first, string second) {
    var directory = _root.Install(FakeModuleRoot.Manifest());

    Assert.Equal(0, await Registry().RunAsync([first, second], TestContext.Current.CancellationToken));
    Assert.Contains("args=--help\n", FakeModuleRoot.Received(directory), StringComparison.Ordinal);
  }

  [Fact]
  public async Task Module_without_the_cli_capability_is_an_unknown_command() {
    _root.Install(FakeModuleRoot.Manifest("fake", ModuleCapabilities.DOCTOR));
    var error = new StringWriter();

    Assert.Equal(2, await Registry(error: error).RunAsync(["fake"], TestContext.Current.CancellationToken));
    Assert.Contains("error PFW101", error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task Unknown_names_are_never_repeated() {
    var error = new StringWriter();

    Assert.Equal(2, await Registry(error: error).RunAsync(["s3cr3t-name"], TestContext.Current.CancellationToken));
    Assert.DoesNotContain("s3cr3t-name", error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task Invalid_manifest_is_reported_as_pfw701() {
    _root.Install(FakeModuleRoot.Manifest() with { Executable = "../pfw-fake" });

    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleManifestInvalid,
      () => Registry().RunAsync(["fake"], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task Registered_commands_win_over_modules() {
    var directory = _root.Install(FakeModuleRoot.Manifest());
    var command = new StubCommand("fake");

    Assert.Equal(0, await Registry(command: command).RunAsync(["fake"], TestContext.Current.CancellationToken));
    Assert.True(command.Ran);
    Assert.False(File.Exists(Path.Combine(directory, "received.txt")));
  }

  [Fact]
  public async Task Help_lists_installed_modules() {
    _root.Install(FakeModuleRoot.Manifest());
    var output = new StringWriter();

    Assert.Equal(0, await Registry(output).RunAsync(["--help"], TestContext.Current.CancellationToken));
    Assert.Contains("Modules:", output.ToString(), StringComparison.Ordinal);
    Assert.Contains("Stand-in module for tests", output.ToString(), StringComparison.Ordinal);
  }

  private CommandRegistry Registry(TextWriter? output = null, TextWriter? error = null, ICliCommand? command = null) {
    var registry = new CommandRegistry(_product, output ?? new StringWriter(), error ?? new StringWriter());
    if (command is not null) {
      registry.Add(command);
    }

    return registry.UseFallback(new ModuleDispatcher(new ModuleCatalog(new ModuleRoots(_root.Root, null)),
      static () => "core-for-tests", Process.Start));
  }

  private sealed class StubCommand(string name) : ICliCommand {
    public bool Ran { get; private set; }
    public string Name => name;
    public string Summary => "stub";
    public CommandGroup Group => CommandGroup.Core;

    public void WriteHelp(IAnsiConsole console) { }

    public Task<int> RunAsync(string[] args, CancellationToken ct) {
      Ran = true;
      return Task.FromResult(0);
    }
  }
}
