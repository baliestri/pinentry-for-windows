// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text.Json.Serialization;

namespace PinentryForWindows.Cli.Modules;

/// <summary>One file attached to a GitHub release, as the releases API describes it.</summary>
internal sealed record GitHubAsset(
  [property: JsonPropertyName("name")] string Name,
  [property: JsonPropertyName("browser_download_url")]
  Uri BrowserDownloadUrl);
