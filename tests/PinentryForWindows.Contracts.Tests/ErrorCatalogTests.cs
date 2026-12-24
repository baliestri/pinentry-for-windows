// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text.RegularExpressions;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Contracts.Tests;

public sealed partial class ErrorCatalogTests {
  private readonly static string _wikiPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
    "..", "..", "..", "..", "..", "wiki", "errors.md"));

  private readonly static string _sourcePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
    "..", "..", "..", "..", "..", "src"));

  [GeneratedRegex(@"^### (?<code>PFW\d+)\s*$", RegexOptions.Multiline | RegexOptions.ExplicitCapture, 1000)]
  private static partial Regex WikiSection { get; }

  [GeneratedRegex("--(renew|renew-broker|trust-broker|replace-client|check|enable-gpg-agent|enable-ssh-agent)\\b|" +
                  "--gpg-extra-socket|--ssh-agent-pipe|pfw-relay|approve-agent|approve-ssh",
    RegexOptions.ExplicitCapture, 1000)]
  private static partial Regex RemovedCommand { get; }

  [Fact]
  public void Every_code_has_its_own_catalog_entry() {
    var unexpected = ErrorCatalog.Get(ErrorCode.Unexpected);
    var titles = new HashSet<string>(StringComparer.Ordinal);
    foreach (var code in Enum.GetValues<ErrorCode>()) {
      var info = ErrorCatalog.Get(code);
      Assert.True(code == ErrorCode.Unexpected || info != unexpected, $"{code} has no catalog entry");
      Assert.True(titles.Add(info.Title), $"{code} repeats another title");
      Assert.All([info.Title, info.Cause, info.Fix], text =>
      {
        Assert.False(string.IsNullOrWhiteSpace(text));
        Assert.DoesNotContain(text, char.IsControl);
        Assert.True(text.All(char.IsAscii), $"{code} has text that some consoles cannot show");
      });
    }
  }

  [Theory]
  [InlineData(ErrorCode.ClientRejectedNoAgentAccess)]
  [InlineData(ErrorCode.ClientRejectedNoSshAccess)]
  public void Retired_codes_keep_their_entry(ErrorCode code)
    => Assert.True(ErrorCatalog.Get(code).Retired);

  [Fact]
  public void Only_the_known_codes_are_retired()
    => Assert.Equal([ErrorCode.ClientRejectedNoAgentAccess, ErrorCode.ClientRejectedNoSshAccess],
      Enum.GetValues<ErrorCode>().Where(static code => ErrorCatalog.Get(code).Retired).Order());

  [Fact]
  public void Retired_codes_are_never_raised() {
    var retired = Enum.GetValues<ErrorCode>().Where(static code => ErrorCatalog.Get(code).Retired)
      .Select(static code => "ErrorCode." + code).ToArray();
    var files = Directory.EnumerateFiles(_sourcePath, "*.cs", SearchOption.AllDirectories)
      .Where(static path => !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar,
        StringComparison.Ordinal))
      .Where(static path => !string.Equals(Path.GetFileName(path), "ErrorCatalog.cs", StringComparison.Ordinal));
    Assert.All(files, path =>
    {
      var text = File.ReadAllText(path);
      Assert.All(retired, name => Assert.DoesNotContain(name, text, StringComparison.Ordinal));
    });
  }

  [Theory]
  [InlineData(ErrorCode.UnknownCommand, ErrorOwner.Core)]
  [InlineData(ErrorCode.OpenSslUnavailable, ErrorOwner.Linux)]
  [InlineData(ErrorCode.BrokerCertificateExpired, ErrorOwner.Windows)]
  [InlineData(ErrorCode.TlsHandshakeFailed, ErrorOwner.Core)]
  [InlineData(ErrorCode.GpgConfNotFound, ErrorOwner.Core)]
  [InlineData(ErrorCode.AgentSocketUnavailable, ErrorOwner.Tunnel)]
  [InlineData(ErrorCode.SshAgentPipeUntrusted, ErrorOwner.Tunnel)]
  [InlineData(ErrorCode.ClientNotFound, ErrorOwner.Windows)]
  [InlineData(ErrorCode.ClientRejectedNoGrant, ErrorOwner.Windows)]
  [InlineData(ErrorCode.ModuleManifestInvalid, ErrorOwner.Core)]
  [InlineData(ErrorCode.ModuleTimedOut, ErrorOwner.Core)]
  public void Codes_belong_to_their_owner(ErrorCode code, ErrorOwner owner)
    => Assert.Equal(owner, ErrorCatalog.Get(code).Owner);

  [Fact]
  public void Module_codes_live_in_the_7xx_block()
    => Assert.All(
      Enum.GetValues<ErrorCode>().Where(static code => code.ToString().StartsWith("Module", StringComparison.Ordinal)),
      static code => Assert.InRange((int)code, 700, 799));

  [Fact]
  public void The_7xx_block_belongs_to_the_core()
    => Assert.All(Enum.GetValues<ErrorCode>().Where(static code => (int)code / 100 == 7),
      static code => Assert.Equal(ErrorOwner.Core, ErrorCatalog.Get(code).Owner));

  [Fact]
  public void Code_text_has_the_pfw_prefix()
    => Assert.Equal("PFW217", ErrorCatalog.CodeText(ErrorCode.ClientNotFound));

  [Fact]
  public void Wiki_and_catalog_document_the_same_codes() {
    var documented = WikiSection.Matches(File.ReadAllText(_wikiPath))
      .Select(static match => match.Groups["code"].Value).ToArray();
    var known = Enum.GetValues<ErrorCode>().Select(ErrorCatalog.CodeText).ToArray();
    Assert.Equal(known.Order(StringComparer.Ordinal), documented.Order(StringComparer.Ordinal));
  }

  [Fact]
  public void Wiki_marks_retired_codes() {
    var wiki = File.ReadAllText(_wikiPath);
    foreach (var code in Enum.GetValues<ErrorCode>().Where(static code => ErrorCatalog.Get(code).Retired)) {
      var heading = "### " + ErrorCatalog.CodeText(code);
      var start = wiki.IndexOf(heading, StringComparison.Ordinal);
      var next = wiki.IndexOf("\n### ", start + heading.Length, StringComparison.Ordinal);
      var section = next < 0 ? wiki[start..] : wiki[start..next];
      Assert.Contains("Retired in 3.0.0", section, StringComparison.Ordinal);
    }
  }

  [Fact]
  public void Active_messages_never_suggest_removed_commands() {
    var texts = Enum.GetValues<ErrorCode>().Select(ErrorCatalog.Get).Where(static info => !info.Retired)
      .SelectMany(static info => new[] { info.Title, info.Cause, info.Fix });
    Assert.All(texts, static text => Assert.DoesNotMatch(RemovedCommand, text));
  }

  [Fact]
  public void Coded_exception_carries_code_and_detail() {
    var error = new CodedException(ErrorCode.ClientNotFound, "wsl:missing");
    Assert.Equal(ErrorCode.ClientNotFound, error.Code);
    Assert.Equal("wsl:missing", error.Detail);
    Assert.StartsWith("PFW217: ", error.Message, StringComparison.Ordinal);
  }
}
