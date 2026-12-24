// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Module.Tunnel.Config;

namespace PinentryForWindows.Module.Tunnel.Tests;

public sealed class PipeNameTests {
  [Theory]
  [InlineData("openssh-ssh-agent", "openssh-ssh-agent")]
  [InlineData(@"\\.\pipe\openssh-ssh-agent", "openssh-ssh-agent")]
  [InlineData(@"\\.\PIPE\my agent", "my agent")]
  public void Local_pipe_names_are_accepted(string value, string expected) {
    Assert.True(PipeName.TryNormalize(value, out var name));
    Assert.Equal(expected, name);
  }

  [Theory]
  [InlineData("")]
  [InlineData(@"\\.\pipe\")]
  [InlineData(@"\\server\pipe\openssh-ssh-agent")]
  [InlineData("//server/pipe/openssh-ssh-agent")]
  [InlineData("name\" --other")]
  public void Remote_or_malformed_pipes_are_refused(string value)
    => Assert.False(PipeName.TryNormalize(value, out var _));
}
