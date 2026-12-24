// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text.Json.Serialization;

namespace PinentryForWindows.Cli.Modules;

/// <summary>The fields of the GitHub releases API that module installation reads; not a pfw contract.</summary>
internal sealed record GitHubRelease(
  [property: JsonPropertyName("tag_name")]
  string TagName,
  [property: JsonPropertyName("draft")] bool Draft,
  [property: JsonPropertyName("prerelease")]
  bool Prerelease,
  [property: JsonPropertyName("assets")] IReadOnlyList<GitHubAsset> Assets);
