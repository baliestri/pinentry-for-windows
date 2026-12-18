// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Errors;

/// <summary>Renders coded errors on stderr; stdout may be carrying the Assuan protocol.</summary>
internal static class PfwErrorReporter {
  public const string WIKI_URL = "https://github.com/baliestri/pinentry-for-windows/blob/main/wiki/errors.md";

  public static string CodeText(ErrorCode code)
    => ErrorCatalog.CodeText(code);

  [SuppressMessage("ReSharper", "MemberCanBePrivate.Global",
    Justification = "Reporter tests that call Format return when this type moves to the Cli project.")]
  public static string Format(ErrorCode code, string? detail = null, string? fix = null) {
    var info = ErrorCatalog.Get(code);
    var text = CodeText(code);
    return string.Join(Environment.NewLine,
      $"error {text}: {info.Title}",
      $"  why: {SingleLine(detail ?? info.Cause)}",
      $"  fix: {fix ?? info.Fix}",
      $"  help: {WIKI_URL}#{text.ToLowerInvariant()}",
      string.Empty);
  }

  [SuppressMessage("ReSharper", "MemberCanBePrivate.Global",
    Justification = "Reporter tests that call Classify return when this type moves to the Cli project.")]
  public static ErrorCode Classify(Exception error)
    => error switch {
      CodedException known => known.Code,
      var _ when OperatingSystem.IsLinux() && IsMissingOpenSsl(error) => ErrorCode.OpenSslUnavailable,
      IOException or UnauthorizedAccessException => ErrorCode.FileAccessFailed,
      var _ => ErrorCode.Unexpected
    };

  public static void Report(ErrorCode code, string? detail = null, string? fix = null) {
    try { Console.Error.Write(Format(code, detail, fix)); }
    catch (Exception error) when (error is IOException or ObjectDisposedException) {
      // Reporting must not replace the original failure.
    }
  }

  /// <summary>
  ///   Reports any failure. Pass <paramref name="includeDetail" /> only for commands the user ran: protocol sessions
  ///   write to logs owned by other programs and must stick to fixed text.
  /// </summary>
  public static void Report(Exception error, bool includeDetail) {
    var code = Classify(error);
    Report(code, code switch {
      ErrorCode.Unexpected => $"the program hit a condition it does not handle ({error.GetType().Name})",
      var _ when !includeDetail => null,
      var _ => error is CodedException known ? known.Detail : error.Message
    });
  }

  // Without libssl, .NET fails the first cryptographic call with one of these types, never a CryptographicException.
  // The relay raises its own platform errors as CodedException, so nothing else on Linux produces them.
  private static bool IsMissingOpenSsl(Exception error) {
    for (var current = error; current is not null; current = current.InnerException)
      if (current is PlatformNotSupportedException or DllNotFoundException) {
        return true;
      }

    return false;
  }

  private static string SingleLine(string text)
    => string.Concat(text.Select(static character => char.IsControl(character) ? ' ' : character));
}
