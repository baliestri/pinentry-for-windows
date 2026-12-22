// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Http.Headers;
using PinentryForWindows.Cli.Commands;

namespace PinentryForWindows.Cli.Modules;

/// <summary>The HTTP client of <c>pfw module</c>: bounded redirects and timeouts, a product user agent.</summary>
public static class ModuleHttp {
  public static HttpClient Create(ProductInfo product) {
    var http = new HttpClient(new SocketsHttpHandler {
      AllowAutoRedirect = true,
      MaxAutomaticRedirections = 5,
      ConnectTimeout = TimeSpan.FromSeconds(15)
    }, true) { Timeout = TimeSpan.FromMinutes(5) };
    http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("pfw", product.Version));
    return http;
  }
}
