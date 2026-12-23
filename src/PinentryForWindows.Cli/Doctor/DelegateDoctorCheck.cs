// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Cli.Doctor;

/// <summary>A check written as a function, for platform checks that already collect their findings in a list.</summary>
public sealed class DelegateDoctorCheck(string status, Func<CancellationToken, Task<IReadOnlyList<DoctorFinding>>> run)
  : IDoctorCheck {
  public string Status => status;

  public Task<IReadOnlyList<DoctorFinding>> RunAsync(CancellationToken ct)
    => run(ct);
}
