// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Module.Tunnel.Windows;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Module.Tunnel.Tests.Windows;

public sealed class SshAgentConnectorTests {
  private readonly static byte[] _listKeys = [0, 0, 0, 1, 11];
  private readonly static byte[] _answer = [0, 0, 0, 5, 12, 0, 0, 0, 0];

  [Fact]
  public async Task Simultaneous_requests_take_turns_on_the_pipe() {
    using var deadline = Deadline();
    var ct = deadline.Token;
    var name = "pfw-test-" + Guid.NewGuid().ToString("N");
    await using var server = Listen(name);
    Assert.True(SshAgentConnector.PipeExists(name));

    await using var connector = Connector(name);
    var requests = Enumerable.Range(0, 4).Select(_ => connector.ExchangeAsync([_listKeys], ct)).ToArray();
    foreach (var _ in requests) {
      await server.WaitForConnectionAsync(ct);
      Assert.Equal(_listKeys, await SshAgentMessage.ReadAsync(server, ct));
      await SshAgentMessage.WriteAsync(server, _answer, ct);
      Assert.Null(await SshAgentMessage.ReadAsync(server, ct));
      server.Disconnect();
    }

    Assert.All(await Task.WhenAll(requests), answer => Assert.Equal(_answer, answer));
  }

  [Fact]
  public async Task Cancelled_request_keeps_the_pipe_until_the_agent_answers() {
    using var deadline = Deadline();
    var ct = deadline.Token;
    var name = "pfw-test-" + Guid.NewGuid().ToString("N");
    await using var server = Listen(name);
    using var session = new CancellationTokenSource();
    await using var connector = Connector(name);
    var request = connector.ExchangeAsync([_listKeys], session.Token);
    await server.WaitForConnectionAsync(ct);
    Assert.Equal(_listKeys, await SshAgentMessage.ReadAsync(server, ct));

    await session.CancelAsync();
    Assert.False(request.IsCompleted);
    await SshAgentMessage.WriteAsync(server, _answer, ct);
    Assert.Equal(_answer, await request);
  }

  [Fact]
  public async Task Agent_hanging_up_without_an_answer_is_reported_as_unavailable() {
    using var deadline = Deadline();
    var ct = deadline.Token;
    var name = "pfw-test-" + Guid.NewGuid().ToString("N");
    await using var server = Listen(name);
    await using var connector = Connector(name);
    var request = connector.ExchangeAsync([_listKeys], ct);
    await server.WaitForConnectionAsync(ct);
    Assert.Equal(_listKeys, await SshAgentMessage.ReadAsync(server, ct));
    server.Disconnect();
    await ErrorAssert.ThrowsAsync(ErrorCode.SshAgentUnavailable, () => request);
  }

  [Fact]
  public async Task Missing_pipe_is_reported_as_unavailable() {
    var name = "pfw-test-" + Guid.NewGuid().ToString("N");
    Assert.False(SshAgentConnector.PipeExists(name));
    await using var connector = Connector(name);
    await ErrorAssert.ThrowsAsync(ErrorCode.SshAgentUnavailable,
      () => connector.ExchangeAsync([_listKeys], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task Separate_connectors_share_the_turn() {
    using var deadline = Deadline();
    var ct = deadline.Token;
    var name = "pfw-test-" + Guid.NewGuid().ToString("N");
    await using var server = Listen(name);
    await using var one = Connector(name);
    await using var two = Connector(name);
    var first = one.ExchangeAsync([_listKeys], ct);
    await server.WaitForConnectionAsync(ct);
    var second = two.ExchangeAsync([_listKeys], ct);
    Assert.Equal(_listKeys, await SshAgentMessage.ReadAsync(server, ct));
    await SshAgentMessage.WriteAsync(server, _answer, ct);
    Assert.Null(await SshAgentMessage.ReadAsync(server, ct));
    server.Disconnect();
    Assert.Equal(_answer, await first);

    // Connecting before the gap passes is what breaks gpg-agent.
    var clock = Stopwatch.StartNew();
    await server.WaitForConnectionAsync(ct);
    Assert.True(clock.Elapsed > TimeSpan.FromMilliseconds(25));
    Assert.Equal(_listKeys, await SshAgentMessage.ReadAsync(server, ct));
    await SshAgentMessage.WriteAsync(server, _answer, ct);
    Assert.Equal(_answer, await second);
  }

  [Fact]
  public void Only_the_user_and_the_system_may_own_the_pipe() {
    var user = new SecurityIdentifier("S-1-5-21-1-2-3-1001");
    Assert.True(SshAgentConnector.IsTrustedOwner(user, user));
    Assert.True(SshAgentConnector.IsTrustedOwner(new SecurityIdentifier("S-1-5-18"), user));
    Assert.True(SshAgentConnector.IsTrustedOwner(new SecurityIdentifier("S-1-5-32-544"), user));
    Assert.False(SshAgentConnector.IsTrustedOwner(new SecurityIdentifier("S-1-5-21-1-2-3-1002"), user));
    Assert.False(SshAgentConnector.IsTrustedOwner(null, null));
  }

  // Every test has its own turn, apart from the one the user's real sessions take.
  private static SshAgentConnector Connector(string name)
    => new(name, @"Local\" + name);

  private static CancellationTokenSource Deadline() {
    var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    deadline.CancelAfter(TimeSpan.FromSeconds(10));
    return deadline;
  }

  private static NamedPipeServerStream Listen(string name)
    => new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
}
