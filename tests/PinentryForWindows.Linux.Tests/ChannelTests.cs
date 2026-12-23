// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.Versioning;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Contracts.Protocols;
using PinentryForWindows.Linux.Channel;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Linux.Tests;

public sealed class ChannelTests : IDisposable {
  private readonly FakeModuleRoot _root = new();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public void Dispose()
    => _root.Dispose();

  [Theory]
  [InlineData("")]
  [InlineData("not a protocol")]
  [InlineData(KnownProtocols.PINENTRY)]
  public void Malformed_or_reserved_protocols_are_not_channels(string protocol) {
    if (!OperatingSystem.IsLinux()) {
      return;
    }

    Assert.Null(ChannelRunner.Resolve(protocol, Catalog()));
  }

  [Fact]
  public void Protocol_must_be_declared_by_a_tunnel_client_module() {
    if (!OperatingSystem.IsLinux()) {
      return;
    }

    AssertNotDeclared();
    _root.Install(FakeModuleRoot.Manifest("fake", ModuleCapabilities.TUNNEL_HOST));
    AssertNotDeclared();
  }

  [Fact]
  public void Declared_protocol_resolves_to_its_module() {
    if (!OperatingSystem.IsLinux()) {
      return;
    }

    _root.Install(FakeModuleRoot.Manifest("fake", ModuleCapabilities.TUNNEL_CLIENT));

    Assert.Equal("fake", ChannelRunner.Resolve(FakeModuleRoot.PROTOCOL, Catalog())?.Name);
  }

  [Fact]
  public async Task Broker_bytes_reach_stdout() {
    await using var input = new IdleStream();
    await using var output = new MemoryStream();
    await using var channel = new DuplexStream("hello"u8.ToArray());

    await ChannelPump.RunAsync(input, output, channel, Ct);

    Assert.Equal("hello"u8.ToArray(), output.ToArray());
  }

  [Fact]
  public async Task Stdin_bytes_reach_the_broker() {
    await using var input = new MemoryStream("ping"u8.ToArray());
    await using var output = new MemoryStream();
    await using var channel = new DuplexStream([], true);

    await ChannelPump.RunAsync(input, output, channel, Ct);

    Assert.Equal("ping"u8.ToArray(), channel.Written);
  }

  [Fact]
  public async Task Broker_closing_before_any_byte_is_pfw304() {
    await using var input = new IdleStream();
    await using var output = new MemoryStream();
    await using var channel = new DuplexStream([]);

    await ErrorAssert.ThrowsAsync(ErrorCode.BrokerClosedConnection,
      () => ChannelPump.RunAsync(input, output, channel, Ct));
  }

  [Fact]
  public async Task Broker_failing_mid_channel_is_pfw305() {
    await using var input = new IdleStream();
    await using var output = new MemoryStream();
    await using var channel = new FailingStream();

    await ErrorAssert.ThrowsAsync(ErrorCode.ConnectionLost, () => ChannelPump.RunAsync(input, output, channel, Ct));
  }

  private ModuleCatalog Catalog()
    => new(new ModuleRoots(_root.Root, null));

  [SupportedOSPlatform("linux")]
  private void AssertNotDeclared()
    => ErrorAssert.Throws(ErrorCode.ModuleNotFound, () => ChannelRunner.Resolve(FakeModuleRoot.PROTOCOL, Catalog()));

  /// <summary>Stdin that never ends, like a client that keeps the channel open.</summary>
  private sealed class IdleStream : Stream {
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();

    public override long Position {
      get => throw new NotSupportedException();
      set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) {
      await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
      return 0;
    }

    public override int Read(byte[] buffer, int offset, int count)
      => throw new NotSupportedException();

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin)
      => throw new NotSupportedException();

    public override void SetLength(long value)
      => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
      => throw new NotSupportedException();
  }

  /// <summary>A broker channel whose transport fails while the channel is open.</summary>
  private sealed class FailingStream : Stream {
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();

    public override long Position {
      get => throw new NotSupportedException();
      set => throw new NotSupportedException();
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
      => ValueTask.FromException<int>(new IOException("transport failed"));

    public override int Read(byte[] buffer, int offset, int count)
      => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
      => throw new NotSupportedException();

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin)
      => throw new NotSupportedException();

    public override void SetLength(long value)
      => throw new NotSupportedException();
  }

  /// <summary>A broker channel that answers with fixed bytes and records what it receives.</summary>
  private sealed class DuplexStream(byte[] answer, bool holdOpen = false) : Stream {
    private readonly MemoryStream _answer = new(answer);
    private readonly MemoryStream _written = new();

    public byte[] Written => _written.ToArray();
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();

    public override long Position {
      get => throw new NotSupportedException();
      set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) {
      var read = await _answer.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
      if (read == 0 && holdOpen) {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
      }

      return read;
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
      => _written.WriteAsync(buffer, cancellationToken);

    public override int Read(byte[] buffer, int offset, int count)
      => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
      => throw new NotSupportedException();

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin)
      => throw new NotSupportedException();

    public override void SetLength(long value)
      => throw new NotSupportedException();

    protected override void Dispose(bool disposing) {
      if (disposing) {
        _answer.Dispose();
        _written.Dispose();
      }

      base.Dispose(disposing);
    }
  }
}
