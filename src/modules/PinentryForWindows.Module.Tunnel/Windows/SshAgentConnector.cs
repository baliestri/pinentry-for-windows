// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;
using Microsoft.Win32.SafeHandles;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Module.Tunnel.Config;

namespace PinentryForWindows.Module.Tunnel.Windows;

/// <summary>
///   Talks to the named pipe of the Windows SSH agent, served by gpg-agent or by OpenSSH.
/// </summary>
/// <remarks>
///   gpg-agent serves one client at a time. When another one connects at the moment it opens the pipe again,
///   ConnectNamedPipe returns ERROR_PIPE_CONNECTED, gpg-agent takes it for a failure and serves no SSH client until
///   it is restarted. Requests from every session therefore take turns, the pipe is free between them, and a busy
///   pipe is polled instead of waited on, because waiting connects exactly at that moment.
/// </remarks>
internal sealed class SshAgentConnector(string? explicitPipe = null, string? turnName = null) : IAsyncDisposable {
  internal const string DEFAULT_PIPE = "openssh-ssh-agent";
  private readonly static TimeSpan _missingTimeout = TimeSpan.FromSeconds(5);
  private readonly static TimeSpan _busyTimeout = TimeSpan.FromMinutes(1);

  // Measured with GnuPG 2.5.24: no gap breaks it within a few requests, 5 ms does not.
  private readonly static TimeSpan _gap = TimeSpan.FromMilliseconds(50);

  private Task _lastTurn = Task.CompletedTask;

  /// <summary>Waits for the gap after the last request, which the process must not leave out.</summary>
  public async ValueTask DisposeAsync()
    => await _lastTurn.ConfigureAwait(false);

  /// <summary>
  ///   Sends the messages over one connection and returns the answer to the last one; the others must succeed. Once
  ///   the agent has a message, cancellation no longer applies: leaving early would expose the next request to the
  ///   moment described above.
  /// </summary>
  public async Task<byte[]> ExchangeAsync(IReadOnlyList<byte[]> messages, CancellationToken ct) {
    var turn = await TakeTurnAsync(ct).ConfigureAwait(false);
    try {
      var pipe = await ConnectAsync(ct).ConfigureAwait(false);
      await using var pipeScope = pipe.ConfigureAwait(false);
      for (var i = 0; i < messages.Count - 1; i++)
        if (!SshAgentMessage.IsSuccess(await AskAsync(pipe, messages[i]).ConfigureAwait(false))) {
          throw new CodedException(ErrorCode.SshAgentUnavailable);
        }

      return await AskAsync(pipe, messages[^1]).ConfigureAwait(false);
    }
    finally {
      // The answer is already on its way to the client, which does not have to wait for the gap.
      _lastTurn = turn.DisposeAsync().AsTask();
    }
  }

  /// <summary>Looks the pipe up by name, without taking one of its connections.</summary>
  internal static bool PipeExists(string pipeName) {
    try {
      return Directory.EnumerateFiles(PipeName.LOCAL_PREFIX)
        .Any(path => string.Equals(path, PipeName.LOCAL_PREFIX + pipeName, StringComparison.OrdinalIgnoreCase));
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
      return false;
    }
  }

