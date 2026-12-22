// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Cli.Modules;

/// <summary>Outcome of updating one module. <see cref="To" /> is null when it already had the newest release.</summary>
public sealed record ModuleUpdate(string Name, string? From, string? To);
