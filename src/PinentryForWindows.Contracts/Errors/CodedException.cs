// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Contracts.Errors;

/// <summary>
///   A failure with a documented code. <paramref name="detail" /> may name a path and is only shown by commands the
///   user ran; it must never carry passphrases, key descriptions, grips, certificates or unrecognized arguments.
/// </summary>
public sealed class CodedException(ErrorCode code, string? detail = null, Exception? innerException = null)
  : Exception($"{ErrorCatalog.CodeText(code)}: {ErrorCatalog.Get(code).Title}", innerException) {
  public ErrorCode Code { get; } = code;
  public string? Detail { get; } = detail;
}
