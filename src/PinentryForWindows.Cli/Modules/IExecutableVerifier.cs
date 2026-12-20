// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;

namespace PinentryForWindows.Cli.Modules;

/// <summary>A platform check of a module file after its checksum matched. Throws PFW705 to refuse it.</summary>
public interface IExecutableVerifier {
  [SuppressMessage("ReSharper", "UnusedParameter.Global",
    Justification = "The Authenticode verifier on Windows checks the signature of the file at this path.")]
  void Verify(string executablePath);
}
