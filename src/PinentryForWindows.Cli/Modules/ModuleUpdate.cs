// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;

namespace PinentryForWindows.Cli.Modules;

/// <summary>Outcome of updating one module. <see cref="To" /> is null when it already had the newest release.</summary>
public sealed record ModuleUpdate(
  [property: SuppressMessage("ReSharper", "NotAccessedPositionalProperty.Global",
    Justification = "pfw module update prints the name of every module it checked.")]
  string Name,
  [property: SuppressMessage("ReSharper", "NotAccessedPositionalProperty.Global",
    Justification = "pfw module update prints the version a module had before the update.")]
  string? From,
  [property: SuppressMessage("ReSharper", "NotAccessedPositionalProperty.Global",
    Justification = "pfw module update prints the version installed, or that the module was already current.")]
  string? To);
