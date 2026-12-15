// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Errors;

namespace PinentryForWindows.Tests.Shared;

internal static class PfwAssert {
  public static void Throws(PfwErrorCode expected, Action action)
    => Assert.Equal(expected, Assert.Throws<PfwException>(action).Code);

  public static async Task ThrowsAsync(PfwErrorCode expected, Func<Task> action)
    => Assert.Equal(expected, (await Assert.ThrowsAsync<PfwException>(action).ConfigureAwait(false)).Code);
}
