// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.IO.Pipes;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Core.Abstractions;
using PinentryForWindows.Windows.Diagnostics;

namespace PinentryForWindows.Windows.Ui;

internal sealed class UiCoordinator(Action<ErrorCode> reportError) : IPinentryUi {
  public ValueTask<PasswordPromptResult?> PromptAsync(PromptRequest request, CancellationToken ct) {
    VerboseLog.Write(VerboseEvent.PromptQueued);
    var task = Task.Run(() =>
    {
      using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
      if (request.TimeoutSeconds > 0) {
        deadline.CancelAfter(TimeSpan.FromSeconds(request.TimeoutSeconds));
      }

      var expiring = deadline.Token;
      try { return UiGate.Run(() => RunWorker(request, expiring), expiring); }
      catch (OperationCanceledException error) when (!ct.IsCancellationRequested &&
                                                     expiring.IsCancellationRequested) {
        throw new TimeoutException("Pinentry prompt timed out.", error);
      }
      catch (Exception error) when (error is not OperationCanceledException) {
        // The agent only receives an Assuan number, so the reason is reported here.
        reportError(error switch {
          CodedException known => known.Code,
          SecretTooLongException => ErrorCode.PassphraseTooLong,
          var _ => ErrorCode.PromptHelperFailed
        });
        throw;
      }
    }, ct);
    return new ValueTask<PasswordPromptResult?>(task);
  }

  public ValueTask<bool> ConfirmAsync(DialogRequest request, CancellationToken ct)
    => new(Task.Run(() => ShowDialog(request, ct), ct));

  public ValueTask MessageAsync(DialogRequest request, CancellationToken ct)
    => new(Task.Run(() => ShowDialog(request, ct), ct));

  private bool ShowDialog(DialogRequest request, CancellationToken ct) {
    try { return UiGate.Run(() => WindowsDialogService.Show(request, ct), ct); }
    catch (Exception error) when (error is not (OperationCanceledException or TimeoutException)) {
      reportError(ErrorCode.WindowsSecurityFailed);
      throw;
    }
  }

  private static PasswordPromptResult? RunWorker(PromptRequest request, CancellationToken ct) {
    AnonymousPipeServerStream toChild;
    AnonymousPipeServerStream fromChild;
    Process child;
    lock (ChildProcessGate.Sync) {
      toChild = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
      try {
        fromChild = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
      }
      catch {
        toChild.Dispose();
        throw;
      }

      try {
        child = StartHelper(toChild, fromChild);
      }
      catch {
        toChild.Dispose();
        fromChild.Dispose();
        throw;
      }
      finally {
        // Dispose would also drop these copies; doing it here keeps them inheritable only under the gate.
        toChild.DisposeLocalCopyOfClientHandle();
        fromChild.DisposeLocalCopyOfClientHandle();
      }
    }

    using var toChildOwner = toChild;
    using var fromChildOwner = fromChild;
    using var childOwner = child;
    VerboseLog.Write(VerboseEvent.HelperStarted);

    using var registration = ct.Register(() =>
    {
      try {
        if (!child.HasExited) {
          child.Kill(true);
        }
      }
      catch (InvalidOperationException) {
        /* Child has exited. */
      }
    });

    try {
      UiWire.WriteRequestAsync(toChild, request, ct).AsTask().GetAwaiter().GetResult();
      var result = UiWire.ReadResultAsync(fromChild, ct).AsTask().GetAwaiter().GetResult();
      child.WaitForExit(TimeSpan.FromSeconds(5));
      return result;
    }
    finally {
      if (!child.HasExited) {
        child.Kill(true);
      }

      child.WaitForExit();
      VerboseLog.Write(VerboseEvent.HelperFinished);
    }
  }

  private static Process StartHelper(AnonymousPipeServerStream toChild, AnonymousPipeServerStream fromChild) {
    var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Executable path unavailable.");
    var start = new ProcessStartInfo(executable) {
      UseShellExecute = false,
      CreateNoWindow = true,
      WorkingDirectory = Environment.CurrentDirectory
    };

    if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) {
      start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "pfw.dll"));
    }

    start.ArgumentList.Add("--ui-helper");
    start.ArgumentList.Add(toChild.GetClientHandleAsString());
    start.ArgumentList.Add(fromChild.GetClientHandleAsString());
    return Process.Start(start) ?? throw new InvalidOperationException("Could not start UI helper.");
  }
}
