// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;

namespace PinentryForWindows.Cli.Tests;

public sealed class ProductInfoTests {
  [Theory]
  [InlineData("3.0.0", "v3.0.0")]
  [InlineData("3.0.0+5.gabc1234", "v3.0.0+5.gabc1234")]
  [InlineData("0.0.0-dev", "v0.0.0-dev")]
  public void Display_version_prefixes_v(string version, string expected)
    => Assert.Equal(expected, new ProductInfo("pfw", "t", version, "abc", "2026-12-18").DisplayVersion);

  [Fact]
  public void Reads_informational_version_and_commit_metadata_from_the_assembly() {
    var product = ProductInfo.FromAssembly(typeof(ProductInfo).Assembly, "pfw", "tagline");
    Assert.Equal("pfw", product.Executable);
    Assert.False(string.IsNullOrWhiteSpace(product.Version));
    Assert.False(string.IsNullOrWhiteSpace(product.CommitSha));
    Assert.False(string.IsNullOrWhiteSpace(product.CommitDate));
  }
}
