// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text;
using PinentryForWindows.Windows.Commands;

namespace PinentryForWindows.Windows.Tests.Commands;

public sealed class GnuPgConfigManagerTests {
  [Fact]
  public void FormatPinentryLine_uses_forward_slashes_and_quotes_spaces() {
    Assert.Equal("pinentry-program C:/Tools/pfw.exe", GnuPgConfigManager.FormatPinentryLine(@"C:\Tools\pfw.exe"));
    Assert.Equal("pinentry-program \"C:/Program Files/pfw.exe\"",
      GnuPgConfigManager.FormatPinentryLine(@"C:\Program Files\pfw.exe"));
  }

  [Fact]
  public async Task Configure_and_unconfigure_backup_and_restore_previous_pinentry() {
    var directory = TestDirectory();
    try {
      var configPath = Path.Combine(directory, "gpg-agent.conf");
      await File.WriteAllTextAsync(configPath, "default-cache-ttl 300\npinentry-program C:/Other/pinentry.exe\n",
        Encoding.UTF8, TestContext.Current.CancellationToken);

      var pfwPath = Path.Combine(directory, "pfw.exe");
      var changed = await GnuPgConfigManager.ConfigurePinentryAsync(directory, pfwPath, false, true,
        TestContext.Current.CancellationToken);
      Assert.True(changed);
      Assert.Equal(Path.GetFullPath(pfwPath),
        await GnuPgConfigManager.ReadConfiguredPinentryAsync(directory, TestContext.Current.CancellationToken));
      Assert.Single(Directory.GetFiles(directory, "gpg-agent.conf.pinentry-for-windows.*.bak"));

      var undone = await GnuPgConfigManager.UnconfigurePinentryAsync(directory, pfwPath, true, false,
        TestContext.Current.CancellationToken);
      Assert.True(undone);
      var restored = await File.ReadAllLinesAsync(configPath, TestContext.Current.CancellationToken);
      Assert.Contains("default-cache-ttl 300", restored, StringComparer.Ordinal);
      Assert.Contains("pinentry-program C:/Other/pinentry.exe", restored, StringComparer.Ordinal);
    }
    finally { Directory.Delete(directory, true); }
  }

  private static string TestDirectory() {
    var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    var directory = Path.Combine(root, "artifacts", "tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    return directory;
  }
}
