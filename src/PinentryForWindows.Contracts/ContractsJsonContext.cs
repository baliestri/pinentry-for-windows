// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text.Json.Serialization;
using PinentryForWindows.Contracts.Modules;

namespace PinentryForWindows.Contracts;

/// <summary>
///   Source-generated serialization of every JSON contract, so Native AOT needs no reflection. Missing or null
///   required fields fail; unknown fields are skipped, which keeps additive changes compatible.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true,
  RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(ModuleManifest))]
[JsonSerializable(typeof(ModuleRelease))]
[JsonSerializable(typeof(ModuleDoctorReport))]
public sealed partial class ContractsJsonContext : JsonSerializerContext;
