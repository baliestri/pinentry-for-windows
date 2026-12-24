// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Globalization;

namespace PinentryForWindows.Contracts.Errors;

/// <summary>Maps each code to its text. Every entry needs a matching section in <c>wiki/errors.md</c>.</summary>
public static class ErrorCatalog {
  private readonly static ErrorInfo _unexpected = new("unexpected error",
    "the program hit a condition it does not handle",
    "try again with PFW_VERBOSE=1; if it repeats, open an issue with this code and the exact command", ErrorOwner.Core);

  public static ErrorInfo Get(ErrorCode code)
    => ((int)code / 100) switch {
      1 => CommandLine(code),
      2 => Certificates(code),
      3 => Connection(code),
      4 => Broker(code),
      5 => GnuPg(code),
      6 => Prompt(code),
      7 => Modules(code),
      var _ => General(code)
    };

  public static string CodeText(ErrorCode code)
    => "PFW" + ((int)code).ToString(CultureInfo.InvariantCulture);

  private static ErrorInfo CommandLine(ErrorCode code)
    => code switch {
      ErrorCode.UnknownCommand => new ErrorInfo("unknown command",
        "the command or subcommand does not exist in this version",
        "run the same program with --help to list the available commands", ErrorOwner.Core),
      ErrorCode.InvalidOption => new ErrorInfo("invalid or incomplete arguments",
        "an option is unknown, has no value, or cannot be used here",
        "run '<command> --help' to see the accepted arguments", ErrorOwner.Core),
      ErrorCode.InvalidValue => new ErrorInfo("invalid value",
        "a value does not have the expected format",
        "run '<command> --help' to see the accepted format", ErrorOwner.Core),
      ErrorCode.UnsupportedPlatform => new ErrorInfo("this build of pfw does not run on this system",
        "the Linux build of pfw needs Linux under WSL2",
        "install the Windows build with Scoop or the release page, or run this one inside WSL2", ErrorOwner.Core),
      ErrorCode.ExecutablePathUnavailable => new ErrorInfo("the program could not determine its own path",
        "the operating system did not report a usable path for the running executable",
        "run the program from its installed location, using its full path", ErrorOwner.Core),
      ErrorCode.OpenSslUnavailable => new ErrorInfo("OpenSSL was not found in this distribution",
        "pfw uses the system libssl for its certificates and TLS, and none could be loaded",
        "install it: 'sudo dnf install openssl', 'sudo apt install openssl' or 'sudo pacman -S openssl'",
        ErrorOwner.Linux),
      var _ => _unexpected
    };

