// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using PinentryForWindows.Contracts;
using PinentryForWindows.Contracts.Modules;

// Stand-in module for the tests. Its behavior comes from fake-mode.txt next to the executable, so every test prepares
// its own copy without changing the environment of the test process.
var directory = AppContext.BaseDirectory;
var modePath = Path.Combine(directory, "fake-mode.txt");
var mode = File.Exists(modePath) ? (await File.ReadAllTextAsync(modePath).ConfigureAwait(false)).Trim() : "normal";

return args switch {
  ["--pfw-doctor"] => await DoctorAsync(mode).ConfigureAwait(false),
  ["--pfw-session", var protocol, var origin] => await SessionAsync(mode, protocol, origin).ConfigureAwait(false),
  ["--linger"] => await LingerAsync().ConfigureAwait(false),
  var _ => await RecordAsync(directory, args).ConfigureAwait(false)
};

// CLI mode: records what pfw passed and exits with the number after "exit=", if any.
static async Task<int> RecordAsync(string directory, string[] args) {
  var received = new StringBuilder();
  received.Append("args=").AppendJoin('\u001f', args).Append('\n');
  foreach (var name in new[] {
             ModuleEnvironment.CORE_PATH, ModuleEnvironment.CONTRACT_VERSION, ModuleEnvironment.COLOR
           })
    received.Append(name).Append('=').Append(Environment.GetEnvironmentVariable(name)).Append('\n');

  await File.WriteAllTextAsync(Path.Combine(directory, "received.txt"), received.ToString()).ConfigureAwait(false);
  var exit = args.FirstOrDefault(static arg => arg.StartsWith("exit=", StringComparison.Ordinal));
  return exit is null ? 0 : int.Parse(exit["exit=".Length..], CultureInfo.InvariantCulture);
}

static async Task<int> DoctorAsync(string mode) {
  var output = Console.OpenStandardOutput();
  await using (output.ConfigureAwait(false)) {
    switch (mode) {
      case "doctor-invalid":
        await output.WriteAsync("not a report"u8.ToArray()).ConfigureAwait(false);
        break;
      case "doctor-hang":
        await Task.Delay(Timeout.InfiniteTimeSpan).ConfigureAwait(false);
        break;
      default:
        var report = new ModuleDoctorReport(ContractVersion.CURRENT, [
          new ModuleDoctorItem(ModuleCheckState.Ok, "fake target", "enabled"),
          new ModuleDoctorItem(ModuleCheckState.Warn, "fake agent", "not reachable", 503)
        ]);
        await JsonSerializer.SerializeAsync(output, report, ContractsJsonContext.Default.ModuleDoctorReport)
          .ConfigureAwait(false);
        break;
    }
  }

  return 0;
}

// The process that session-orphan leaves behind: it holds the inherited stdout for a while, then ends by itself.
static async Task<int> LingerAsync() {
  await Task.Delay(TimeSpan.FromSeconds(12)).ConfigureAwait(false);
  return 0;
}

// Session mode: greets with the protocol and origin it received, then echoes stdin until it ends.
static async Task<int> SessionAsync(string mode, string protocol, string origin) {
  var input = Console.OpenStandardInput();
  var output = Console.OpenStandardOutput();
  if (string.Equals(mode, "session-orphan", StringComparison.Ordinal)) {
    using var orphan = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--linger"]) {
      UseShellExecute = false
    });
  }

  await output.WriteAsync(Encoding.UTF8.GetBytes($"fake {protocol} {origin}\n")).ConfigureAwait(false);
  await output.FlushAsync().ConfigureAwait(false);
  await input.CopyToAsync(output).ConfigureAwait(false);
  await output.FlushAsync().ConfigureAwait(false);
  if (string.Equals(mode, "session-hang", StringComparison.Ordinal)) {
    await Task.Delay(Timeout.InfiniteTimeSpan).ConfigureAwait(false);
  }

  return string.Equals(mode, "session-fail", StringComparison.Ordinal) ? 1 : 0;
}
