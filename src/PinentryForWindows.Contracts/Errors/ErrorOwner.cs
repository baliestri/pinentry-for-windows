// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Contracts.Errors;

/// <summary>The component that raises a code and documents how to fix it.</summary>
public enum ErrorOwner {
  Core,
  Windows,
  Linux,
  Tunnel
}
