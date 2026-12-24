// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace PinentryForWindows.Cli.Modules;

/// <summary>Module versions are MAJOR.MINOR.PATCH with digits only, as in the <c>&lt;module&gt;/v*</c> tags.</summary>
public static class ModuleVersion {
  public static bool TryParse(string text, [NotNullWhen(true)] out Version? version) {
    version = null;
    var parts = text.Split('.');
    if (parts.Length != 3 ||
        parts.Any(static part => part.Length is 0 or > 9 || !part.All(char.IsAsciiDigit))) {
      return false;
    }

    version = new Version(int.Parse(parts[0], CultureInfo.InvariantCulture),
      int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture));
    return true;
  }
}
