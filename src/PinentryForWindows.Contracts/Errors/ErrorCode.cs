// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Contracts.Errors;

/// <summary>
///   Public error codes, shown as <c>PFW201</c> and documented in <c>wiki/errors.md</c>. A published value never
///   changes meaning and is never reused. Retired values stay in the enum and the catalog; see ErrorInfo.Retired.
/// </summary>
public enum ErrorCode {
  // 1xx: command line
  UnknownCommand = 101,
  InvalidOption = 102,
  InvalidValue = 103,
  UnsupportedPlatform = 104,
  ExecutablePathUnavailable = 105,
  OpenSslUnavailable = 106,

  // 2xx: certificates and pairing
  BrokerNotPinned = 201,
  BrokerMismatch = 202,
  RelayCertificateExpired = 203,
  PinnedBrokerExpired = 204,
  BrokerCertificateExpired = 205,
  RelayIdentityMissing = 206,
  RelayIdentityExists = 207,
  RelayPermissionsTooBroad = 208,
  CertificateUnreadable = 209,
  CertificateNotValid = 210,
  AnotherBrokerPinned = 211,
  ClientAlreadyPaired = 212,
  ClientNotPaired = 213,
  InvalidOrigin = 214,
  BrokerIdentityMissing = 215,
  BrokerIdentityDamaged = 216,
  ClientNotFound = 217,
  ClientSelectorAmbiguous = 218,

  // 3xx: connection between WSL and Windows
  BrokerUnreachable = 301,
  VsockUnavailable = 302,
  TlsHandshakeFailed = 303,
  BrokerClosedConnection = 304,
  ConnectionLost = 305,

  // 4xx: broker
  HyperVServiceNotRegistered = 401,
  BrokerStartFailed = 402,
  BrokerListenFailed = 403,
  ClientRejectedNotPaired = 404,
  ClientRejectedNoAgentAccess = 405,
  BrokerSessionFailed = 406,
  AutostartEntryInvalid = 407,
  ClientRejectedNoSshAccess = 408,
  ClientRejectedNoGrant = 409,

  // 5xx: GnuPG, gpg-agent and ssh-agent
  GpgConfNotFound = 501,
  GpgConfFailed = 502,
  AgentSocketUnavailable = 503,
  AgentSocketInvalid = 504,
  AgentForwardingDisabled = 505,
  SocketPathInvalid = 506,
  SocketInUse = 507,
  AgentRelayStartFailed = 508,
  SshAgentUnavailable = 509,
  SshForwardingDisabled = 510,
  SshAgentPipeUntrusted = 511,

  // 6xx: prompt and cache
  WindowsSecurityFailed = 601,
  PromptHelperFailed = 602,
  PassphraseTooLong = 603,
  HelloCacheUnavailable = 604,

  // 7xx: modules
  ModuleManifestInvalid = 701,
  ModuleContractIncompatible = 702,
  ModuleNotFound = 703,
  ModuleDownloadFailed = 704,
  ModuleVerificationFailed = 705,
  ModuleExternallyManaged = 706,
  ModuleTimedOut = 707,

  // 9xx: general
  Unexpected = 900,
  FileAccessFailed = 901
}
