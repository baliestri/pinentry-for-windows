// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Errors;

/// <summary>
///   A failure with a documented code. <paramref name="detail" /> may name a path and is only shown by commands the
///   user ran; it must never carry passphrases, key descriptions, grips, certificates or unrecognized arguments.
/// </summary>
internal sealed class PfwException(PfwErrorCode code, string? detail = null, Exception? innerException = null)
  : Exception($"{PfwErrorReporter.CodeText(code)}: {PfwErrorCatalog.Get(code).Title}", innerException) {
  public PfwErrorCode Code { get; } = code;
  public string? Detail { get; } = detail;
}
