// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Contracts.Modules;

/// <summary>What a module offers. A new capability is an additive change of the contract.</summary>
public static class ModuleCapabilities {
  /// <summary>Runs as <c>pfw &lt;module&gt; ...</c>.</summary>
  public const string CLI = "cli";

  /// <summary>Serves broker sessions on Windows: <c>pfw-&lt;module&gt; --pfw-session &lt;alpn&gt; &lt;origin&gt;</c>.</summary>
  public const string TUNNEL_HOST = "tunnel-host";

  /// <summary>Opens channels from Linux through <c>pfw --channel &lt;alpn&gt;</c>.</summary>
  public const string TUNNEL_CLIENT = "tunnel-client";

  /// <summary>Answers <c>pfw-&lt;module&gt; --pfw-doctor</c> with a <see cref="ModuleDoctorReport" />.</summary>
  public const string DOCTOR = "doctor";
}
