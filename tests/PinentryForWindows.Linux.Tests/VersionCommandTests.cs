// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Linux.Commands;

namespace PinentryForWindows.Linux.Tests;

public sealed class VersionCommandTests {
  [Fact]
  public async Task Version_prints_relay_version_and_license_on_stdout() {
    if (!OperatingSystem.IsLinux()) {
      return;
    }

    var (exitCode, stdout, stderr) = await RunRelayAsync("--version");
    Assert.Equal(0, exitCode);
    Assert.Matches(
      @"\APinentry for Windows v\d+\.\d+\.\d+(\+\d+\.g[0-9a-f]+|-dev)? \([0-9a-f]+ (\d{4}-\d{2}-\d{2}|unknown), zlib/libpng License\)\n\z",
      stdout);
    Assert.Empty(stderr);
  }

  [Fact]
  public async Task Help_shows_product_name_version_license_and_subcommands() {
    if (!OperatingSystem.IsLinux()) {
      return;
    }

    var (exitCode, stdout, stderr) = await RunRelayAsync("--help");
    Assert.Equal(0, exitCode);
    Assert.Contains("Pinentry for Windows v", stdout);
    Assert.Contains("zlib/libpng License", stdout);
    Assert.Contains("doctor", stdout);
    Assert.Contains("configure", stdout);
    Assert.Contains("--no-color", stdout);
    Assert.Empty(stderr);
  }

  [Fact]
  public async Task No_color_flag_is_accepted_with_version() {
    if (!OperatingSystem.IsLinux()) {
      return;
    }

    var (exitCode, stdout, stderr) = await RunRelayAsync("--no-color", "--version");
    Assert.Equal(0, exitCode);
    Assert.Contains("Pinentry for Windows v", stdout);
    Assert.DoesNotContain("\x1b", stdout, StringComparison.Ordinal);
    Assert.Empty(stderr);
  }

  [Fact]
  public async Task Registry_lists_every_command_and_rejects_unknown_ones_without_echoing_them() {
    if (!OperatingSystem.IsLinux()) {
      return;
    }

    var product = new ProductInfo("pfw", "tagline", "3.0.0", "abc1234", "2026-12-18");
    var output = new StringWriter();
    Assert.Equal(0, await AppCommands.CreateRegistry(product, output, new StringWriter())
      .RunAsync(["--help"], TestContext.Current.CancellationToken));
    var help = output.ToString();
    var listed = help.Split('\n').Select(static line => line.Trim().Split(' ')[0]).ToList();
    Assert.All(["doctor", "configure", "module", "identity"],
      name => Assert.Contains(name, listed, StringComparer.Ordinal));
    Assert.DoesNotContain("agent", listed, StringComparer.Ordinal);
    Assert.InRange(listed.IndexOf("configure"), 0, listed.IndexOf("identity"));

    var error = new StringWriter();
    Assert.Equal(2, await AppCommands.CreateRegistry(product, new StringWriter(), error)
      .RunAsync(["sensitive-cli-argument"], TestContext.Current.CancellationToken));
    Assert.Contains("error PFW101: ", error.ToString(), StringComparison.Ordinal);
    Assert.Contains("fix: pfw --help", error.ToString(), StringComparison.Ordinal);
    Assert.DoesNotContain("sensitive-cli-argument", error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task Agent_command_of_pfw_relay_2_is_an_unknown_command() {
    if (!OperatingSystem.IsLinux()) {
      return;
    }

    var (exitCode, stdout, stderr) = await RunRelayAsync("agent", "start");
    Assert.Equal(2, exitCode);
    Assert.Empty(stdout);
    Assert.Contains("error PFW101: ", stderr, StringComparison.Ordinal);
  }

  private static async Task<(int ExitCode, string StdOut, string StdErr)> RunRelayAsync(params string[] args) {
    var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Name ??
                        throw new InvalidOperationException("Test build configuration could not be determined.");
    var executable = Path.Combine(root, "src", "PinentryForWindows.Linux", "bin", configuration,
      "net10.0", "pfw");
    var start = new ProcessStartInfo(executable) {
      UseShellExecute = false,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
      Environment = {
        ["GITHUB_ACTIONS"] = "true",
        // A pfw started here must never read the GnuPG home of whoever runs the tests.
        ["GNUPGHOME"] = Path.Combine(Path.GetTempPath(), "pfw-no-gnupg")
      }
    };
    foreach (var arg in args) start.ArgumentList.Add(arg);

    using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start relay.");
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var stdout = process.StandardOutput.ReadToEndAsync(deadline.Token);
    var stderr = process.StandardError.ReadToEndAsync(deadline.Token);
    await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
    return (process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
  }
}
