// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Contracts.Modules;

/// <summary>One release file and its SHA-256 in hexadecimal.</summary>
public sealed record ModuleAsset(string File, string Sha256);
