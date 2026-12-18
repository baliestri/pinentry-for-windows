// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.IO.Pipes;
using System.Security.Principal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Tests.Shared;
using PinentryForWindows.Windows.Broker;
using PinentryForWindows.Windows.Commands;

namespace PinentryForWindows.Windows.Tests.Broker;

public sealed class SshAgentConnectorTests {
  private readonly static byte[] ListKeys = [0, 0, 0, 1, 11];
  private readonly static byte[] Answer = [0, 0, 0, 5, 12, 0, 0, 0, 0];

  [Fact]
  public async Task Simultaneous_requests_take_turns_on_the_pipe() {
    using var deadline = Deadline();
    var ct = deadline.Token;
    var name = "pfw-test-" + Guid.NewGuid().ToString("N");
    await using var server = Listen(name);
    Assert.True(SshAgentConnector.PipeExists(name));
    Assert.Equal(PinentryDiagnostics.DoctorSeverity.Ok, PinentryDiagnostics.SshPipeCheck(name).Severity);

    var connector = new SshAgentConnector(name);
    var requests = Enumerable.Range(0, 4).Select(_ => connector.ExchangeAsync([ListKeys], ct)).ToArray();
    foreach (var _ in requests) {
      await server.WaitForConnectionAsync(ct);
      Assert.Equal(ListKeys, await SshAgentMessage.ReadAsync(server, ct));
      await SshAgentMessage.WriteAsync(server, Answer, ct);
      Assert.Null(await SshAgentMessage.ReadAsync(server, ct));
      server.Disconnect();
    }

    Assert.All(await Task.WhenAll(requests), answer => Assert.Equal(Answer, answer));
  }

  [Fact]
  public async Task Cancelled_request_keeps_the_pipe_until_the_agent_answers() {
    using var deadline = Deadline();
    var ct = deadline.Token;
    var name = "pfw-test-" + Guid.NewGuid().ToString("N");
    await using var server = Listen(name);
    using var session = new CancellationTokenSource();
    var request = new SshAgentConnector(name).ExchangeAsync([ListKeys], session.Token);
    await server.WaitForConnectionAsync(ct);
    Assert.Equal(ListKeys, await SshAgentMessage.ReadAsync(server, ct));

    await session.CancelAsync();
    Assert.False(request.IsCompleted);
    await SshAgentMessage.WriteAsync(server, Answer, ct);
    Assert.Equal(Answer, await request);
  }

  [Fact]
  public async Task Agent_hanging_up_without_an_answer_is_reported_as_unavailable() {
    using var deadline = Deadline();
    var ct = deadline.Token;
    var name = "pfw-test-" + Guid.NewGuid().ToString("N");
    await using var server = Listen(name);
    var request = new SshAgentConnector(name).ExchangeAsync([ListKeys], ct);
    await server.WaitForConnectionAsync(ct);
    Assert.Equal(ListKeys, await SshAgentMessage.ReadAsync(server, ct));
    server.Disconnect();
    await ErrorAssert.ThrowsAsync(ErrorCode.SshAgentUnavailable, () => request);
  }

  [Fact]
  public async Task Missing_pipe_is_reported_as_unavailable() {
    var name = "pfw-test-" + Guid.NewGuid().ToString("N");
    Assert.False(SshAgentConnector.PipeExists(name));
    Assert.Equal(ErrorCode.SshAgentUnavailable, PinentryDiagnostics.SshPipeCheck(name).Code);
    await ErrorAssert.ThrowsAsync(ErrorCode.SshAgentUnavailable,
      () => new SshAgentConnector(name).ExchangeAsync([ListKeys], TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData("openssh-ssh-agent", "openssh-ssh-agent")]
  [InlineData(@"\\.\pipe\openssh-ssh-agent", "openssh-ssh-agent")]
  [InlineData(@"\\.\PIPE\my agent", "my agent")]
  public void Local_pipe_names_are_accepted(string value, string expected) {
    Assert.True(SshAgentConnector.TryNormalizePipe(value, out var name));
    Assert.Equal(expected, name);
  }

  [Theory]
  [InlineData("")]
  [InlineData(@"\\.\pipe\")]
  [InlineData(@"\\server\pipe\openssh-ssh-agent")]
  [InlineData("//server/pipe/openssh-ssh-agent")]
  [InlineData("name\" --other")]
  public void Remote_or_malformed_pipes_are_refused(string value)
    => Assert.False(SshAgentConnector.TryNormalizePipe(value, out var _));

  [Fact]
  public void Only_the_user_and_the_system_may_own_the_pipe() {
    var user = new SecurityIdentifier("S-1-5-21-1-2-3-1001");
    Assert.True(SshAgentConnector.IsTrustedOwner(user, user));
    Assert.True(SshAgentConnector.IsTrustedOwner(new SecurityIdentifier("S-1-5-18"), user));
    Assert.True(SshAgentConnector.IsTrustedOwner(new SecurityIdentifier("S-1-5-32-544"), user));
    Assert.False(SshAgentConnector.IsTrustedOwner(new SecurityIdentifier("S-1-5-21-1-2-3-1002"), user));
    Assert.False(SshAgentConnector.IsTrustedOwner(null, null));
  }

  private static CancellationTokenSource Deadline() {
    var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    deadline.CancelAfter(TimeSpan.FromSeconds(10));
    return deadline;
  }

  private static NamedPipeServerStream Listen(string name)
    => new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
}
