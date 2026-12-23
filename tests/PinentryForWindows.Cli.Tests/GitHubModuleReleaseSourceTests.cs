// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net;
using System.Text;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Cli.Tests;

public sealed class GitHubModuleReleaseSourceTests {
  private const string RELEASES = """
    [
      {"tag_name":"v3.0.0","draft":false,"prerelease":false,"assets":[]},
      {"tag_name":"tunnel/v1.0.0","draft":false,"prerelease":false,"assets":[
        {"name":"module.json","browser_download_url":"https://github.com/o/r/releases/download/tunnel/v1.0.0/module.json"},
        {"name":"pfw-tunnel-linux-x86_64","browser_download_url":"http://example.invalid/pfw-tunnel-linux-x86_64"}]},
      {"tag_name":"tunnel/v1.1.0","draft":false,"prerelease":true,"assets":[]},
      {"tag_name":"tunnel/v2.0.0","draft":true,"prerelease":false,"assets":[]},
      {"tag_name":"tunnel/vnext","draft":false,"prerelease":false,"assets":[]}
    ]
    """;

  private const string MODULE_JSON = """
    {"name":"tunnel","version":"1.0.0","contractVersion":1,"description":"d","protocols":["pfw-ssh-agent/1"],
     "capabilities":["cli"],"assets":{"linux-x64":{"file":"pfw-tunnel-linux-x86_64","sha256":"00"}}}
    """;

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task Lists_only_published_releases_of_the_module() {
    var handler = new StubHandler(static _ => Text(RELEASES));
    using var http = new HttpClient(handler);

    var candidates = await new GitHubModuleReleaseSource(http).ListAsync("tunnel", Ct);

    Assert.Equal(new Uri("https://api.github.com/repos/baliestri/pinentry-for-windows/releases?per_page=100"),
      Assert.Single(handler.Requests));
    Assert.Equal([new Version(1, 0, 0), new Version(1, 1, 0)], candidates.Select(static c => c.Version));
    Assert.False(candidates[0].Prerelease);
    Assert.True(candidates[1].Prerelease);
    Assert.Equal(["module.json"], candidates[0].Assets.Keys, StringComparer.Ordinal);
  }

  [Fact]
  public async Task Reads_the_module_json_of_a_release() {
    using var http = new HttpClient(new StubHandler(static request =>
      request.RequestUri!.AbsolutePath.EndsWith("/module.json", StringComparison.Ordinal)
        ? Text(MODULE_JSON)
        : Text(RELEASES)));
    var source = new GitHubModuleReleaseSource(http);
    var candidate = (await source.ListAsync("tunnel", Ct))[0];

    var release = await source.ReadReleaseAsync(candidate, Ct);

    Assert.Equal("tunnel", release.Name);
    Assert.Equal("pfw-tunnel-linux-x86_64", release.Assets["linux-x64"].File);
  }

  [Fact]
  public async Task Http_failure_is_pfw704() {
    using var http =
      new HttpClient(new StubHandler(static _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));

    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleDownloadFailed,
      () => new GitHubModuleReleaseSource(http).ListAsync("tunnel", Ct));
  }

  [Fact]
  public async Task Download_copies_the_asset_and_a_missing_asset_is_pfw703() {
    using var http = new HttpClient(new StubHandler(static _ => new HttpResponseMessage(HttpStatusCode.OK) {
      Content = new ByteArrayContent("binary"u8.ToArray())
    }));
    var source = new GitHubModuleReleaseSource(http);
    var candidate = new ModuleReleaseCandidate("tunnel", new Version(1, 0, 0), false,
      new Dictionary<string, Uri>(StringComparer.Ordinal)
        { ["pfw-tunnel"] = new("https://example.invalid/pfw-tunnel") });
    using var destination = new MemoryStream();

    await source.DownloadAsync(candidate, "pfw-tunnel", destination, Ct);

    Assert.Equal("binary"u8.ToArray(), destination.ToArray());
    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleNotFound,
      () => source.DownloadAsync(candidate, "other", new MemoryStream(), Ct));
  }

  private static HttpResponseMessage Text(string json)
    => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

  private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler {
    public List<Uri?> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
      CancellationToken cancellationToken) {
      Requests.Add(request.RequestUri);
      return Task.FromResult(respond(request));
    }
  }
}
