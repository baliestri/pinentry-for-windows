// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Cli.Modules;

/// <summary>
///   Changes the managed root. A module is built in a staging directory inside the root and renamed into place, so a
///   reader sees a complete old or new module, never a partial one. One <c>pfw module</c> command at a time holds
///   <c>.lock</c>. Names starting with a dot are never modules.
/// </summary>
public sealed class ModuleStore(string root) {
  private const string LOCK_FILE = ".lock";
  private const string STAGING_PREFIX = ".staging-";
  private const string OLD_PREFIX = ".old-";

  public string Root => root;

  public IDisposable Lock() {
    Directory.CreateDirectory(root);
    try {
      return new FileStream(Path.Combine(root, LOCK_FILE), FileMode.OpenOrCreate, FileAccess.ReadWrite,
        FileShare.None);
    }
    catch (IOException error) {
      throw new CodedException(ErrorCode.FileAccessFailed, "another 'pfw module' command is changing the modules",
        error);
    }
  }

  public string CreateStaging() {
    var path = Path.Combine(root, STAGING_PREFIX + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(path);
    return path;
  }

  public string Commit(string name, string staging) {
    var target = Path.Combine(root, name);
    string? previous = null;
    try {
      if (Directory.Exists(target)) {
        previous = Path.Combine(root, OLD_PREFIX + Guid.NewGuid().ToString("N"));
        Directory.Move(target, previous);
      }

      try { Directory.Move(staging, target); }
      catch {
        if (previous is not null) {
          Directory.Move(previous, target);
        }

        throw;
      }
    }
    catch (IOException error) {
      throw new CodedException(ErrorCode.FileAccessFailed,
        "the module is in use; stop the broker or the running module and try again", error);
    }

    if (previous is not null) {
      DeleteQuietly(previous);
    }

    return target;
  }

  public void Remove(string name) {
    var previous = Path.Combine(root, OLD_PREFIX + Guid.NewGuid().ToString("N"));
    try { Directory.Move(Path.Combine(root, name), previous); }
    catch (IOException error) {
      throw new CodedException(ErrorCode.FileAccessFailed,
        "the module is in use; stop the broker or the running module and try again", error);
    }

    DeleteQuietly(previous);
  }

  /// <summary>Removes what an interrupted command, or a module that was running during a change, left behind.</summary>
  public void Sweep() {
    if (!Directory.Exists(root)) {
      return;
    }

    foreach (var directory in Directory.EnumerateDirectories(root).ToArray()) {
      var name = Path.GetFileName(directory);
      if (name.StartsWith(STAGING_PREFIX, StringComparison.Ordinal) ||
          name.StartsWith(OLD_PREFIX, StringComparison.Ordinal)) {
        DeleteQuietly(directory);
      }
    }
  }

  public static void DeleteQuietly(string directory) {
    try { Directory.Delete(directory, true); }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
      /* A running module keeps its executable open on Windows; the next change removes it. */
    }
  }
}