  private static ErrorInfo Certificates(ErrorCode code)
    => code switch {
      ErrorCode.BrokerNotPinned => new ErrorInfo("this relay does not trust the Windows broker yet",
        "no broker certificate is pinned in the relay directory",
        "pfw identity trust-broker <path to broker.cer>", ErrorOwner.Linux),
      ErrorCode.BrokerMismatch => new ErrorInfo("the broker is not the one this relay trusts",
        "the broker presented a different certificate, usually because it was renewed or reset on Windows",
        "if you renewed or reset it: pfw identity trust-broker <path to broker.cer> --replace", ErrorOwner.Linux),
      ErrorCode.RelayCertificateExpired => new ErrorInfo("the relay certificate has expired",
        "relay certificates are valid for one year",
        "in WSL: pfw identity renew; then on Windows: pfw client replace <client.cer> wsl:<distro>",
        ErrorOwner.Linux),
      ErrorCode.PinnedBrokerExpired => new ErrorInfo("the pinned broker certificate has expired",
        "broker certificates are valid for one year",
        "on Windows: pfw broker renew, stop and start; then in WSL: " +
        "pfw identity trust-broker <path to broker.cer> --replace", ErrorOwner.Linux),
      ErrorCode.BrokerCertificateExpired => new ErrorInfo("the broker certificate has expired",
        "broker certificates are valid for one year",
        "pfw broker renew, then pin the new broker.cer in each WSL distribution", ErrorOwner.Windows),
      ErrorCode.RelayIdentityMissing => new ErrorInfo("this relay has no identity yet",
        "the relay key and certificate were not found",
        "pfw identity init, then pair client.cer on Windows", ErrorOwner.Linux),
      ErrorCode.RelayIdentityExists => new ErrorInfo("this relay already has an identity",
        "creating another one would break the existing pairing",
        "keep using it, or replace it with: pfw identity renew", ErrorOwner.Linux),
      ErrorCode.RelayPermissionsTooBroad => new ErrorInfo("other users can access the relay private key",
        "client.pfx must be readable only by your Linux user",
        "pfw doctor --fix; keep the relay directory out of /mnt", ErrorOwner.Linux),
      ErrorCode.CertificateUnreadable => new ErrorInfo("a certificate could not be read",
        "the file is missing, inaccessible, or not a certificate",
        "check the path and make sure it points to the right client.cer or broker.cer", ErrorOwner.Core),
      ErrorCode.CertificateNotValid => new ErrorInfo("the certificate is outside its validity period",
        "it has expired, or the clock of one of the systems is wrong",
        "check the date on Windows and in WSL; if it has expired, renew it on the side that owns it",
        ErrorOwner.Core),
      ErrorCode.AnotherBrokerPinned => new ErrorInfo("this relay already trusts a different broker",
        "replacing a pinned broker must be explicit",
        "if the change is expected, run the same command with --replace", ErrorOwner.Linux),
      ErrorCode.ClientAlreadyPaired => new ErrorInfo("this client certificate is already paired",
        "the broker already accepts this client.cer",
        "nothing to do; to change its origin: pfw client remove <client.cer>, then approve it again",
        ErrorOwner.Windows),
      ErrorCode.ClientNotPaired => new ErrorInfo("this client certificate is not paired",
        "gpg-agent access can only be granted to a client that is already paired",
        "pfw client approve <client.cer> wsl:<distro>, then run this command again", ErrorOwner.Windows),
      ErrorCode.InvalidOrigin => new ErrorInfo("invalid client origin",
        "the origin must be 'wsl:' plus the distribution name: 5 to 80 letters, digits, '-', '_', '.' or ':'",
        "use the name shown by 'wsl --list', for example wsl:archlinux", ErrorOwner.Windows),
      ErrorCode.BrokerIdentityMissing => new ErrorInfo("the broker has no identity yet",
        "the broker key and certificate were not found",
        "pfw broker init", ErrorOwner.Windows),
      ErrorCode.BrokerIdentityDamaged => new ErrorInfo("the broker identity cannot be used",
        "its files are incomplete or damaged, or belong to another Windows user",
        "pfw broker reset, then pfw broker init; pair every WSL distribution again", ErrorOwner.Windows),
      ErrorCode.ClientNotFound => new ErrorInfo("no paired client matches",
        "no paired client has this origin or fingerprint",
        "list the paired clients with: pfw client list", ErrorOwner.Windows),
      ErrorCode.ClientSelectorAmbiguous => new ErrorInfo("more than one paired client matches",
        "the origin or fingerprint prefix selects several pairings",
        "use a longer fingerprint from: pfw client list", ErrorOwner.Windows),
      var _ => _unexpected
    };

  private static ErrorInfo Connection(ErrorCode code)
    => code switch {
      ErrorCode.BrokerUnreachable => new ErrorInfo("the Windows broker did not answer",
        "the broker is stopped, or it did not recognize this distribution within 15 seconds",
        "on Windows: pfw broker start, then pfw doctor", ErrorOwner.Linux),
      ErrorCode.VsockUnavailable => new ErrorInfo("this system cannot open a VM socket to Windows",
        "the distribution runs on WSL1, or its kernel has no AF_VSOCK support",
        "check with 'wsl --list --verbose'; convert it with 'wsl --set-version <distro> 2'", ErrorOwner.Linux),
      ErrorCode.TlsHandshakeFailed => new ErrorInfo("the secure connection could not be established",
        "the TLS handshake between the relay and the broker failed or timed out",
        "run pfw doctor on Windows and in WSL", ErrorOwner.Core),
      ErrorCode.BrokerClosedConnection => new ErrorInfo("the broker refused this connection",
        "this client is not paired, lacks gpg-agent or SSH access, or the Windows agent is unavailable",
        "run pfw doctor on Windows: it shows the reason recorded by the broker", ErrorOwner.Linux),
      ErrorCode.ConnectionLost => new ErrorInfo("the connection was lost during the session",
        "the broker, the relay or the calling program stopped before the session ended",
        "try again; if it repeats, run pfw doctor on Windows", ErrorOwner.Linux),
      var _ => _unexpected
    };

