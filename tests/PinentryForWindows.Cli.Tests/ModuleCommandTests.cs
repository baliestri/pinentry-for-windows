// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Cli.Tests;

public sealed class ModuleCommandTests : IDisposable {
  private readonly static ProductInfo _product = new("pfw", "tests", "3.0.0", "abc1234", "2026-12-20");
  private readonly FakeModuleRoot _external = new();
  private readonly FakeModuleRoot _managed = new();
  private readonly StringWriter _output = new();
  private readonly LocalReleaseSource _source = new();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public void Dispose() {
    _managed.Dispose();
    _external.Dispose();
    _output.Dispose();
  }

  [Theory]
  [InlineData("install")]
  [InlineData("install", "--allow-unverified", "fake")]
  [InlineData("install", "fake", "other")]
  [InlineData("install", "Fake")]
  [InlineData("install", "fake@1.x")]
  [InlineData("install", "fake@1.0.0", "--path", "module.exe")]
  [InlineData("install", "--path")]
  [InlineData("remove")]
  [InlineData("update", "a", "b")]
  [InlineData("list", "--all")]
  [InlineData("frobnicate")]
  public async Task Usage_errors_exit_2(params string[] args)
    => Assert.Equal(2, await Command().RunAsync(args, Ct));

  [Fact]
  public async Task Install_update_list_and_remove_through_the_command() {
    var one = "one"u8.ToArray();
    var two = "two"u8.ToArray();
    _source.Publish(LocalReleaseSource.Release("1.0.0", one), one);

    Assert.Equal(0, await Command().RunAsync(["install", "fake@1.0.0"], Ct));
    Assert.Contains("Installed fake 1.0.0", _output.ToString(), StringComparison.Ordinal);

    _source.Publish(LocalReleaseSource.Release("1.1.0", two), two);
    Assert.Equal(0, await Command().RunAsync(["update"], Ct));
    Assert.Contains("fake 1.0.0 -> 1.1.0", _output.ToString(), StringComparison.Ordinal);

    Assert.Equal(0, await Command().RunAsync(["list"], Ct));
    Assert.Contains("1.1.0", _output.ToString(), StringComparison.Ordinal);
    Assert.Contains("managed", _output.ToString(), StringComparison.Ordinal);

    Assert.Equal(0, await Command().RunAsync(["remove", "fake"], Ct));
    Assert.False(Directory.Exists(Path.Combine(_managed.Root, "fake")));
  }

  [Fact]
  public async Task List_marks_external_and_broken_modules() {
    _external.Install(FakeModuleRoot.Manifest());
    _managed.Install(FakeModuleRoot.Manifest("other"), "broken");

    Assert.Equal(0, await Command().RunAsync(["list"], Ct));

    var text = _output.ToString();
    Assert.Contains("fake", text, StringComparison.Ordinal);
    Assert.Contains("external", text, StringComparison.Ordinal);
    Assert.Contains("broken", text, StringComparison.Ordinal);
    Assert.Contains("PFW701", text, StringComparison.Ordinal);
  }

  private ModuleCommand Command() {
    var catalog = new ModuleCatalog(new ModuleRoots(_managed.Root, _external.Root));
    return new ModuleCommand(_product, catalog,
      _ => new ModuleInstaller(catalog, _source, HashOnlyVerifier.Instance, LocalReleaseSource.RUNTIME), _output);
  }
}
