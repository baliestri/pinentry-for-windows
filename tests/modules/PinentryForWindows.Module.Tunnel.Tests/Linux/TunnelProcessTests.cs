// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text.Json;
using PinentryForWindows.Contracts;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Module.Tunnel.Linux;

namespace PinentryForWindows.Module.Tunnel.Tests.Linux;

/// <summary>
///   The commands in real <c>pfw-tunnel</c> processes, with a home directory of their own. A script stands in for pfw,
///   and only the SSH target runs, so that GnuPG is never asked for its directories.
/// </summary>
public sealed class TunnelProcessTests {
  private const string CORE = """
    #!/bin/sh
    if [ "$1" = "--channel" ]; then exec /bin/cat; fi
    shift
    "$PFW_TEST_TUNNEL" "$@"
    """;

  [Fact]
  public async Task Background_tunnel_starts_serves_and_stops() {
    if (OperatingSystem.IsLinux()) {
      await InHomeAsync(BackgroundAsync);
    }
  }

  [Fact]
  public async Task Socket_of_another_program_is_not_taken() {
    if (OperatingSystem.IsLinux()) {
      await InHomeAsync(OccupiedSocketAsync);
    }
  }

  [Fact]
  public async Task Second_tunnel_does_not_hide_the_first() {
    if (OperatingSystem.IsLinux()) {
      await InHomeAsync(SecondTunnelAsync);
    }
  }

  [Fact]
  public async Task Configure_keeps_the_answers_without_a_terminal() {
    if (OperatingSystem.IsLinux()) {
      await InHomeAsync(ConfigureAsync);
    }
  }

  [Fact]
  public async Task Doctor_answers_pfw_with_the_state_of_the_tunnel() {
    if (OperatingSystem.IsLinux()) {
      await InHomeAsync(DoctorAsync);
    }
  }

  [Theory]
  [InlineData(1, "start")]
  [InlineData(1, "run")]
  [InlineData(1, "status")]
  [InlineData(0, "stop")]
  [InlineData(2, "start", "other")]
  [InlineData(2, "status", "ssh")]
  [InlineData(2, "service")]
  [InlineData(0, "configure")]
  [InlineData(2, "configure", "ssh")]
  public async Task Nothing_enabled_and_nothing_running(int exitCode, params string[] args) {
    if (OperatingSystem.IsLinux()) {
      await InHomeAsync(async (home, ct) =>
        Assert.Equal(exitCode, (await PfwTunnelAsync(home, ct, args).ConfigureAwait(false)).ExitCode));
    }
  }

  [SupportedOSPlatform("linux")]
  private static async Task BackgroundAsync(string home, CancellationToken ct) {
    // Reading the output to its end also proves that the background process does not keep the pipes.
    var started = await PfwTunnelAsync(home, ct, "start", "ssh").ConfigureAwait(false);
    Assert.True(started.ExitCode == 0, started.Error);
    var socket = SocketPath(home);
    Assert.Contains($"export SSH_AUTH_SOCK=\"{socket}\"", started.Output, StringComparison.Ordinal);

    var status = await PfwTunnelAsync(home, ct, "status").ConfigureAwait(false);
    Assert.Equal(0, status.ExitCode);
    Assert.Contains(socket, status.Output, StringComparison.Ordinal);
    await AssertEchoAsync(socket, ct).ConfigureAwait(false);

    Assert.Equal(0, (await PfwTunnelAsync(home, ct, "start", "ssh").ConfigureAwait(false)).ExitCode);
    Assert.Equal(1, (await PfwTunnelAsync(home, ct, "start", "gpg").ConfigureAwait(false)).ExitCode);
    Assert.Equal(0, (await PfwTunnelAsync(home, ct, "stop", "gpg").ConfigureAwait(false)).ExitCode);
    await AssertEchoAsync(socket, ct).ConfigureAwait(false);

    Assert.Equal(0, (await PfwTunnelAsync(home, ct, "stop", "ssh").ConfigureAwait(false)).ExitCode);
    Assert.Equal(1, (await PfwTunnelAsync(home, ct, "status").ConfigureAwait(false)).ExitCode);
    Assert.False(File.Exists(socket));
  }

  [SupportedOSPlatform("linux")]
  private static async Task OccupiedSocketAsync(string home, CancellationToken ct) {
    var socket = SocketPath(home);
    Directory.CreateDirectory(Path.GetDirectoryName(socket)!);
    using var other = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    other.Bind(new UnixDomainSocketEndPoint(socket));
    other.Listen(4);
    var started = await PfwTunnelAsync(home, ct, "start", "ssh").ConfigureAwait(false);
    Assert.Equal(1, started.ExitCode);
    Assert.Contains("PFW507", started.Error, StringComparison.Ordinal);
    Assert.True(File.Exists(socket));
  }

  [SupportedOSPlatform("linux")]
  private static async Task SecondTunnelAsync(string home, CancellationToken ct) {
    Assert.Equal(0, (await PfwTunnelAsync(home, ct, "start", "ssh").ConfigureAwait(false)).ExitCode);
    var before = await PfwTunnelAsync(home, ct, "status").ConfigureAwait(false);
    var second = await PfwTunnelAsync(home, ct, "run", "ssh").ConfigureAwait(false);
    Assert.Equal(1, second.ExitCode);
    Assert.Contains("PFW507", second.Error, StringComparison.Ordinal);
    Assert.Equal(before, await PfwTunnelAsync(home, ct, "status").ConfigureAwait(false));
  }

