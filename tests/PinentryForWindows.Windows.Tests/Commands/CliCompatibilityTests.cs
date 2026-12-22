// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Win32;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Tests.Shared;
using PinentryForWindows.Windows.Broker;
using PinentryForWindows.Windows.Cache;
using PinentryForWindows.Windows.Commands;

namespace PinentryForWindows.Windows.Tests.Commands;

public sealed class CliCompatibilityTests {
  private const string GRIP = "0123456789ABCDEF0123456789ABCDEF01234567";

  [Fact]
  public async Task Doctor_reports_current_capabilities_without_creating_a_cache_credential() {
    var directory = TestDirectory();
    try {
      var result = await RunAsync(directory, "doctor");
      Assert.Equal(0, result.ExitCode);
      Assert.Contains("ENVIRONMENT", result.StdOut);
      Assert.DoesNotContain("PasswordVault", result.StdOut);
      Assert.False(File.Exists(Path.Combine(directory, "cache", "hello.cred")));
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Legacy_check_flag_is_rejected() {
    var directory = TestDirectory();
    try {
      var result = await RunAsync(directory, "--check");
      Assert.Equal(2, result.ExitCode);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Cache_clear_without_argument_uses_the_current_data_directory() {
    var directory = TestDirectory();
    try {
      var result = await RunAsync(directory, "cache", "clear");
      Assert.Equal(0, result.ExitCode);
      Assert.Contains("cache", result.StdOut, StringComparison.OrdinalIgnoreCase);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Unknown_command_explains_available_cli_commands() {
    var directory = TestDirectory();
    try {
      const string SENSITIVE_ARGUMENT = "sensitive-cli-argument";
      var result = await RunAsync(directory, SENSITIVE_ARGUMENT);
      Assert.NotEqual(0, result.ExitCode);
      Assert.Contains("Usage:", result.StdErr);
      Assert.DoesNotContain(SENSITIVE_ARGUMENT, result.StdErr);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Theory]
  [InlineData("PFW101", "sensitive-cli-argument")]
  [InlineData("PFW101", "broker", "sensitive-cli-argument")]
  [InlineData("PFW102", "configure", "--sensitive-cli-argument")]
  [InlineData("PFW102", "doctor", "--sensitive-cli-argument")]
  [InlineData("PFW103", "cache", "clear", "sensitive-cli-argument")]
  public async Task Usage_errors_exit_with_2_and_a_code_without_echoing_arguments(string code, params string[] args) {
    var directory = TestDirectory();
    try {
      var result = await RunAsync(directory, args);
      Assert.Equal(2, result.ExitCode);
      Assert.Contains($"error {code}: ", result.StdErr, StringComparison.Ordinal);
      Assert.Contains("errors.md#" + code.ToLowerInvariant(), result.StdErr, StringComparison.Ordinal);
      Assert.DoesNotContain("sensitive-cli-argument", result.StdErr + result.StdOut, StringComparison.Ordinal);
      Assert.Empty(result.StdOut);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Broker_start_releases_captured_output_while_the_broker_keeps_running() {
    using (var registration = Registry.LocalMachine.OpenSubKey(
             @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Virtualization\GuestCommunicationServices\" +
             HyperVEndpoint.ServiceId)) {
      Assert.SkipWhen(registration is null, "The broker only runs where the Hyper-V service is registered.");
    }

    var directory = TestDirectory();
    try {
      // Without paired clients the broker never listens, so this does not compete with an installed one.
      Assert.Equal(0, (await RunAsync(directory, "broker", "init")).ExitCode);
      var started = await RunAsync(directory, "broker", "start"); // Reads to the end of both pipes.
      try {
        Assert.Equal(0, started.ExitCode);
        Assert.Contains("Broker started", started.StdOut, StringComparison.Ordinal);
        Assert.Equal(0, (await RunAsync(directory, "broker", "status")).ExitCode);
      }
      finally { await RunAsync(directory, "broker", "stop"); }
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Version_prints_product_version_and_license_on_stdout() {
    var directory = TestDirectory();
    try {
      var result = await RunAsync(directory, "--version");
      Assert.Equal(0, result.ExitCode);
      Assert.Matches(
        @"\APinentry for Windows v\d+\.\d+\.\d+(\+\d+\.g[0-9a-f]+|-dev)? \([0-9a-f]+ (\d{4}-\d{2}-\d{2}|unknown), zlib/libpng License\)\r?\n\z",
        result.StdOut);
      Assert.Empty(result.StdErr);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Help_shows_product_name_version_license_and_subcommands() {
    var directory = TestDirectory();
    try {
      var result = await RunAsync(directory, "--help");
      Assert.Equal(0, result.ExitCode);
      Assert.Contains("Pinentry for Windows", result.StdOut);
      Assert.Contains("zlib/libpng License", result.StdOut);
      Assert.Contains("doctor", result.StdOut);
      Assert.Contains("configure", result.StdOut);
      Assert.Contains("--version", result.StdOut);
      Assert.Contains("--no-color", result.StdOut);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Registry_lists_core_commands_before_platform_commands() {
    var output = new StringWriter();
    var registry = AppCommands.CreateRegistry(new ProductInfo("pfw", "tagline", "3.0.0", "abc1234", "2026-12-18"),
      output, new StringWriter());

    Assert.Equal(0, await registry.RunAsync(["--help"], TestContext.Current.CancellationToken));
    Assert.Equal(new[] { "doctor", "configure", "module", "cache", "broker", "client" },
      registry.Commands.Select(static command => command.Name), StringComparer.Ordinal);
    var help = output.ToString();
    Assert.StartsWith("Pinentry for Windows v3.0.0 (abc1234 2026-12-18, zlib/libpng License)", help,
      StringComparison.Ordinal);
    var listed = help.Split('\n').Select(static line => line.Trim().Split(' ')[0]).ToList();
    Assert.InRange(listed.IndexOf("configure"), 0, listed.IndexOf("cache"));
  }

  [Fact]
  public async Task No_color_flag_is_accepted_on_any_command_without_ansi_escape_codes() {
    var directory = TestDirectory();
    try {
      var version = await RunAsync(directory, "--no-color", "--version");
      Assert.Equal(0, version.ExitCode);
      Assert.DoesNotContain("\x1b", version.StdOut, StringComparison.Ordinal);

      var doctor = await RunAsync(directory, "doctor", "--no-color");
      Assert.Equal(0, doctor.ExitCode);
      Assert.Contains("ENVIRONMENT", doctor.StdOut);
      Assert.DoesNotContain("\x1b", doctor.StdOut, StringComparison.Ordinal);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Configure_print_only_prints_pinentry_program_line() {
    var directory = TestDirectory();
    try {
      var result = await RunAsync(directory, "configure", "--print-only");
      Assert.Equal(0, result.ExitCode);
      Assert.StartsWith("pinentry-program ", result.StdOut.Trim(), StringComparison.Ordinal);
      Assert.EndsWith("/pfw.exe", result.StdOut.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Cache_clear_specific_key_only_removes_the_local_windows_entry() {
    var directory = TestDirectory();
    try {
      var cache = new WindowsPrfCache(Path.Combine(directory, "cache"), new FakePrf());
      await cache.WriteAsync("windows", GRIP, "local"u8.ToArray(), CancellationToken.None);
      await cache.WriteAsync("wsl:archlinux", GRIP, "wsl"u8.ToArray(), CancellationToken.None);

      var result = await RunAsync(directory, "cache", "clear", "n/" + GRIP);
      Assert.Equal(0, result.ExitCode);
      Assert.Null(await cache.ReadAsync("windows", GRIP, CancellationToken.None));
      using var other = await cache.ReadAsync("wsl:archlinux", GRIP, CancellationToken.None);
      Assert.NotNull(other);
      Assert.True(other.Expose().SequenceEqual("wsl"u8));
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Installed_module_runs_as_a_pfw_command() {
    var directory = TestDirectory();
    try {
      var module = FakeModuleRoot.InstallInto(Path.Combine(directory, "modules"), FakeModuleRoot.Manifest());

      var result = await RunAsync(directory, "fake", "--no-color", "exit=4");

      Assert.Equal(4, result.ExitCode);
      var received = FakeModuleRoot.Received(module);
      Assert.Contains("args=exit=4\n", received, StringComparison.Ordinal);
      Assert.Contains("PFW_COLOR=never\n", received, StringComparison.Ordinal);
      Assert.Contains("pfw.exe\n", received, StringComparison.OrdinalIgnoreCase);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Module_list_shows_modules_of_the_data_directory() {
    var directory = TestDirectory();
    try {
      FakeModuleRoot.InstallInto(Path.Combine(directory, "modules"), FakeModuleRoot.Manifest());

      var result = await RunAsync(directory, "module", "list", "--no-color");

      Assert.Equal(0, result.ExitCode);
      Assert.Contains("fake", result.StdOut, StringComparison.Ordinal);
      Assert.Contains("managed", result.StdOut, StringComparison.Ordinal);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Doctor_shows_the_report_of_an_installed_module() {
    var directory = TestDirectory();
    try {
      FakeModuleRoot.InstallInto(Path.Combine(directory, "modules"), FakeModuleRoot.Manifest());

      var result = await RunAsync(directory, "doctor", "--no-color");

      Assert.Contains("MODULES", result.StdOut, StringComparison.Ordinal);
      Assert.Contains("MODULE FAKE", result.StdOut, StringComparison.Ordinal);
      Assert.Contains("fake agent", result.StdOut, StringComparison.Ordinal);
      Assert.Contains("PFW503", result.StdOut, StringComparison.Ordinal);
    }
    finally { Directory.Delete(directory, true); }
  }

  private static string TestDirectory() {
    var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    var directory = Path.Combine(root, "artifacts", "tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    return directory;
  }

  private static async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(string directory,
    params string[] args) {
    var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Name ??
                        throw new InvalidOperationException("Test build configuration could not be determined.");
    var executable = Path.Combine(root, "src", "PinentryForWindows.Windows", "bin", configuration,
      "net10.0-windows10.0.26100.0", "pfw.exe");
    var start = new ProcessStartInfo(executable) {
      UseShellExecute = false,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
      Environment = {
        ["PFW_DATA_DIR"] = directory,
        ["GNUPGHOME"] = directory,
        ["GITHUB_ACTIONS"] = "true"
      }
    };
    foreach (var arg in args) start.ArgumentList.Add(arg);

    using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start pfw.");
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
    var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
    await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
    return (process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
  }

  private sealed class FakePrf : IPrfProvider {
    public bool IsAvailable => true;

    public ValueTask<byte[]> CreateCredentialAsync(CancellationToken ct)
      => ValueTask.FromResult(new byte[] { 1, 2, 3 });

    public ValueTask<byte[]> DeriveAsync(ReadOnlyMemory<byte> credentialId,
      ReadOnlyMemory<byte> salt, CancellationToken ct)
      => ValueTask.FromResult(HMACSHA256.HashData(credentialId.Span, salt.Span));

    public ValueTask DeleteCredentialAsync(ReadOnlyMemory<byte> credentialId, CancellationToken ct)
      => ValueTask.CompletedTask;
  }
}
