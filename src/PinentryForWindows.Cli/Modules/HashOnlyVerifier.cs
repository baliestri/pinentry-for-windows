// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Cli.Modules;

/// <summary>Linux has no code signature to check: integrity rests on HTTPS and the SHA-256 of the same release.</summary>
public sealed class HashOnlyVerifier : IExecutableVerifier {
  private HashOnlyVerifier() { }

  public static HashOnlyVerifier Instance { get; } = new();

  public void Verify(string executablePath) { }
}
