// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Security;

namespace PinentryForWindows.Windows.Broker;

internal sealed record AuthenticatedBrokerStream(SslStream Stream, string Origin) : IAsyncDisposable {
  public ValueTask DisposeAsync()
    => Stream.DisposeAsync();
}
