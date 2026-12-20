// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Contracts.Modules;

/// <summary>What <c>pfw-&lt;module&gt; --pfw-doctor</c> writes on stdout. pfw renders it in a section of its own.</summary>
public sealed record ModuleDoctorReport(int ContractVersion, IReadOnlyList<ModuleDoctorItem> Checks);
