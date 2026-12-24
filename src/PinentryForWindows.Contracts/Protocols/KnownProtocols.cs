// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Contracts.Protocols;

/// <summary>
///   ALPN identifiers spoken between a WSL client and the Windows broker. An identifier is a lowercase name and a
///   positive version: a new version is a new protocol and needs its own grant.
/// </summary>
public static class KnownProtocols {
  public const string PINENTRY = "pfw-pinentry/1";
  public const string GPG_AGENT_EXTRA = "pfw-gpg-agent-extra/1";
  public const string SSH_AGENT = "pfw-ssh-agent/1";

  public static bool IsWellFormed(string alpn) {
    var slash = alpn.IndexOf('/', StringComparison.Ordinal);
    if (slash is < 1 or > 63 ||
        !char.IsAsciiLetterLower(alpn[0]) && !char.IsAsciiDigit(alpn[0])) {
      return false;
    }

    var name = alpn.AsSpan(0, slash);
    foreach (var character in name)
      if (!char.IsAsciiLetterLower(character) &&
          !char.IsAsciiDigit(character) &&
          character is not ('.' or '-')) {
        return false;
      }

    var version = alpn.AsSpan(slash + 1);
    return version.Length is >= 1 and <= 4 && version[0] != '0' && version.ToString().All(char.IsAsciiDigit);
  }
}
