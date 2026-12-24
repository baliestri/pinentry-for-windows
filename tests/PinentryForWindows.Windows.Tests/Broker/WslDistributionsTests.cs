// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text;
using PinentryForWindows.Windows.Broker;

namespace PinentryForWindows.Windows.Tests.Broker;

public sealed class WslDistributionsTests {
  [Fact]
  public void Parses_the_utf16_output_of_wsl_list_quiet() {
    var output = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("Ubuntu\r\ndocker-desktop\r\n\r\n"))
      .ToArray();
    Assert.Equal(["Ubuntu", "docker-desktop"], WslDistributions.Parse(output));
  }

  [Fact]
  public void Ignores_null_padding_and_blank_lines()
    => Assert.Equal(["Debian"], WslDistributions.Parse(Encoding.Unicode.GetBytes("\0Debian\r\n \r\n\0")));

  [Fact]
  public void Empty_output_means_no_distributions()
    => Assert.Empty(WslDistributions.Parse([]));
}
