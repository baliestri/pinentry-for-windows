// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Cli.Modules;

/// <summary>A platform check of a module file after its checksum matched. Throws PFW705 to refuse it.</summary>
public interface IExecutableVerifier {
  void Verify(string executablePath);
}