  // Any local process can create the pipe first, and its answers would be passed on as the agent's.
  internal static bool IsTrustedOwner(SecurityIdentifier? owner, SecurityIdentifier? currentUser)
    => owner is not null &&
       (owner == currentUser ||
        owner.IsWellKnown(WellKnownSidType.LocalSystemSid) ||
        owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));

  private async Task<AgentTurn> TakeTurnAsync(CancellationToken ct) {
    try { return await AgentTurn.TakeAsync(turnName ?? UserTurnName(), _gap, ct).ConfigureAwait(false); }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                    WaitHandleCannotBeOpenedException) {
      throw new CodedException(ErrorCode.SshAgentUnavailable, null, error);
    }
  }

  private static string UserTurnName() {
    using var user = WindowsIdentity.GetCurrent();
    return $@"Local\PinentryForWindows.SshAgent.{user.User}";
  }

  private static async Task<byte[]> AskAsync(NamedPipeClientStream pipe, byte[] message) {
    try {
      await SshAgentMessage.WriteAsync(pipe, message, CancellationToken.None).ConfigureAwait(false);
      return await SshAgentMessage.ReadAsync(pipe, CancellationToken.None).ConfigureAwait(false) ??
             throw new CodedException(ErrorCode.SshAgentUnavailable);
    }
    catch (Exception error) when (error is IOException or InvalidDataException) {
      throw new CodedException(ErrorCode.SshAgentUnavailable, null, error);
    }
  }

  private async Task<NamedPipeClientStream> ConnectAsync(CancellationToken ct) {
    var pipeName = explicitPipe ?? DEFAULT_PIPE;
    var launched = explicitPipe is not null;
    var started = TimeProvider.System.GetTimestamp();
    while (true) {
      var handle = TryOpen(pipeName, out var error);
      if (handle is not null) {
        return await VerifyAsync(handle).ConfigureAwait(false);
      }

      if (error == WIN32_ERROR.ERROR_FILE_NOT_FOUND &&
          !launched) {
        launched = true;
        await TryLaunchGpgAgentAsync(ct).ConfigureAwait(false);
        started = TimeProvider.System.GetTimestamp();
      }

      var timeout = error switch {
        WIN32_ERROR.ERROR_PIPE_BUSY => _busyTimeout,
        WIN32_ERROR.ERROR_FILE_NOT_FOUND => _missingTimeout,
        var _ => TimeSpan.Zero
      };
      if (TimeProvider.System.GetElapsedTime(started) >= timeout) {
        throw new CodedException(ErrorCode.SshAgentUnavailable, null, new Win32Exception((int)error));
      }

      await Task.Delay(_gap, ct).ConfigureAwait(false);
    }
  }

  // NamedPipeClientStream.Connect waits on a busy pipe, so the pipe is opened directly. The agent may identify the
  // user, but not act as them.
  private static SafePipeHandle? TryOpen(string pipeName, out WIN32_ERROR error) {
    var file = PInvoke.CreateFile(PipeName.LOCAL_PREFIX + pipeName,
      (uint)(GENERIC_ACCESS_RIGHTS.GENERIC_READ | GENERIC_ACCESS_RIGHTS.GENERIC_WRITE), FILE_SHARE_MODE.FILE_SHARE_NONE,
      null, FILE_CREATION_DISPOSITION.OPEN_EXISTING,
      FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OVERLAPPED | FILE_FLAGS_AND_ATTRIBUTES.SECURITY_SQOS_PRESENT |
      FILE_FLAGS_AND_ATTRIBUTES.SECURITY_IDENTIFICATION);
    error = (WIN32_ERROR)Marshal.GetLastPInvokeError();
    if (file.IsInvalid) {
      file.Dispose();
      return null;
    }

    var pipe = new SafePipeHandle(file.DangerousGetHandle(), true);
    file.SetHandleAsInvalid();
    return pipe;
  }

  private static async Task<NamedPipeClientStream> VerifyAsync(SafePipeHandle handle) {
    var pipe = new NamedPipeClientStream(PipeDirection.InOut, true, true, handle);
    try {
      using var user = WindowsIdentity.GetCurrent();
      var owner = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
      return IsTrustedOwner(owner, user.User)
        ? pipe
        : throw new CodedException(ErrorCode.SshAgentPipeUntrusted);
    }
    catch {
      await pipe.DisposeAsync().ConfigureAwait(false);
      throw;
    }
  }

  // The pipe may belong to the OpenSSH service, so a missing GnuPG is not the reason to report.
  private static async Task TryLaunchGpgAgentAsync(CancellationToken ct) {
    try { await GpgExtraSocketConnector.LaunchGpgAgentAsync(ct).ConfigureAwait(false); }
    catch (CodedException) { }
  }
}
