// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Contracts.Modules;

/// <summary>One check of a module. <see cref="Code" /> is a PFW code number, shown only when pfw knows it.</summary>
public sealed record ModuleDoctorItem(ModuleCheckState State, string Title, string? Detail = null, int? Code = null);
