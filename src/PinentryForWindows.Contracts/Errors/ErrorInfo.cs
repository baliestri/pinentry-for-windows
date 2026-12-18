// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Contracts.Errors;

/// <summary>
///   Fixed text of one error. A retired code keeps its entry so its number is never reused, but nothing raises it.
/// </summary>
public sealed record ErrorInfo(string Title, string Cause, string Fix, ErrorOwner Owner, bool Retired = false);
