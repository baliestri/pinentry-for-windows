// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Broker;

internal sealed record BrokerOptions(bool EnableGpgAgent = false, string? GpgExtraSocketPath = null);
