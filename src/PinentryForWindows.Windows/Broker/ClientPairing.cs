// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.InteropServices;

namespace PinentryForWindows.Windows.Broker;

/// <summary>A paired origin, the expiry of its pinned certificate and the forwarding it was granted.</summary>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct ClientPairing(string Origin, DateTime Expiry, bool AgentApproved, bool SshApproved);
