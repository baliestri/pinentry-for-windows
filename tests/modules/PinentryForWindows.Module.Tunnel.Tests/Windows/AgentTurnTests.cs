// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using PinentryForWindows.Module.Tunnel.Windows;

namespace PinentryForWindows.Module.Tunnel.Tests.Windows;

public sealed class AgentTurnTests {
  private readonly static TimeSpan _gap = TimeSpan.FromMilliseconds(50);
  private readonly string _name = @"Local\pfw-test-" + Guid.NewGuid().ToString("N");

  [Fact]
  public async Task Second_turn_starts_only_after_the_first_ends_and_the_gap_passes() {
    var ct = TestContext.Current.CancellationToken;
    var first = await AgentTurn.TakeAsync(_name, _gap, ct);
    var second = AgentTurn.TakeAsync(_name, _gap, ct);
    await Task.Delay(100, ct);
    Assert.False(second.IsCompleted);

    var clock = Stopwatch.StartNew();
    var ending = first.DisposeAsync();
    await using var taken = await second.WaitAsync(TimeSpan.FromSeconds(5), ct);
    Assert.True(clock.Elapsed >= _gap - TimeSpan.FromMilliseconds(5));
    await ending;
  }

  [Fact]
  public async Task Waiting_for_a_turn_can_be_cancelled() {
    await using var first = await AgentTurn.TakeAsync(_name, _gap, TestContext.Current.CancellationToken);
    using var leaving = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AgentTurn.TakeAsync(_name, _gap, leaving.Token));
  }

  [Fact]
  public async Task Turn_abandoned_by_a_killed_process_is_taken_over() {
    var ct = TestContext.Current.CancellationToken;
    using var keepAlive = new Mutex(false, _name);
    var abandoning = new Thread(() => new Mutex(false, _name).WaitOne());
    abandoning.Start();
    abandoning.Join();

    await using var turn = await AgentTurn.TakeAsync(_name, _gap, ct).WaitAsync(TimeSpan.FromSeconds(5), ct);
  }
}
