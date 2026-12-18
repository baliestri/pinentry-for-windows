// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Contracts.Protocols;

namespace PinentryForWindows.Contracts.Tests;

public sealed class KnownProtocolsTests {
  [Theory]
  [InlineData("pfw-pinentry/1")]
  [InlineData("pfw-gpg-agent-extra/1")]
  [InlineData("pfw-ssh-agent/12")]
  [InlineData("a.b-c/9999")]
  public void Well_formed_identifiers_are_accepted(string alpn)
    => Assert.True(KnownProtocols.IsWellFormed(alpn));

  [Theory]
  [InlineData("")]
  [InlineData("pfw-ssh-agent")]
  [InlineData("pfw-ssh-agent/0")]
  [InlineData("pfw-ssh-agent/10000")]
  [InlineData("PFW-ssh-agent/1")]
  [InlineData("-pfw/1")]
  [InlineData("pfw ssh/1")]
  [InlineData("pfw/1/2")]
  public void Malformed_identifiers_are_rejected(string alpn)
    => Assert.False(KnownProtocols.IsWellFormed(alpn));

  [Fact]
  public void Registered_identifiers_are_well_formed()
    => Assert.All([KnownProtocols.PINENTRY, KnownProtocols.GPG_AGENT_EXTRA, KnownProtocols.SSH_AGENT],
      static alpn => Assert.True(KnownProtocols.IsWellFormed(alpn)));
}