  [SupportedOSPlatform("linux")]
  private static async Task ConfigureAsync(string home, CancellationToken ct) {
    Assert.Equal(0, (await PfwTunnelAsync(home, ct, "enable", "ssh").ConfigureAwait(false)).ExitCode);
    var stopped = await PfwTunnelAsync(home, ct, "configure").ConfigureAwait(false);
    Assert.Equal(0, stopped.ExitCode);
    Assert.Contains("gpg: disabled", stopped.Output, StringComparison.Ordinal);
    Assert.Contains("ssh: enabled", stopped.Output, StringComparison.Ordinal);
    Assert.Contains("Start it with: pfw tunnel start", stopped.Output, StringComparison.Ordinal);
    Assert.False(Directory.Exists(Path.Combine(home, ".config", "systemd")));

    Assert.Equal(0, (await PfwTunnelAsync(home, ct, "start").ConfigureAwait(false)).ExitCode);
    var running = await PfwTunnelAsync(home, ct, "configure").ConfigureAwait(false);
    Assert.Equal(0, running.ExitCode);
    Assert.Contains("Restart the tunnel to apply it", running.Output, StringComparison.Ordinal);
  }

  [SupportedOSPlatform("linux")]
  private static async Task DoctorAsync(string home, CancellationToken ct) {
    Assert.Equal([(ModuleCheckState.Info, "tunnel")], await ChecksAsync(home, ct).ConfigureAwait(false));

    Assert.Equal(0, (await PfwTunnelAsync(home, ct, "enable", "ssh").ConfigureAwait(false)).ExitCode);
    Assert.Equal([(ModuleCheckState.Info, "tunnel"), (ModuleCheckState.Info, "ssh")],
      await ChecksAsync(home, ct).ConfigureAwait(false));

    Assert.Equal(0, (await PfwTunnelAsync(home, ct, "start").ConfigureAwait(false)).ExitCode);
    Assert.Equal([(ModuleCheckState.Ok, "tunnel"), (ModuleCheckState.Warn, "ssh")],
      await ChecksAsync(home, ct).ConfigureAwait(false));

    var unit = TunnelService.UnitPath(home);
    Directory.CreateDirectory(Path.GetDirectoryName(unit)!);
    await File.WriteAllTextAsync(unit, TunnelService.FormatUnit("/opt/other/pfw"), ct).ConfigureAwait(false);
    Assert.Contains((ModuleCheckState.Warn, "service"), await ChecksAsync(home, ct).ConfigureAwait(false));
    await File.WriteAllTextAsync(unit, TunnelService.FormatUnit(Path.Combine(home, "pfw")), ct).ConfigureAwait(false);
    Assert.Contains((ModuleCheckState.Ok, "service"), await ChecksAsync(home, ct).ConfigureAwait(false));
  }

  [SupportedOSPlatform("linux")]
  private static async Task<(ModuleCheckState State, string Title)[]> ChecksAsync(string home, CancellationToken ct) {
    var result = await PfwTunnelAsync(home, ct, "--pfw-doctor").ConfigureAwait(false);
    Assert.True(result.ExitCode == 0, result.Error);
    return JsonSerializer.Deserialize(result.Output, ContractsJsonContext.Default.ModuleDoctorReport)!.Checks
      .Select(static check => (check.State, check.Title)).ToArray();
  }

  [SupportedOSPlatform("linux")]
  private static async Task AssertEchoAsync(string path, CancellationToken ct) {
    using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    await client.ConnectAsync(new UnixDomainSocketEndPoint(path), ct).ConfigureAwait(false);
    var stream = new NetworkStream(client, false);
    await using var scope = stream.ConfigureAwait(false);
    await stream.WriteAsync("ping"u8.ToArray(), ct).ConfigureAwait(false);
    var answer = new byte[4];
    await stream.ReadExactlyAsync(answer, ct).ConfigureAwait(false);
    Assert.Equal("ping"u8.ToArray(), answer);
  }

  private static string SocketPath(string home)
    => Path.Combine(home, "run", "pfw", "S.ssh-agent");

  [SupportedOSPlatform("linux")]
  private static async Task InHomeAsync(Func<string, CancellationToken, Task> test) {
    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    deadline.CancelAfter(TimeSpan.FromSeconds(40));
    var home = Directory.CreateTempSubdirectory("pfw-home-").FullName;
    try {
      var core = Path.Combine(home, "pfw");
      await File.WriteAllTextAsync(core, CORE + "\n", deadline.Token).ConfigureAwait(false);
      File.SetUnixFileMode(core, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
      try { await test(home, deadline.Token).ConfigureAwait(false); }
      finally { await PfwTunnelAsync(home, CancellationToken.None, "stop").ConfigureAwait(false); }
    }
    finally { Directory.Delete(home, true); }
  }

  private static async Task<Result> PfwTunnelAsync(string home, CancellationToken ct, params string[] args) {
    var tunnel = Path.Combine(AppContext.BaseDirectory, "pfw-tunnel");
    using var process = Process.Start(new ProcessStartInfo(tunnel, args) {
      UseShellExecute = false,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
      Environment = {
        ["HOME"] = home,
        ["XDG_RUNTIME_DIR"] = Path.Combine(home, "run"),
        ["SSH_AUTH_SOCK"] = "/tmp/other-agent",
        ["PFW_CORE_PATH"] = Path.Combine(home, "pfw"),
        ["PFW_TEST_TUNNEL"] = tunnel
      }
    })!;
    var output = process.StandardOutput.ReadToEndAsync(ct);
    var error = process.StandardError.ReadToEndAsync(ct);
    await process.WaitForExitAsync(ct).ConfigureAwait(false);
    return new Result(process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
  }

  private sealed record Result(int ExitCode, string Output, string Error);
}
