// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Cli.Tests;

public sealed class ErrorReporterTests {
  [Fact]
  public void Format_shows_code_cause_fix_and_wiki_link() {
    var info = ErrorCatalog.Get(ErrorCode.BrokerNotPinned);
    var expected = string.Join(Environment.NewLine,
      $"error PFW201: {info.Title}",
      $"  why: {info.Cause}",
      $"  fix: {info.Fix}",
      $"  help: {ErrorReporter.WIKI_URL}#pfw201",
      string.Empty);
    Assert.Equal(expected, ErrorReporter.Format(ErrorCode.BrokerNotPinned));
  }

  [Fact]
  public void Detail_replaces_the_cause_and_cannot_add_lines() {
    var text = ErrorReporter.Format(ErrorCode.CertificateUnreadable, "first\nsecond\e[31m");
    Assert.Contains("  why: first second [31m" + Environment.NewLine, text, StringComparison.Ordinal);
    Assert.DoesNotContain(ErrorCatalog.Get(ErrorCode.CertificateUnreadable).Cause, text,
      StringComparison.Ordinal);
  }

  [Fact]
  public void System_exceptions_are_classified() {
    Assert.Equal(ErrorCode.SocketInUse, ErrorReporter.Classify(new CodedException(ErrorCode.SocketInUse)));
    Assert.Equal(ErrorCode.FileAccessFailed, ErrorReporter.Classify(new FileNotFoundException()));
    Assert.Equal(ErrorCode.FileAccessFailed, ErrorReporter.Classify(new UnauthorizedAccessException()));
    Assert.Equal(ErrorCode.Unexpected, ErrorReporter.Classify(new InvalidOperationException()));

    // Without libssl, .NET on Linux fails with one of these types instead of a cryptographic error.
    var missingLibrary = new TypeInitializationException("OpenSsl", new DllNotFoundException());
    Assert.Equal(OperatingSystem.IsLinux() ? ErrorCode.OpenSslUnavailable : ErrorCode.Unexpected,
      ErrorReporter.Classify(missingLibrary));
  }

  [Fact]
  public void Missing_and_damaged_certificate_files_are_told_apart() {
    // On Linux, .NET reports a missing file as OpenSslCryptographicException, which looks like an OpenSSL problem.
    var missing = Path.Combine(Path.GetTempPath(), "pfw-missing-" + Guid.NewGuid().ToString("N") + ".cer");
    var absent = Assert.Throws<CodedException>(() => CertificateFile.Load(missing));
    Assert.Equal(ErrorCode.CertificateUnreadable, absent.Code);
    Assert.Contains("does not exist", absent.Detail, StringComparison.Ordinal);

    var damaged = Path.GetTempFileName();
    try {
      File.WriteAllText(damaged, "not a certificate");
      var unreadable = Assert.Throws<CodedException>(() => CertificateFile.Load(damaged));
      Assert.Equal(ErrorCode.CertificateUnreadable, unreadable.Code);
      Assert.Contains("could not be read", unreadable.Detail, StringComparison.Ordinal);
    }
    finally { File.Delete(damaged); }
  }
}
