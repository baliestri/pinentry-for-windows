// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Contracts.Modules;

public static class ModuleName {
  public const int MAX_LENGTH = 32;

  /// <summary>Lowercase ASCII letters and digits in hyphen-separated words, starting with a letter.</summary>
  public static bool IsValid(string name) {
    if (name.Length is 0 or > MAX_LENGTH ||
        !char.IsAsciiLetterLower(name[0]) ||
        name[^1] == '-') {
      return false;
    }

    for (var i = 1; i < name.Length; i++) {
      var character = name[i];
      var valid = character == '-'
        ? name[i - 1] != '-'
        : char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character);
      if (!valid) {
        return false;
      }
    }

    return true;
  }

  /// <summary>The file name a module is installed as: <c>pfw-&lt;name&gt;</c>, with <c>.exe</c> on Windows.</summary>
  public static string ExecutableFor(string name, bool windows)
    => "pfw-" + name + (windows ? ".exe" : string.Empty);

  /// <summary>True for a plain file name: no directory, drive or parent reference, and not hidden.</summary>
  public static bool IsExecutableName(string executable)
    => executable.Length is > 0 and <= 255 &&
       executable[0] != '.' &&
       executable.IndexOfAny(['/', '\\', ':']) < 0 &&
       !executable.Any(char.IsControl);
}
