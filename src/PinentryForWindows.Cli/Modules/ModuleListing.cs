// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Cli.Modules;

/// <summary>One module directory: the module when it can run, or the code that explains why it cannot.</summary>
public sealed record ModuleListing(
  string Name,
  [property: SuppressMessage("ReSharper", "NotAccessedPositionalProperty.Global",
    Justification = "pfw module list shows where a broken module lives, which has no InstalledModule to ask.")]
  string Directory,
  bool External,
  InstalledModule? Module,
  ErrorCode? Problem);
