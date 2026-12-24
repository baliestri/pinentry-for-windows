// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Reflection;

namespace PinentryForWindows.Cli.Commands;

/// <summary>What the header line, --version and help say about the running executable.</summary>
public sealed record ProductInfo(
  string Executable,
  string Tagline,
  string Version,
  string CommitSha,
  string CommitDate) {
  public const string TITLE = "Pinentry for Windows";
  public const string LICENSE = "zlib/libpng License";

  public string DisplayVersion => "v" + Version;

  /// <summary>
  ///   Reads the informational version and the CommitSha/CommitDate metadata that build/Versioning.targets writes.
  /// </summary>
  public static ProductInfo FromAssembly(Assembly assembly, string executable, string tagline) {
    var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
    string? sha = null;
    string? date = null;
    foreach (var metadata in assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
      switch (metadata.Key) {
        case "CommitSha": sha = metadata.Value; break;
        case "CommitDate": date = metadata.Value; break;
      }

    return new ProductInfo(executable, tagline, string.IsNullOrWhiteSpace(version) ? "0.0.0-dev" : version,
      string.IsNullOrWhiteSpace(sha) ? "0000000" : sha, string.IsNullOrWhiteSpace(date) ? "unknown" : date);
  }
}
