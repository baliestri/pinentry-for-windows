// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Cli.Doctor;

/// <summary>A group of doctor findings. Checks are registered explicitly in a <see cref="DoctorRegistry" />.</summary>
public interface IDoctorCheck {
  /// <summary>What the status line shows while the check runs, such as "Checking modules...".</summary>
  string Status { get; }

  Task<IReadOnlyList<DoctorFinding>> RunAsync(CancellationToken ct);
}
