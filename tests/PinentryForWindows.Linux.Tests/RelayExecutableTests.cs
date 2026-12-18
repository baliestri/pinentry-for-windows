// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.Versioning;
using PinentryForWindows.Linux.Relay;

namespace PinentryForWindows.Linux.Tests;

public sealed class RelayExecutableTests {
  [Fact]
  public void Wrapper_is_preferred_over_the_process_and_a_profile_link_over_the_wrapper() {
    if (OperatingSystem.IsLinux()) {
      RunAssertions();
    }
  }

  [SupportedOSPlatform("linux")]
  private static void RunAssertions() {
    var root = Directory.CreateTempSubdirectory("pfw-executable-").FullName;
    try {
      const string PROCESS = "/nix/store/hash-pfw-relay/lib/pfw-relay/pfw-relay";
      var package = Directory.CreateDirectory(Path.Combine(root, "store", "bin")).FullName;
      var launcher = Path.Combine(package, "pfw-relay");
      File.WriteAllText(launcher, "wrapper");

      var other = Directory.CreateDirectory(Path.Combine(root, "other")).FullName;
      File.WriteAllText(Path.Combine(other, "pfw-relay"), "another release");
      var linkedFile = Directory.CreateDirectory(Path.Combine(root, "linked-file")).FullName;
      File.CreateSymbolicLink(Path.Combine(linkedFile, "pfw-relay"), launcher);
      var linkedDirectory = Path.Combine(root, "linked-directory");
      Directory.CreateSymbolicLink(linkedDirectory, package);

      // Without a wrapper, the process itself is what must be started.
      Assert.Equal(PROCESS, RelayExecutable.Resolve(null, linkedFile, PROCESS));
      Assert.Equal(PROCESS, RelayExecutable.Resolve("pfw-relay", linkedFile, PROCESS));
      Assert.Equal(PROCESS, RelayExecutable.Resolve(Path.Combine(root, "missing"), linkedFile, PROCESS));

      Assert.Equal(launcher, RelayExecutable.Resolve(launcher, null, PROCESS));
      Assert.Equal(launcher, RelayExecutable.Resolve(launcher, $"{other}:relative:{package}", PROCESS));
      Assert.Equal(Path.Combine(linkedFile, "pfw-relay"),
        RelayExecutable.Resolve(launcher, $"{other}:{package}:{linkedFile}", PROCESS));
      Assert.Equal(Path.Combine(linkedDirectory, "pfw-relay"),
        RelayExecutable.Resolve(launcher, linkedDirectory, PROCESS));
    }
    finally { Directory.Delete(root, true); }
  }
}
