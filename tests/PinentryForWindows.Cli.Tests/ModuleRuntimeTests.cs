// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.InteropServices;
using PinentryForWindows.Cli.Modules;

namespace PinentryForWindows.Cli.Tests;

public sealed class ModuleRuntimeTests {
  [Theory]
  [InlineData(true, false, Architecture.X64, "win-x64")]
  [InlineData(true, false, Architecture.Arm64, "win-arm64")]
  [InlineData(false, true, Architecture.X64, "linux-x64")]
  [InlineData(false, true, Architecture.Arm64, "linux-arm64")]
  [InlineData(false, false, Architecture.X64, null)]
  [InlineData(true, false, Architecture.X86, null)]
  [InlineData(false, true, Architecture.Arm, null)]
  public void Identifies_only_the_runtimes_modules_are_built_for(bool windows, bool linux, Architecture architecture,
    string? expected)
    => Assert.Equal(expected, ModuleRuntime.Identify(windows, linux, architecture));
}
