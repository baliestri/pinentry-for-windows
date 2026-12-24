// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.IO.Pipes;
using PinentryForWindows.Contracts.Protocols;
using PinentryForWindows.Module.Tunnel.Config;
using PinentryForWindows.Module.Tunnel.Windows;

namespace PinentryForWindows.Module.Tunnel.Tests.Windows;

public sealed class SessionTests : IDisposable {
  private readonly static byte[] _listKeys = [0, 0, 0, 1, 11];
  private readonly static byte[] _answer = [0, 0, 0, 5, 12, 0, 0, 0, 0];
  private readonly string _directory = Directory.CreateTempSubdirectory("pfw-tunnel-").FullName;

  public void Dispose()
    => Directory.Delete(_directory, true);

  [Theory]
  [InlineData(KnownProtocols.GPG_AGENT_EXTRA, "PFW505")]
  [InlineData(KnownProtocols.SSH_AGENT, "PFW510")]
  public async Task Disabled_target_is_refused_without_a_byte_on_stdout(string protocol, string code) {
    var ct = TestContext.Current.CancellationToken;
    using var session = Start(protocol);
    var output = session.StandardOutput.ReadToEndAsync(ct);
    var error = session.StandardError.ReadToEndAsync(ct);
    await session.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(10), ct);

    Assert.Equal(1, session.ExitCode);
    Assert.Empty(await output);
    Assert.Contains(code, await error, StringComparison.Ordinal);
  }

  [Fact]
  public async Task Unknown_protocol_is_misuse() {
    var ct = TestContext.Current.CancellationToken;
    using var session = Start("pfw-other/1");
    await session.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(10), ct);
    Assert.Equal(2, session.ExitCode);
  }

  [Fact]
  public async Task Two_session_processes_take_turns_and_leave_when_the_client_does() {
    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    deadline.CancelAfter(TimeSpan.FromSeconds(20));
    var ct = deadline.Token;
    var pipe = "pfw-test-" + Guid.NewGuid().ToString("N");
    new TunnelConfigStore(Path.Combine(_directory, "tunnel.json")).Save(new TunnelConfig(Ssh: true, SshPipe: pipe));
    await using var agent = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
      PipeOptions.Asynchronous);
    using var one = Start(KnownProtocols.SSH_AGENT);
    using var two = Start(KnownProtocols.SSH_AGENT);
    Process[] sessions = [one, two];
    foreach (var session in sessions)
      await SshAgentMessage.WriteAsync(session.StandardInput.BaseStream, _listKeys, ct);

    foreach (var _ in sessions) {
      await agent.WaitForConnectionAsync(ct);
      Assert.Equal(_listKeys, await SshAgentMessage.ReadAsync(agent, ct));
      await SshAgentMessage.WriteAsync(agent, _answer, ct);
      Assert.Null(await SshAgentMessage.ReadAsync(agent, ct));
      agent.Disconnect();
    }

    foreach (var session in sessions) {
      Assert.Equal(_answer, await SshAgentMessage.ReadAsync(session.StandardOutput.BaseStream, ct));
      session.StandardInput.Close();
      await session.WaitForExitAsync(ct);
      Assert.Equal(0, session.ExitCode);
    }
  }

  private Process Start(string protocol)
    => Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "pfw-tunnel.exe"),
      ["--pfw-session", protocol, "wsl:test"]) {
      UseShellExecute = false,
      CreateNoWindow = true,
      RedirectStandardInput = true,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
      Environment = { ["PFW_DATA_DIR"] = _directory }
    })!;
}
