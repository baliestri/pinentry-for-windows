// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text.Json.Serialization;

namespace PinentryForWindows.Cli.Modules;

/// <summary>Generated serialization of the GitHub releases API, so that reading it needs no reflection.</summary>
[JsonSourceGenerationOptions(RespectNullableAnnotations = true)]
[JsonSerializable(typeof(GitHubRelease[]))]
internal sealed partial class CliJsonContext : JsonSerializerContext;
