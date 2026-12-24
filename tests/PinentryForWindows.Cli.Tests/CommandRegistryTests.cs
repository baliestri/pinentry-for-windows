// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using Spectre.Console;

namespace PinentryForWindows.Cli.Tests;

public sealed class CommandRegistryTests {
  private readonly static ProductInfo _product = new("pfw", "Native GnuPG pinentry", "3.1.0", "abc1234", "2026-12-18");

  [Fact]
  public async Task Dispatches_to_the_named_command_with_the_remaining_arguments() {
    var command = new RecordingCommand("client", CommandGroup.Platform, 7);
    var registry = new CommandRegistry(_product, new StringWriter(), new StringWriter()).Add(command);

    var exit = await registry.RunAsync(["client", "list", "--yes"], TestContext.Current.CancellationToken);

    Assert.Equal(7, exit);
    Assert.NotNull(command.Received);
    Assert.Equal(["list", "--yes"], command.Received);
  }

  [Fact]
  public async Task Unknown_command_reports_pfw101_without_repeating_it_and_exits_2() {
    var error = new StringWriter();
    var registry = new CommandRegistry(_product, new StringWriter(), error)
      .Add(new RecordingCommand("doctor", CommandGroup.Core, 0));

    var exit = await registry.RunAsync(["s3cr3t-typo"], TestContext.Current.CancellationToken);

    Assert.Equal(2, exit);
    Assert.Contains("error PFW101", error.ToString(), StringComparison.Ordinal);
    Assert.DoesNotContain("s3cr3t-typo", error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task Version_prints_the_header_line() {
    var output = new StringWriter();
    var registry = new CommandRegistry(_product, output, new StringWriter());

    Assert.Equal(0, await registry.RunAsync(["-V"], TestContext.Current.CancellationToken));
    Assert.Equal("Pinentry for Windows v3.1.0 (abc1234 2026-12-18, zlib/libpng License)",
      output.ToString().Trim());
  }

  [Fact]
  public async Task Version_keeps_a_long_development_version_on_one_line() {
    var output = new StringWriter();
    var product = new ProductInfo("pfw", "Native GnuPG pinentry", "12.34.56+789.gabcdef0123", "abcdef0123",
      "2026-12-18");
    var registry = new CommandRegistry(product, output, new StringWriter());

    Assert.Equal(0, await registry.RunAsync(["--version"], TestContext.Current.CancellationToken));
    Assert.Equal(
      "Pinentry for Windows v12.34.56+789.gabcdef0123 (abcdef0123 2026-12-18, zlib/libpng License)",
      output.ToString().Trim());
  }

  [Fact]
  public async Task Help_lists_commands_grouped_core_before_platform() {
    var output = new StringWriter();
    var registry = new CommandRegistry(_product, output, new StringWriter())
      .Add(new RecordingCommand("broker", CommandGroup.Platform, 0))
      .Add(new RecordingCommand("doctor", CommandGroup.Core, 0));

    Assert.Equal(0, await registry.RunAsync(["--help"], TestContext.Current.CancellationToken));
    var text = output.ToString();
    Assert.True(text.IndexOf("doctor", StringComparison.Ordinal) < text.IndexOf("broker", StringComparison.Ordinal));
    Assert.Contains("summary of broker", text, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("help", "client")]
  [InlineData("client", "--help")]
  [InlineData("client", "-h")]
  public async Task Command_help_is_written_by_the_command(string first, string second) {
    var command = new RecordingCommand("client", CommandGroup.Platform, 0);
    var registry = new CommandRegistry(_product, new StringWriter(), new StringWriter()).Add(command);

    Assert.Equal(0, await registry.RunAsync([first, second], TestContext.Current.CancellationToken));
    Assert.True(command.HelpWritten);
    Assert.Null(command.Received);
  }

  [Fact]
  public void Duplicate_names_are_a_programming_error()
    => Assert.Throws<InvalidOperationException>(() => new CommandRegistry(_product)
      .Add(new RecordingCommand("doctor", CommandGroup.Core, 0))
      .Add(new RecordingCommand("doctor", CommandGroup.Platform, 0)));

  [Fact]
  public async Task No_color_is_a_global_option_and_never_reaches_the_command() {
    var command = new RecordingCommand("doctor", CommandGroup.Core, 0);
    var registry = new CommandRegistry(_product, new StringWriter(), new StringWriter()).Add(command);

    await registry.RunAsync(["--no-color", "doctor", "--fix"], TestContext.Current.CancellationToken);

    Assert.NotNull(command.Received);
    Assert.Equal(["--fix"], command.Received);
  }

  private sealed class RecordingCommand(string name, CommandGroup group, int exitCode) : ICliCommand {
    public string[]? Received { get; private set; }
    public bool HelpWritten { get; private set; }
    public string Name => name;
    public string Summary => "summary of " + name;
    public CommandGroup Group => group;

    public void WriteHelp(IAnsiConsole console)
      => HelpWritten = true;

    public Task<int> RunAsync(string[] args, CancellationToken ct) {
      Received = args;
      return Task.FromResult(exitCode);
    }
  }
}
