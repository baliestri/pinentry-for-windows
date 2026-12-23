// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Security;

namespace PinentryForWindows.Windows.Broker;

/// <summary>
///   An authenticated session. <see cref="Fingerprint" /> selects grants and is never logged nor handed to a module;
///   a module only receives <see cref="Protocol" /> and <see cref="OriginLabel" />.
/// </summary>
internal sealed record AuthenticatedBrokerStream(SslStream Stream, string Origin, string Fingerprint, string Protocol)
  : IAsyncDisposable {
  /// <summary>The origin without the certificate fingerprint, such as <c>wsl:archlinux</c>.</summary>
  public string OriginLabel {
    get
    {
      var end = Origin.IndexOf('#', StringComparison.Ordinal);
      return end < 0 ? Origin : Origin[..end];
    }
  }

  public ValueTask DisposeAsync()
    => Stream.DisposeAsync();
}
