// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using PinentryForWindows.Contracts;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;

namespace PinentryForWindows.Cli.Modules;

/// <summary>
///   Releases tagged <c>&lt;module&gt;/v*</c> in this repository. Only HTTPS addresses are used; the list covers the
///   100 most recent releases.
/// </summary>
public sealed class GitHubModuleReleaseSource(HttpClient http, string repository = GitHubModuleReleaseSource.REPOSITORY)
  : IModuleReleaseSource {
  [SuppressMessage("ReSharper", "MemberCanBePrivate.Global",
    Justification = "Public default of the public constructor: names the repository a caller gets without a fork.")]
  public const string REPOSITORY = "baliestri/pinentry-for-windows";

  private const long MAX_LIST_BYTES = 8L * 1024 * 1024;
  private const long MAX_MANIFEST_BYTES = 64L * 1024;
  private const long MAX_ASSET_BYTES = 256L * 1024 * 1024;

  public async Task<IReadOnlyList<ModuleReleaseCandidate>> ListAsync(string name, CancellationToken ct) {
    using var request = new HttpRequestMessage(HttpMethod.Get,
      new Uri($"https://api.github.com/repos/{repository}/releases?per_page=100"));
    request.Headers.Accept.ParseAdd("application/vnd.github+json");
    var body = await ReadAsync(request, MAX_LIST_BYTES, ct).ConfigureAwait(false);
    GitHubRelease[] releases;
    try { releases = JsonSerializer.Deserialize(body, CliJsonContext.Default.GitHubReleaseArray) ?? []; }
    catch (JsonException error) {
      throw new CodedException(ErrorCode.ModuleDownloadFailed, "the list of releases could not be read", error);
    }

    var prefix = name + "/v";
    var candidates = new List<ModuleReleaseCandidate>();
    foreach (var release in releases) {
      if (release.Draft ||
          !release.TagName.StartsWith(prefix, StringComparison.Ordinal) ||
          !ModuleVersion.TryParse(release.TagName[prefix.Length..], out var version)) {
        continue;
      }

      var assets = release.Assets
        .Where(static asset => string.Equals(asset.BrowserDownloadUrl.Scheme, Uri.UriSchemeHttps,
          StringComparison.Ordinal))
        .GroupBy(static asset => asset.Name, StringComparer.Ordinal)
        .ToDictionary(static group => group.Key, static group => group.First().BrowserDownloadUrl,
          StringComparer.Ordinal);
      candidates.Add(new ModuleReleaseCandidate(name, version, release.Prerelease, assets));
    }

    return candidates;
  }

  public async Task<ModuleRelease> ReadReleaseAsync(ModuleReleaseCandidate candidate, CancellationToken ct) {
    if (!candidate.Assets.TryGetValue(ModuleCatalog.MANIFEST_FILE, out var address)) {
      throw new CodedException(ErrorCode.ModuleNotFound, "this release has no module.json");
    }

    using var request = new HttpRequestMessage(HttpMethod.Get, address);
    var body = await ReadAsync(request, MAX_MANIFEST_BYTES, ct).ConfigureAwait(false);
    try {
      return JsonSerializer.Deserialize(body, ContractsJsonContext.Default.ModuleRelease) ?? throw new JsonException();
    }
    catch (JsonException error) {
      throw new CodedException(ErrorCode.ModuleManifestInvalid, "the module.json of the release could not be read",
        error);
    }
  }

  public async Task DownloadAsync(ModuleReleaseCandidate candidate, string file, Stream destination,
    CancellationToken ct) {
    if (!candidate.Assets.TryGetValue(file, out var address)) {
      throw new CodedException(ErrorCode.ModuleNotFound, "this release does not have the file its module.json names");
    }

    using var request = new HttpRequestMessage(HttpMethod.Get, address);
    await SendAsync(request, destination, MAX_ASSET_BYTES, ct).ConfigureAwait(false);
  }

  private async Task<byte[]> ReadAsync(HttpRequestMessage request, long limit, CancellationToken ct) {
    using var buffer = new MemoryStream();
    await SendAsync(request, buffer, limit, ct).ConfigureAwait(false);
    return buffer.ToArray();
  }

  private async Task SendAsync(HttpRequestMessage request, Stream destination, long limit, CancellationToken ct) {
    try {
      using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
        .ConfigureAwait(false);
      response.EnsureSuccessStatusCode();
      var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
      await using (body.ConfigureAwait(false)) {
        var chunk = new byte[81920];
        long total = 0;
        int read;
        while ((read = await body.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0) {
          total += read;
          if (total > limit) {
            throw new CodedException(ErrorCode.ModuleDownloadFailed, "the file is larger than a module can be");
          }

          await destination.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
        }
      }
    }
    catch (Exception error) when (error is HttpRequestException or IOException or TaskCanceledException &&
                                  !ct.IsCancellationRequested) {
      throw new CodedException(ErrorCode.ModuleDownloadFailed, null, error);
    }
  }
}
