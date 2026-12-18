// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Cli.Terminal;

/// <summary>Loads public certificate files, turning every unreadable file into a coded error.</summary>
public static class CertificateFile {
  public static X509Certificate2 Load(string path, ErrorCode code = ErrorCode.CertificateUnreadable) {
    try { return X509CertificateLoader.LoadCertificateFromFile(path); }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException) {
      throw new CodedException(code, File.Exists(path)
        ? $"{path} could not be read as a certificate"
        : $"{path} does not exist or is not accessible", error);
    }
  }
}
