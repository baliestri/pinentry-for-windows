// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Contracts.Modules;

/// <summary>Variables pfw sets for every module it starts, and the read-only root packagers may set for pfw.</summary>
public static class ModuleEnvironment {
  /// <summary>Path a module uses to call pfw back, such as <c>pfw --channel</c>; on Nix it is the wrapper.</summary>
  public const string CORE_PATH = "PFW_CORE_PATH";

  /// <summary><see cref="ContractVersion.CURRENT" /> of the pfw that started the module.</summary>
  public const string CONTRACT_VERSION = "PFW_CONTRACT_VERSION";

  /// <summary><see cref="COLOR_NEVER" /> after --no-color or with NO_COLOR set; otherwise <see cref="COLOR_AUTO" />.</summary>
  public const string COLOR = "PFW_COLOR";

  /// <summary>Inherited unchanged: <c>1</c> enables fixed-text diagnostics on stderr.</summary>
  public const string VERBOSE = "PFW_VERBOSE";

  /// <summary>Read-only module root set by packagers; pfw lists its modules but never changes them.</summary>
  public const string MODULES_DIR = "PFW_MODULES_DIR";

  public const string COLOR_AUTO = "auto";
  public const string COLOR_NEVER = "never";
}
