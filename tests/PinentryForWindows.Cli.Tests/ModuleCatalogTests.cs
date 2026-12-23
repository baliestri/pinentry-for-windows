// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Contracts;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Contracts.Protocols;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Cli.Tests;

public sealed class ModuleCatalogTests : IDisposable {
  private readonly FakeModuleRoot _external = new();
  private readonly FakeModuleRoot _managed = new();

  public void Dispose() {
    _managed.Dispose();
    _external.Dispose();
  }

  [Fact]
  public void Finds_a_valid_module_in_the_managed_root() {
    var directory = _managed.Install(FakeModuleRoot.Manifest());

    var module = Catalog().Find("fake");

    Assert.NotNull(module);
    Assert.False(module.External);
    Assert.Equal(Path.Combine(directory, FakeModuleRoot.Executable), module.ExecutablePath);
  }

  [Fact]
  public void External_root_comes_first_and_is_marked_external() {
    _managed.Install(FakeModuleRoot.Manifest());
    _external.Install(FakeModuleRoot.Manifest());

    var listing = Assert.Single(Catalog(true).List());

    Assert.True(listing.External);
    Assert.True(Catalog(true).Find("fake")?.External);
  }

  [Theory]
  [InlineData("Fake")]
  [InlineData("../fake")]
  [InlineData("fake/..")]
  [InlineData("")]
  public void Malformed_names_are_never_looked_up(string name) {
    _managed.Install(FakeModuleRoot.Manifest());

    Assert.Null(Catalog().Find(name));
  }

  [Theory]
  [InlineData("../pfw-fake")]
  [InlineData("sub/pfw-fake")]
  [InlineData("sub\\pfw-fake")]
  [InlineData("..")]
  [InlineData("C:pfw-fake")]
  public void Executable_must_be_a_plain_file_name(string executable) {
    _managed.Install(FakeModuleRoot.Manifest() with { Executable = executable });

    ErrorAssert.Throws(ErrorCode.ModuleManifestInvalid, () => Catalog().Find("fake"));
  }

  [Fact]
  public void Name_must_match_the_directory() {
    _managed.Install(FakeModuleRoot.Manifest("other"), "fake");

    ErrorAssert.Throws(ErrorCode.ModuleManifestInvalid, () => Catalog().Find("fake"));
  }

  [Theory]
  [InlineData(ContractVersion.MINIMUM - 1)]
  [InlineData(ContractVersion.CURRENT + 1)]
  public void Contract_outside_the_range_is_refused(int version) {
    _managed.Install(FakeModuleRoot.Manifest() with { ContractVersion = version });

    ErrorAssert.Throws(ErrorCode.ModuleContractIncompatible, () => Catalog().Find("fake"));
  }

  [Fact]
  public void Missing_executable_is_an_invalid_manifest() {
    var directory = _managed.Install(FakeModuleRoot.Manifest());
    File.Delete(Path.Combine(directory, FakeModuleRoot.Executable));

    ErrorAssert.Throws(ErrorCode.ModuleManifestInvalid, () => Catalog().Find("fake"));
  }

  [Fact]
  public void A_module_cannot_declare_pinentry() {
    _managed.Install(FakeModuleRoot.Manifest() with { Protocols = [KnownProtocols.PINENTRY] });

    ErrorAssert.Throws(ErrorCode.ModuleManifestInvalid, () => Catalog().Find("fake"));
  }

  [Fact]
  public void List_reports_a_broken_module_instead_of_throwing() {
    _managed.Install(FakeModuleRoot.Manifest());
    _managed.Install(FakeModuleRoot.Manifest("other"), "broken");

    var listings = Catalog().List();

    Assert.Equal(["broken", "fake"], listings.Select(static listing => listing.Name), StringComparer.Ordinal);
    Assert.Equal(ErrorCode.ModuleManifestInvalid, listings[0].Problem);
    Assert.Null(listings[0].Module);
    Assert.NotNull(listings[1].Module);
  }

  [Fact]
  public void Protocol_lookup_needs_the_capability() {
    _managed.Install(FakeModuleRoot.Manifest("fake", ModuleCapabilities.CLI));
    _managed.Install(FakeModuleRoot.Manifest("host", ModuleCapabilities.TUNNEL_HOST));

    Assert.Equal("host", Catalog().FindByProtocol(FakeModuleRoot.PROTOCOL, ModuleCapabilities.TUNNEL_HOST)?.Name);
    Assert.Null(Catalog().FindByProtocol(FakeModuleRoot.PROTOCOL, ModuleCapabilities.TUNNEL_CLIENT));
    Assert.Equal([FakeModuleRoot.PROTOCOL], Catalog().Protocols(ModuleCapabilities.TUNNEL_HOST));
    Assert.Empty(Catalog().Protocols(ModuleCapabilities.TUNNEL_CLIENT));
  }

  [Fact]
  public void Missing_roots_list_nothing()
    => Assert.Empty(new ModuleCatalog(new ModuleRoots(Path.Combine(_managed.Root, "absent"), null)).List());

  [Theory]
  [InlineData("/x/data", "/x/data")]
  [InlineData(null, null)]
  [InlineData("", null)]
  [InlineData("relative/data", null)]
  public void Linux_root_follows_xdg_data_home_only_when_absolute(string? xdg, string? expectedBase) {
    const string HOME = "/home/u";
    var expected = Path.Combine(expectedBase ?? Path.Combine(HOME, ".local", "share"), "PinentryForWindows", "modules");

    Assert.Equal(expected, ModuleRoots.LinuxManaged(xdg, HOME));
  }

  [Fact]
  public void Relative_external_root_is_ignored() {
    Assert.Null(ModuleRoots.ExternalFrom("modules"));
    Assert.Null(ModuleRoots.ExternalFrom(" "));
    Assert.Equal(_external.Root, ModuleRoots.ExternalFrom(_external.Root));
  }

  private ModuleCatalog Catalog(bool withExternal = false)
    => new(new ModuleRoots(_managed.Root, withExternal ? _external.Root : null));
}
