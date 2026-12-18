// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text;
using PinentryForWindows.Windows.Broker;

namespace PinentryForWindows.Windows.Tests.Broker;

public sealed class BrokerProcessManagerTests {
  [Fact]
  public void Pid_record_round_trips_and_rejects_malformed_text() {
    var record = new BrokerProcessManager.BrokerPidRecord(4321, 639000000000000000L);
    var serialized = BrokerProcessManager.SerializePidRecord(record);

    Assert.Equal("4321\n639000000000000000\n", serialized);
    Assert.True(BrokerProcessManager.TryParsePidRecord(serialized, out var parsed));
    Assert.Equal(record, parsed);
    Assert.Equal("PID 4321", parsed.ToString());

    Assert.False(BrokerProcessManager.TryParsePidRecord(string.Empty, out var _));
    Assert.False(BrokerProcessManager.TryParsePidRecord("4321\n", out var _));
    Assert.False(BrokerProcessManager.TryParsePidRecord("not-a-pid\n123\n", out var _));
    Assert.False(BrokerProcessManager.TryParsePidRecord("1234\n0\n", out var _));
  }

  [Theory]
  [InlineData("4321\n639000000000000000\n1\n")]
  [InlineData("4321\n639000000000000000\n1\n1\n")]
  public void Pid_records_written_by_2x_still_identify_the_broker(string content) {
    // Releases 2.x appended the gpg-agent and SSH forwarding flags.
    Assert.True(BrokerProcessManager.TryParsePidRecord(content, out var parsed));
    Assert.Equal(new BrokerProcessManager.BrokerPidRecord(4321, 639000000000000000L), parsed);
  }

  [Fact]
  public void Status_returns_stopped_and_cleans_stale_pid_file() {
    var directory = TestDirectory();
    try {
      var pidPath = Path.Combine(directory, "broker.pid");
      File.WriteAllText(pidPath, "999999\n123456\n", Encoding.UTF8);

      var exitCode = BrokerProcessManager.Status(directory);

      Assert.Equal(1, exitCode);
      Assert.False(File.Exists(pidPath));
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public void FormatAutostartCommand_starts_the_broker_without_options()
    => Assert.Equal("\"C:\\Tools\\pfw.exe\" broker start \"C:\\Data\\broker\"",
      BrokerProcessManager.FormatAutostartCommand(@"C:\Tools\pfw.exe", @"C:\Data\broker"));

  [Theory]
  [InlineData("\"C:\\Tools\\pfw.exe\" broker start \"C:\\Data\\broker\"", "C:\\Data\\broker")]
  [InlineData(
    "\"C:\\Tools\\pfw.exe\" broker start \"C:\\Data\\broker\" --enable-gpg-agent --gpg-extra-socket \"C:\\x\"",
    "C:\\Data\\broker")]
  [InlineData("\"C:\\Other\\pfw.exe\" broker start \"C:\\Data\\broker\"", null)]
  [InlineData("\"C:\\Tools\\pfw.exe\" --broker \"C:\\Data\\broker\"", null)]
  public void Autostart_directory_is_read_from_the_current_form(string command, string? expected)
    => Assert.Equal(expected, BrokerProcessManager.AutostartDirectory(command, @"C:\Tools\pfw.exe"));

  private static string TestDirectory() {
    var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    var directory = Path.Combine(root, "artifacts", "tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    return directory;
  }
}
