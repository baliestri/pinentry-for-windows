// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Errors;
using PinentryForWindows.Windows.Broker;

namespace PinentryForWindows.Windows.Tests.Broker;

public sealed class BrokerErrorLogTests : IDisposable {
  private readonly string _directory = Directory.CreateTempSubdirectory("pfw-broker-log-").FullName;
  private string CurrentPath => Path.Combine(_directory, "broker.log");
  private string PreviousPath => CurrentPath + ".1";

  public void Dispose()
    => Directory.Delete(_directory, true);

  [Fact]
  public void Lines_hold_only_time_code_and_fixed_title() {
    var log = new BrokerErrorLog(_directory);
    Assert.Null(log.ReadLast());
    log.Write(PfwErrorCode.BrokerSessionFailed);
    log.Write(PfwErrorCode.ClientRejectedNoAgentAccess);

    var lines = File.ReadAllLines(CurrentPath);
    Assert.Equal(2, lines.Length);
    var title = PfwErrorCatalog.Get(PfwErrorCode.ClientRejectedNoAgentAccess).Title;
    Assert.EndsWith($"Z PFW405 {title}", lines[1], StringComparison.Ordinal);
    var last = Assert.NotNull(log.ReadLast());
    Assert.Equal(PfwErrorCode.ClientRejectedNoAgentAccess, last.Code);
    Assert.InRange(last.TimeUtc, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddSeconds(1));
  }

  [Fact]
  public void Rotation_bounds_the_size_and_keeps_one_previous_file() {
    const int LIMIT = 512;
    var log = new BrokerErrorLog(_directory, LIMIT);
    for (var i = 0; i < 50; i++) log.Write(PfwErrorCode.BrokerSessionFailed);

    Assert.Equal(2, Directory.GetFiles(_directory).Length);
    Assert.InRange(new FileInfo(CurrentPath).Length, 1, LIMIT);
    Assert.InRange(new FileInfo(PreviousPath).Length, 1, LIMIT);

    File.Delete(CurrentPath);
    Assert.NotNull(log.ReadLast());
    log.Delete();
    Assert.Empty(Directory.GetFiles(_directory));
  }

  [Fact]
  public void Concurrent_sessions_never_mix_or_lose_lines() {
    var log = new BrokerErrorLog(_directory);
    Parallel.For(0, 200, _ => log.Write(PfwErrorCode.ClientRejectedNotPaired));
    var lines = File.ReadAllLines(CurrentPath);
    Assert.Equal(200, lines.Length);
    Assert.All(lines, static line => Assert.Contains(" PFW404 ", line, StringComparison.Ordinal));
  }

  [Fact]
  public void Locked_or_damaged_log_never_fails_the_broker() {
    var log = new BrokerErrorLog(_directory);
    log.Write(PfwErrorCode.BrokerSessionFailed);
    using (new FileStream(CurrentPath, FileMode.Open, FileAccess.Read, FileShare.None)) {
      log.Write(PfwErrorCode.BrokerListenFailed);
      Assert.Null(log.ReadLast());
    }

    File.AppendAllText(CurrentPath, "2026-01-01T00:00:00.000Z PFW999 unknown\ngarbage\n");
    Assert.Equal(PfwErrorCode.BrokerSessionFailed, Assert.NotNull(log.ReadLast()).Code);
  }

  [Fact]
  public void Missing_directory_is_tolerated() {
    var log = new BrokerErrorLog(Path.Combine(_directory, "missing"));
    Assert.Null(log.ReadLast());
    log.Delete();
  }
}
