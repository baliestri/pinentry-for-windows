// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Windows.Diagnostics;

internal enum VerboseEvent {
  LocalSessionStarted,
  CommandStarted,
  BrokerStarted,
  BrokerWaitingForVm,
  BrokerListening,
  BrokerPeerAuthenticated,
  BrokerAgentSessionStarted,
  BrokerAgentSessionFinished,
  BrokerSshSessionStarted,
  BrokerSshSessionFinished,
  PromptQueued,
  HelperStarted,
  HelperFinished,
  HelperFailed,
  CacheUnavailable,
  CacheMiss,
  CacheHit,
  CacheInvalid,
  CacheStored,
  CacheLookupFailed,
  CacheStoreFailed
}
