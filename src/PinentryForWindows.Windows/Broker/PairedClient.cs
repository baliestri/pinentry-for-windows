// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Windows.Broker;

/// <summary>A pinned client certificate, its origin label, its expiry and the protocols it may use.</summary>
internal sealed record PairedClient(string Fingerprint, string Origin, DateTime Expiry, IReadOnlyList<string> Grants);
