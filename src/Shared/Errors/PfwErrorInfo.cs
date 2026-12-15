// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Errors;

/// <summary>Fixed text of one error: what happened, why it usually happens and what to do about it.</summary>
internal sealed record PfwErrorInfo(string Title, string Cause, string Fix);
