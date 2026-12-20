// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using PinentryForWindows.Contracts;
using PinentryForWindows.Contracts.Modules;

// Linked into the test projects as Shared/FakeModuleRoot.cs; like ErrorAssert it keeps the namespace of tests/Shared.
// ReSharper disable once CheckNamespace
namespace PinentryForWindows.Tests.Shared;

/// <summary>A disposable module root under artifacts/tests with copies of the stand-in module pfw-fake.</summary>
internal sealed class FakeModuleRoot : IDisposable {
  public const string PROTOCOL = "pfw-fake/1";

  public FakeModuleRoot() {
    var repository = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    Root = Path.Combine(repository, "artifacts", "tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(Root);
  }

  public string Root { get; }

  public static string Executable => ModuleName.ExecutableFor("fake", OperatingSystem.IsWindows());

  public void Dispose() {
    try { Directory.Delete(Root, true); }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
      /* A module killed by a test may hold its executable for a moment; artifacts/ is disposable. */
    }
  }

  public static ModuleManifest Manifest(string name = "fake", params string[] capabilities)
    => new(name, "1.0.0", ContractVersion.CURRENT, "Stand-in module for tests", Executable, [PROTOCOL],
      capabilities.Length == 0
        ? [
          ModuleCapabilities.CLI, ModuleCapabilities.DOCTOR, ModuleCapabilities.TUNNEL_HOST,
          ModuleCapabilities.TUNNEL_CLIENT
        ]
        : capabilities);

  public string Install(ModuleManifest manifest, string? directoryName = null, string? mode = null)
    => InstallInto(Root, manifest, directoryName, mode);

  /// <summary>Copies pfw-fake into <paramref name="root" />/&lt;name&gt; with the given module.json and mode.</summary>
  [SuppressMessage("ReSharper", "MemberCanBePrivate.Global",
    Justification = "Process tests install into a modules root inside their own temporary data directory.")]
  public static string InstallInto(string root, ModuleManifest manifest, string? directoryName = null,
    string? mode = null) {
    var directory = Path.Combine(root, directoryName ?? manifest.Name);
    Directory.CreateDirectory(directory);
    foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "fake-module")))
      File.Copy(file, Path.Combine(directory, Path.GetFileName(file)), true);

    File.WriteAllText(Path.Combine(directory, "module.json"),
      JsonSerializer.Serialize(manifest, ContractsJsonContext.Default.ModuleManifest));
    if (mode is not null) {
      File.WriteAllText(Path.Combine(directory, "fake-mode.txt"), mode);
    }

    return directory;
  }

  [SuppressMessage("ReSharper", "UnusedMember.Global",
    Justification = "Dispatch tests read what pfw passed to the module from the file pfw-fake records.")]
  public static string Received(string directory)
    => File.ReadAllText(Path.Combine(directory, "received.txt"));
}
