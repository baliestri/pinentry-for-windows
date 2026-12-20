// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using PinentryForWindows.Contracts;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Contracts.Protocols;

namespace PinentryForWindows.Cli.Modules;

/// <summary>
///   Finds installed modules as <c>&lt;root&gt;/&lt;name&gt;/module.json</c>, first in the external root and then
///   in the managed one; the first directory with a name wins. Never searches PATH and never runs a module.
/// </summary>
public sealed class ModuleCatalog(ModuleRoots roots) {
  [SuppressMessage("ReSharper", "MemberCanBePrivate.Global",
    Justification = "The installer writes and the release source looks up module.json under this name.")]
  public const string MANIFEST_FILE = "module.json";

  [SuppressMessage("ReSharper", "UnusedMember.Global",
    Justification = "The installer and pfw module remove need the managed and external roots of this catalog.")]
  public ModuleRoots Roots => roots;

  /// <summary>Null when no root has this module. Throws PFW701 or PFW702 for a module that exists but cannot run.</summary>
  public InstalledModule? Find(string name) {
    if (!ModuleName.IsValid(name)) {
      return null;
    }

    foreach (var (root, external) in SearchOrder()) {
      var directory = Path.Combine(root, name);
      if (Directory.Exists(directory)) {
        return Load(directory, name, external);
      }
    }

    return null;
  }

  public IReadOnlyList<ModuleListing> List() {
    var seen = new HashSet<string>(StringComparer.Ordinal);
    var listings = new List<ModuleListing>();
    foreach (var (root, external) in SearchOrder()) {
      string[] directories;
      try { directories = Directory.Exists(root) ? Directory.EnumerateDirectories(root).ToArray() : []; }
      catch (Exception error) when (error is IOException or UnauthorizedAccessException) { continue; }

      foreach (var directory in directories) {
        var name = Path.GetFileName(directory);
        if (!ModuleName.IsValid(name) ||
            !seen.Add(name)) {
          continue;
        }

        try { listings.Add(new ModuleListing(name, directory, external, Load(directory, name, external), null)); }
        catch (CodedException error) { listings.Add(new ModuleListing(name, directory, external, null, error.Code)); }
      }
    }

    return listings.OrderBy(static listing => listing.Name, StringComparer.Ordinal).ToArray();
  }

  public InstalledModule? FindByProtocol(string protocol, string capability)
    => List().Select(static listing => listing.Module).OfType<InstalledModule>()
      .FirstOrDefault(module => module.Manifest.Has(capability) && module.Manifest.Declares(protocol));

  public IReadOnlyList<string> Protocols(string capability)
    => List().Select(static listing => listing.Module).OfType<InstalledModule>()
      .Where(module => module.Manifest.Has(capability))
      .SelectMany(static module => module.Manifest.Protocols)
      .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

  [SuppressMessage("ReSharper", "MemberCanBePrivate.Global",
    Justification = "The installer loads a freshly committed module directory through the same validation.")]
  public static InstalledModule Load(string directory, string name, bool external) {
    ModuleManifest? manifest;
    try {
      using var stream = File.OpenRead(Path.Combine(directory, MANIFEST_FILE));
      manifest = JsonSerializer.Deserialize(stream, ContractsJsonContext.Default.ModuleManifest);
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) {
      throw new CodedException(ErrorCode.ModuleManifestInvalid, "module.json is missing or is not valid JSON", error);
    }

    if (manifest is null) {
      throw new CodedException(ErrorCode.ModuleManifestInvalid, "module.json is empty");
    }

    Validate(manifest, name);
    var module = new InstalledModule(manifest, directory, external);
    if (!File.Exists(module.ExecutablePath)) {
      throw new CodedException(ErrorCode.ModuleManifestInvalid, "the executable named in module.json is missing");
    }

    return module;
  }

  [SuppressMessage("ReSharper", "MemberCanBePrivate.Global",
    Justification = "Part of the catalog contract: the same rules apply to a manifest before it is installed.")]
  [SuppressMessage("ReSharper", "ParameterOnlyUsedForPreconditionCheck.Global",
    Justification = "Validation is the whole purpose of this method; the name is the directory it must match.")]
  public static void Validate(ModuleManifest manifest, string name) {
    if (!string.Equals(manifest.Name, name, StringComparison.Ordinal)) {
      throw new CodedException(ErrorCode.ModuleManifestInvalid, "the name in module.json does not match its directory");
    }

    if (!ModuleName.IsExecutableName(manifest.Executable)) {
      throw new CodedException(ErrorCode.ModuleManifestInvalid,
        "the executable in module.json must be a file name in the module directory");
    }

    if (manifest.Protocols.Any(static protocol => !KnownProtocols.IsWellFormed(protocol) ||
                                                  string.Equals(protocol, KnownProtocols.PINENTRY,
                                                    StringComparison.Ordinal))) {
      throw new CodedException(ErrorCode.ModuleManifestInvalid,
        "module.json declares a malformed or reserved protocol");
    }

    if (!ContractVersion.IsSupported(manifest.ContractVersion)) {
      throw new CodedException(ErrorCode.ModuleContractIncompatible, ContractDetail(manifest.ContractVersion));
    }
  }

  [SuppressMessage("ReSharper", "MemberCanBePrivate.Global",
    Justification = "The installer explains a release with an unsupported contract with the same text.")]
  public static string ContractDetail(int version)
    => version < ContractVersion.MINIMUM
      ? "the module is older than this pfw supports; update the module"
      : "the module needs a newer pfw; update pfw";

  private IEnumerable<(string Root, bool External)> SearchOrder() {
    if (roots.External is { } external) {
      yield return (external, true);
    }

    yield return (roots.Managed, false);
  }
}
