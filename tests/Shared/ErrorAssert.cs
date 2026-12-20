// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Tests.Shared;

internal static class ErrorAssert {
  public static void Throws(ErrorCode expected, Action action)
    => Assert.Equal(expected, Assert.Throws<CodedException>(action).Code);

  [SuppressMessage("ReSharper", "UnusedMember.Global",
    Justification = "Linked into every test project; the Linux and Windows tests use it, the Cli tests do not yet.")]
  public static async Task ThrowsAsync(ErrorCode expected, Func<Task> action)
    => Assert.Equal(expected, (await Assert.ThrowsAsync<CodedException>(action).ConfigureAwait(false)).Code);
}
