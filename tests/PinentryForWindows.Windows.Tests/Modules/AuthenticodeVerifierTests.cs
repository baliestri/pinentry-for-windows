// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Tests.Shared;
using PinentryForWindows.Windows.Modules;

namespace PinentryForWindows.Windows.Tests.Modules;

public sealed class AuthenticodeVerifierTests {
  // WinVerifyTrust statuses from WinError.h: the file has no signature; the signature does not match the file.
  private const int TRUST_E_NOSIGNATURE = unchecked((int)0x800B0100);
  private const int TRUST_E_BAD_DIGEST = unchecked((int)0x80096010);

  [Fact]
  public void Unsigned_module_is_refused() {
    using var root = new FakeModuleRoot();
    var executable = Path.Combine(root.Install(FakeModuleRoot.Manifest()), FakeModuleRoot.Executable);

    Assert.Null(AuthenticodeVerifier.SignerName(executable));
    ErrorAssert.Throws(ErrorCode.ModuleVerificationFailed, () => new AuthenticodeVerifier(null).Verify(executable));
  }

  [Fact]
  public void Missing_file_has_no_signer()
    => Assert.Null(AuthenticodeVerifier.SignerName(Path.Combine(AppContext.BaseDirectory, "missing.exe")));

  [Fact]
  public void Signed_runtime_file_has_a_signer_and_passes_without_a_signed_reference() {
    // The shared .NET runtime is Authenticode-signed; an unsigned reference (a development pfw) checks validity only.
    var signed = typeof(object).Assembly.Location;
    using var root = new FakeModuleRoot();
    var unsigned = Path.Combine(root.Install(FakeModuleRoot.Manifest()), FakeModuleRoot.Executable);

    Assert.False(string.IsNullOrEmpty(AuthenticodeVerifier.SignerName(signed)));
    Assert.Equal(TRUST_E_NOSIGNATURE, AuthenticodeVerifier.Inspect(unsigned).Status);
    new AuthenticodeVerifier(unsigned).Verify(signed);
    new AuthenticodeVerifier(signed).Verify(signed);
  }

  [Fact]
  public void Module_signed_by_another_publisher_than_a_signed_reference_is_refused() {
    // The runtime is signed by .NET and the xUnit assertions by the xUnit.net project.
    var reference = typeof(object).Assembly.Location;
    var other = typeof(Assert).Assembly.Location;

    Assert.NotEqual(AuthenticodeVerifier.SignerName(reference), AuthenticodeVerifier.SignerName(other),
      StringComparer.Ordinal);
    ErrorAssert.Throws(ErrorCode.ModuleVerificationFailed, () => new AuthenticodeVerifier(reference).Verify(other));
  }

  [Fact]
  public void Reference_with_a_signature_that_does_not_verify_refuses_every_module() {
    // A copy of the signed runtime with one byte changed in its body keeps the signature but no longer matches it.
    using var root = new FakeModuleRoot();
    var signed = typeof(object).Assembly.Location;
    var tampered = Path.Combine(root.Root, "tampered.dll");
    var bytes = File.ReadAllBytes(signed);
    bytes[bytes.Length / 2] ^= 0xFF;
    File.WriteAllBytes(tampered, bytes);

    Assert.Equal(TRUST_E_BAD_DIGEST, AuthenticodeVerifier.Inspect(tampered).Status);
    ErrorAssert.Throws(ErrorCode.ModuleVerificationFailed, () => new AuthenticodeVerifier(tampered).Verify(signed));
  }

  [Fact]
  public void Missing_reference_refuses_every_module()
    => ErrorAssert.Throws(ErrorCode.ModuleVerificationFailed,
      () => new AuthenticodeVerifier(Path.Combine(AppContext.BaseDirectory, "missing.exe"))
        .Verify(typeof(object).Assembly.Location));
}
