// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Module.Tunnel.Windows;

/// <summary>
///   A turn at the SSH agent pipe, shared by every session of the user through a named mutex, because each session
///   runs in a process of its own. A mutex belongs to the thread that took it, so a dedicated one holds it.
/// </summary>
internal sealed class AgentTurn : IAsyncDisposable {
  private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
  private readonly ManualResetEventSlim _release = new();

  private AgentTurn() { }

  /// <summary>Ends the turn. The next one starts after the gap, which has passed when this completes.</summary>
  public async ValueTask DisposeAsync() {
    _release.Set();
    await _ended.Task.ConfigureAwait(false);
    _release.Dispose();
  }

  public static async Task<AgentTurn> TakeAsync(string name, TimeSpan gap, CancellationToken ct) {
    var turn = new AgentTurn();
    var taken = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    new Thread(() => turn.Hold(name, gap, taken, ct)) { IsBackground = true, Name = "ssh-agent turn" }.Start();
    await taken.Task.ConfigureAwait(false);
    return turn;
  }

  private void Hold(string name, TimeSpan gap, TaskCompletionSource taken, CancellationToken ct) {
    try {
      using var mutex = new Mutex(false, name);
      try {
        if (WaitHandle.WaitAny([mutex, ct.WaitHandle]) != 0) {
          taken.SetCanceled(ct);
          return;
        }
      }
      catch (AbandonedMutexException) {
        // The process that had the turn was stopped, without leaving the gap.
        Thread.Sleep(gap);
      }

      try {
        taken.SetResult();
        _release.Wait(CancellationToken.None);
        Thread.Sleep(gap);
      }
      finally { mutex.ReleaseMutex(); }
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                    WaitHandleCannotBeOpenedException or ObjectDisposedException) {
      taken.TrySetException(error);
    }
    finally { _ended.SetResult(); }
  }
}
