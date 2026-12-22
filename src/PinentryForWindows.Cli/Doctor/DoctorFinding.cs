// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Cli.Doctor;

/// <summary>One line of the doctor report; a finding with <see cref="FixAsync" /> can be repaired by --fix.</summary>
public sealed record DoctorFinding(
  string Section,
  string Name,
  DoctorSeverity Severity,
  string Details,
  string? FixDescription = null,
  Func<CancellationToken, Task>? FixAsync = null,
  ErrorCode? Code = null
);
