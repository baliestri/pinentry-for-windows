// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Security.Cryptography.X509Certificates;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security.WinTrust;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Windows.Modules;

/// <summary>
///   Accepts a module only with a valid embedded Authenticode signature, checked without online revocation so that
///   offline installs work, and, when this pfw.exe is signed, only from the same publisher (the simple name of the
///   signing certificate, as the release workflow checks it).
/// </summary>
internal sealed class AuthenticodeVerifier(string? referenceExecutable) : IExecutableVerifier {
  public void Verify(string executablePath) {
    var signer = SignerName(executablePath) ??
                 throw new CodedException(ErrorCode.ModuleVerificationFailed,
                   "the module has no valid Windows signature");
    if (referenceExecutable is null) {
      return;
    }

    var (status, expected) = Inspect(referenceExecutable);
    // Only a pfw.exe without any signature (a development build) skips the publisher check; a signature that is
    // present but cannot be verified fails closed.
    if (status == HRESULT.TRUST_E_NOSIGNATURE.Value &&
        File.Exists(referenceExecutable)) {
      return;
    }

    if (status != 0 ||
        expected is null) {
      throw new CodedException(ErrorCode.ModuleVerificationFailed, "the signature of pfw could not be verified");
    }

    if (!string.Equals(signer, expected, StringComparison.Ordinal)) {
      throw new CodedException(ErrorCode.ModuleVerificationFailed,
        "the module is signed by another publisher than pfw");
    }
  }

  /// <summary>The simple name of the signing certificate, or null without a valid embedded signature.</summary>
  internal static string? SignerName(string path) {
    var (status, signer) = Inspect(path);
    return status == 0 ? signer : null;
  }

  /// <summary>
  ///   The WinVerifyTrust status of the embedded signature and, when it is valid, the simple name of the signing
  ///   certificate.
  /// </summary>
  internal static unsafe (int Status, string? Signer) Inspect(string path) {
    fixed (char* file = path) {
      var fileInfo = new WINTRUST_FILE_INFO {
        cbStruct = (uint)sizeof(WINTRUST_FILE_INFO),
        pcwszFilePath = file
      };
      var data = new WINTRUST_DATA {
        cbStruct = (uint)sizeof(WINTRUST_DATA),
        dwUIChoice = WINTRUST_DATA_UICHOICE.WTD_UI_NONE,
        fdwRevocationChecks = WINTRUST_DATA_REVOCATION_CHECKS.WTD_REVOKE_NONE,
        dwUnionChoice = WINTRUST_DATA_UNION_CHOICE.WTD_CHOICE_FILE,
        dwStateAction = WINTRUST_DATA_STATE_ACTION.WTD_STATEACTION_VERIFY,
        // Chain building uses only the certificates in the file and the local cache: no network, even offline.
        dwProvFlags = WINTRUST_DATA_PROVIDER_FLAGS.WTD_CACHE_ONLY_URL_RETRIEVAL
      };
      data.Anonymous.pFile = &fileInfo;
      var action = PInvoke.WINTRUST_ACTION_GENERIC_VERIFY_V2;
      var status = PInvoke.WinVerifyTrust(default, &action, &data);
      try {
        if (status != 0) {
          return (status, null);
        }

        // The first signer, as WTHelperGetProvSignerFromChain(provider, 0, false, 0) would return it.
        var provider = PInvoke.WTHelperProvDataFromStateData(data.hWVTStateData);
        if (provider is null ||
            provider->csSigners == 0 ||
            provider->pasSigners is null) {
          return (status, null);
        }

        var signer = provider->pasSigners;
        if (signer->csCertChain == 0 ||
            signer->pasCertChain is null ||
            signer->pasCertChain[0].pCert is null) {
          return (status, null);
        }

        using var certificate = new X509Certificate2((nint)signer->pasCertChain[0].pCert);
        return (status, certificate.GetNameInfo(X509NameType.SimpleName, false));
      }
      finally {
        data.dwStateAction = WINTRUST_DATA_STATE_ACTION.WTD_STATEACTION_CLOSE;
        _ = PInvoke.WinVerifyTrust(default, &action, &data);
      }
    }
  }
}
