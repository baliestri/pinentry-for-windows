// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text.Json;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Module.Tunnel.Config;

/// <summary>Reads and replaces <c>tunnel.json</c>, next to the other files of Pinentry for Windows.</summary>
internal sealed class TunnelConfigStore(string path) {
  public static TunnelConfigStore Default => new(System.IO.Path.Combine(DefaultDirectory, "tunnel.json"));

  /// <summary>The same directory pfw uses: <c>PFW_DATA_DIR</c> applies on Windows only.</summary>
  private static string DefaultDirectory {
    get
    {
      if (!OperatingSystem.IsWindows()) {
        return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config",
          "PinentryForWindows");
      }

      var configured = Environment.GetEnvironmentVariable("PFW_DATA_DIR");
      return string.IsNullOrWhiteSpace(configured)
        ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
          "PinentryForWindows")
        : System.IO.Path.GetFullPath(configured);
    }
  }

  public string Path => path;

  public TunnelConfig Load() {
    if (!File.Exists(path)) {
      return new TunnelConfig();
    }

    try {
      return JsonSerializer.Deserialize(File.ReadAllText(path), TunnelJsonContext.Default.TunnelConfig) ??
             throw new JsonException();
    }
    catch (JsonException error) {
      throw new CodedException(ErrorCode.FileAccessFailed, $"{path} is not valid; fix it or delete it", error);
    }
  }

  public void Save(TunnelConfig config) {
    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
    var staged = path + ".new";
    File.WriteAllText(staged, JsonSerializer.Serialize(config, TunnelJsonContext.Default.TunnelConfig));
    if (!OperatingSystem.IsWindows()) {
      File.SetUnixFileMode(staged, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    File.Move(staged, path, true);
  }
}
