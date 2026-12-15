// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text.RegularExpressions;
using PinentryForWindows.Errors;

namespace PinentryForWindows.Tests.Shared;

/// <summary>Linked into the Windows and the relay test projects, so both binaries check the same contract.</summary>
public sealed partial class PfwErrorCatalogTests {
  private readonly static string _wikiPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
    "..", "..", "..", "..", "..", "wiki", "errors.md"));

  [GeneratedRegex(@"^### (?<code>PFW\d+)\s*$", RegexOptions.Multiline | RegexOptions.ExplicitCapture, 1000)]
  private static partial Regex WikiSection { get; }

  [GeneratedRegex("--(renew|renew-broker|trust-broker|replace-client|check)\\b",
    RegexOptions.ExplicitCapture, 1000)]
  private static partial Regex RemovedFlag { get; }

  [Fact]
  public void Every_code_has_its_own_catalog_entry() {
    var unexpected = PfwErrorCatalog.Get(PfwErrorCode.Unexpected);
    var titles = new HashSet<string>(StringComparer.Ordinal);
    foreach (var code in Enum.GetValues<PfwErrorCode>()) {
      var info = PfwErrorCatalog.Get(code);
      Assert.True(code == PfwErrorCode.Unexpected || info != unexpected, $"{code} has no catalog entry");
      Assert.True(titles.Add(info.Title), $"{code} repeats another title");
      Assert.All([info.Title, info.Cause, info.Fix], text =>
      {
        Assert.False(string.IsNullOrWhiteSpace(text));
        Assert.DoesNotContain(text, char.IsControl);
        Assert.True(text.All(char.IsAscii), $"{code} has text that some consoles cannot show");
      });
    }
  }

  [Fact]
  public void Wiki_and_catalog_document_the_same_codes() {
    var documented = WikiSection.Matches(File.ReadAllText(_wikiPath))
      .Select(static match => match.Groups["code"].Value).ToArray();
    var known = Enum.GetValues<PfwErrorCode>().Select(PfwErrorReporter.CodeText).ToArray();
    Assert.Equal(known.Order(StringComparer.Ordinal), documented.Order(StringComparer.Ordinal));
  }

  [Fact]
  public void Messages_never_suggest_removed_flags() {
    var texts = Enum.GetValues<PfwErrorCode>().Select(static code => PfwErrorReporter.Format(code))
      .Append(File.ReadAllText(_wikiPath));
    Assert.All(texts, static text => Assert.DoesNotMatch(RemovedFlag, text));
  }

  [Fact]
  public void Format_shows_code_cause_fix_and_wiki_link() {
    var info = PfwErrorCatalog.Get(PfwErrorCode.BrokerNotPinned);
    var expected = string.Join(Environment.NewLine,
      $"error PFW201: {info.Title}",
      $"  why: {info.Cause}",
      $"  fix: {info.Fix}",
      $"  help: {PfwErrorReporter.WIKI_URL}#pfw201",
      string.Empty);
    Assert.Equal(expected, PfwErrorReporter.Format(PfwErrorCode.BrokerNotPinned));
  }

  [Fact]
  public void Detail_replaces_the_cause_and_cannot_add_lines() {
    var text = PfwErrorReporter.Format(PfwErrorCode.CertificateUnreadable, "first\nsecond\e[31m");
    Assert.Contains("  why: first second [31m" + Environment.NewLine, text, StringComparison.Ordinal);
    Assert.DoesNotContain(PfwErrorCatalog.Get(PfwErrorCode.CertificateUnreadable).Cause, text,
      StringComparison.Ordinal);
  }

  [Fact]
  public void System_exceptions_are_classified() {
    Assert.Equal(PfwErrorCode.SocketInUse, PfwErrorReporter.Classify(new PfwException(PfwErrorCode.SocketInUse)));
    Assert.Equal(PfwErrorCode.FileAccessFailed, PfwErrorReporter.Classify(new FileNotFoundException()));
    Assert.Equal(PfwErrorCode.FileAccessFailed, PfwErrorReporter.Classify(new UnauthorizedAccessException()));
    Assert.Equal(PfwErrorCode.Unexpected, PfwErrorReporter.Classify(new InvalidOperationException()));

    // Without libssl, .NET on Linux fails with one of these types instead of a cryptographic error.
    var missingLibrary = new TypeInitializationException("OpenSsl", new DllNotFoundException());
    Assert.Equal(OperatingSystem.IsLinux() ? PfwErrorCode.OpenSslUnavailable : PfwErrorCode.Unexpected,
      PfwErrorReporter.Classify(missingLibrary));
  }

  [Fact]
  public void Missing_and_damaged_certificate_files_are_told_apart() {
    // On Linux, .NET reports a missing file as OpenSslCryptographicException, which looks like an OpenSSL problem.
    var missing = Path.Combine(Path.GetTempPath(), "pfw-missing-" + Guid.NewGuid().ToString("N") + ".cer");
    var absent = Assert.Throws<PfwException>(() => PfwCertificateFile.Load(missing));
    Assert.Equal(PfwErrorCode.CertificateUnreadable, absent.Code);
    Assert.Contains("does not exist", absent.Detail, StringComparison.Ordinal);

    var damaged = Path.GetTempFileName();
    try {
      File.WriteAllText(damaged, "not a certificate");
      var unreadable = Assert.Throws<PfwException>(() => PfwCertificateFile.Load(damaged));
      Assert.Equal(PfwErrorCode.CertificateUnreadable, unreadable.Code);
      Assert.Contains("could not be read", unreadable.Detail, StringComparison.Ordinal);
    }
    finally { File.Delete(damaged); }
  }
}
