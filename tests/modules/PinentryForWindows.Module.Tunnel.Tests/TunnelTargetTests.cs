// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Contracts.Protocols;

namespace PinentryForWindows.Module.Tunnel.Tests;

public sealed class TunnelTargetTests {
  [Theory]
  [InlineData("gpg", KnownProtocols.GPG_AGENT_EXTRA)]
  [InlineData("ssh", KnownProtocols.SSH_AGENT)]
  public void Names_and_protocols_identify_the_same_target(string name, string protocol) {
    Assert.True(TunnelTargets.TryParse(name, out var target));
    Assert.Equal(name, target.Name());
    Assert.Equal(protocol, target.Protocol());
    Assert.Equal(target, TunnelTargets.FromProtocol(protocol));
  }

  [Theory]
  [InlineData("GPG")]
  [InlineData("")]
  [InlineData("pinentry")]
  public void Unknown_names_are_refused(string name)
    => Assert.False(TunnelTargets.TryParse(name, out var _));

  [Fact]
  public void Unknown_protocols_have_no_target()
    => Assert.Null(TunnelTargets.FromProtocol(KnownProtocols.PINENTRY));
}