  private static ErrorInfo Broker(ErrorCode code)
    => code switch {
      ErrorCode.HyperVServiceNotRegistered => new ErrorInfo("the Hyper-V socket service is not registered",
        "Windows needs a one-time registration before WSL can reach the broker",
        "run 'pfw configure --bridge' and execute the command it prints in an elevated Command Prompt",
        ErrorOwner.Windows),
      ErrorCode.BrokerStartFailed => new ErrorInfo("the broker could not be started",
        "the background process could not be created or exited right away",
        "run 'pfw broker run' to see the error in this terminal", ErrorOwner.Windows),
      ErrorCode.BrokerListenFailed => new ErrorInfo("the broker could not listen for WSL connections",
        "another broker is already listening, or the WSL virtual machine is restarting",
        "pfw broker stop, close any 'pfw broker run', then pfw broker start", ErrorOwner.Windows),
      ErrorCode.ClientRejectedNotPaired => new ErrorInfo("a WSL client was refused: not paired",
        "its certificate is not paired with this broker or has expired",
        "pfw client approve <client.cer> wsl:<distro> (after a renewal: pfw client replace)", ErrorOwner.Windows),
      ErrorCode.ClientRejectedNoAgentAccess => new ErrorInfo("a WSL client was refused: no gpg-agent access",
        "the client is paired for pinentry, but gpg-agent access must be granted separately",
        "pfw client approve-agent <client.cer>", ErrorOwner.Windows, true),
      ErrorCode.BrokerSessionFailed => new ErrorInfo("a WSL session ended with an error",
        "the WSL side or the Windows agent closed the connection during the session",
        "try again; if it repeats, run 'pfw broker run' with PFW_VERBOSE=1", ErrorOwner.Windows),
      ErrorCode.AutostartEntryInvalid => new ErrorInfo("the broker autostart entry cannot be used",
        "the PinentryForWindowsBroker value in HKCU Run is inaccessible, broken, or belongs to another program",
        "inspect that value in the registry, then run: pfw broker autostart enable", ErrorOwner.Windows),
      ErrorCode.ClientRejectedNoSshAccess => new ErrorInfo("a WSL client was refused: no SSH access",
        "the client is paired, but use of the Windows SSH keys must be granted separately",
        "pfw client approve-ssh <client.cer>", ErrorOwner.Windows, true),
      ErrorCode.ClientRejectedNoGrant => new ErrorInfo("a WSL client was refused: protocol not granted",
        "the client is paired, but the protocol it asked for needs its own grant",
        "pfw client grant <client> <protocol>", ErrorOwner.Windows),
      var _ => _unexpected
    };

  private static ErrorInfo GnuPg(ErrorCode code)
    => code switch {
      ErrorCode.GpgConfNotFound => new ErrorInfo("gpgconf was not found",
        "GnuPG is not installed here, or is not in PATH",
        "install GnuPG and open a new terminal; 'gpgconf --version' must work", ErrorOwner.Core),
      ErrorCode.GpgConfFailed => new ErrorInfo("gpgconf did not return a usable answer",
        "it failed, timed out, or did not report the requested path",
        "run 'gpgconf --list-dirs' and fix the error it shows", ErrorOwner.Core),
      ErrorCode.AgentSocketUnavailable => new ErrorInfo("the Windows gpg-agent could not be reached",
        "its S.gpg-agent.extra socket is missing or nothing is listening on it",
        "on Windows: gpgconf --kill gpg-agent, then gpgconf --launch gpg-agent", ErrorOwner.Tunnel),
      ErrorCode.AgentSocketInvalid => new ErrorInfo("the gpg-agent socket file is invalid",
        "S.gpg-agent.extra does not have the format written by GnuPG for Windows",
        "check the file given to 'pfw tunnel enable gpg --socket', if any; then run gpgconf --kill gpg-agent on Windows",
        ErrorOwner.Tunnel),
      ErrorCode.AgentForwardingDisabled => new ErrorInfo("the broker is not forwarding gpg-agent",
        "gpg-agent forwarding is not enabled in the tunnel module on Windows",
        "on Windows: pfw tunnel enable gpg", ErrorOwner.Tunnel),
      ErrorCode.SocketPathInvalid => new ErrorInfo("the agent socket path cannot be used",
        "it must be an absolute path on the Linux filesystem, outside /mnt",
        "set XDG_RUNTIME_DIR to a directory such as /run/user/1000, or unset it to use /tmp", ErrorOwner.Tunnel),
      ErrorCode.SocketInUse => new ErrorInfo("the agent socket is already in use",
        "another process is listening on the same path",
        "run 'pfw tunnel stop' or close the other program, then run: pfw tunnel start", ErrorOwner.Tunnel),
      ErrorCode.AgentRelayStartFailed => new ErrorInfo("the tunnel could not be started in the background",
        "its process could not be created, exited right away, or did not open its sockets",
        "run 'pfw tunnel run' to see the error in this terminal", ErrorOwner.Tunnel),
      ErrorCode.SshAgentUnavailable => new ErrorInfo("the Windows SSH agent could not be reached",
        "nothing answers on its named pipe, or it closed the connection without a valid answer",
        "'ssh-add -l' must work on Windows; with GnuPG, set enable-win32-openssh-support in gpg-agent.conf",
        ErrorOwner.Tunnel),
      ErrorCode.SshForwardingDisabled => new ErrorInfo("the broker is not forwarding the SSH agent",
        "SSH agent forwarding is not enabled in the tunnel module on Windows",
        "on Windows: pfw tunnel enable ssh", ErrorOwner.Tunnel),
      ErrorCode.SshAgentPipeUntrusted => new ErrorInfo("the SSH agent pipe belongs to another user",
        "its owner is not you, SYSTEM or Administrators, so another program may be posing as the agent",
        "find the program that created the pipe and close it; check the name given to 'pfw tunnel enable ssh --pipe', if any",
        ErrorOwner.Tunnel),
      var _ => _unexpected
    };

