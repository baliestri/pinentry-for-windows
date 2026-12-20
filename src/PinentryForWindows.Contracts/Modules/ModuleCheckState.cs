// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text.Json.Serialization;

namespace PinentryForWindows.Contracts.Modules;

/// <summary>State of a <see cref="ModuleDoctorItem" />, written in lowercase.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ModuleCheckState>))]
public enum ModuleCheckState {
  [JsonStringEnumMemberName("ok")]
  Ok,

  [JsonStringEnumMemberName("info")]
  Info,

  [JsonStringEnumMemberName("warn")]
  Warn,

  [JsonStringEnumMemberName("fail")]
  Fail
}