  private static ErrorInfo Prompt(ErrorCode code)
    => code switch {
      ErrorCode.WindowsSecurityFailed => new ErrorInfo("Windows could not show the prompt",
        "Windows returned an error instead of an answer, for example without an interactive desktop",
        "sign in to the Windows desktop, unlock it and try again", ErrorOwner.Windows),
      ErrorCode.PromptHelperFailed => new ErrorInfo("the prompt process failed",
        "the process that shows the passphrase window could not start or ended early",
        "try again; check whether security software is blocking pfw.exe", ErrorOwner.Windows),
      ErrorCode.PassphraseTooLong => new ErrorInfo("the passphrase is too long",
        "it exceeds the limit of 4096 bytes in UTF-8",
        "use a shorter passphrase", ErrorOwner.Windows),
      ErrorCode.HelloCacheUnavailable => new ErrorInfo("the Windows Hello cache could not be used",
        "the verification was cancelled or failed, or Windows Hello or its passkey is unavailable",
        "type the passphrase normally; if it repeats: pfw cache clear", ErrorOwner.Windows),
      var _ => _unexpected
    };

  private static ErrorInfo Modules(ErrorCode code)
    => code switch {
      ErrorCode.ModuleManifestInvalid => new ErrorInfo("a module manifest or report is invalid",
        "module.json is missing or does not match its module, or the module returned an unreadable doctor report",
        "reinstall the module: pfw module install <name>", ErrorOwner.Core),
      ErrorCode.ModuleContractIncompatible => new ErrorInfo("a module is not compatible with this pfw",
        "the module was built for a module contract version this pfw does not support",
        "update the module with 'pfw module update <name>', or update pfw", ErrorOwner.Core),
      ErrorCode.ModuleNotFound => new ErrorInfo("the module is not installed or not published",
        "no installed module, or no published release for this system, matches the name or protocol",
        "list the installed modules with: pfw module list", ErrorOwner.Core),
      ErrorCode.ModuleDownloadFailed => new ErrorInfo("a module could not be downloaded",
        "the release list, its module.json or the module file could not be fetched over HTTPS",
        "check the connection and try again, or install a downloaded file with: pfw module install --path <file>",
        ErrorOwner.Core),
      ErrorCode.ModuleVerificationFailed => new ErrorInfo("a module file failed verification",
        "its SHA-256 does not match module.json, or its Windows signature is missing or from another publisher",
        "download it again from the release page; use --allow-unverified only for a module you built",
        ErrorOwner.Core),
      ErrorCode.ModuleExternallyManaged => new ErrorInfo("this module belongs to a package manager",
        "it is installed in PFW_MODULES_DIR, which pfw reads but never changes",
        "update or remove it with the package manager that installed it", ErrorOwner.Core),
      ErrorCode.ModuleTimedOut => new ErrorInfo("a module did not finish in time",
        "it did not answer the doctor, or kept running after its session ended",
        "update it with 'pfw module update <name>'; if it repeats, run it with PFW_VERBOSE=1", ErrorOwner.Core),
      var _ => _unexpected
    };

  private static ErrorInfo General(ErrorCode code)
    => code switch {
      ErrorCode.FileAccessFailed => new ErrorInfo("a file or directory could not be accessed",
        "it is missing, in use, or your user has no permission",
        "check that the path exists and that your user can read and write it", ErrorOwner.Core),
      var _ => _unexpected
    };
}
