// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Errors;

/// <summary>Maps each code to its text. Every entry needs a matching section in <c>wiki/errors.md</c>.</summary>
internal static class PfwErrorCatalog {
  private readonly static PfwErrorInfo _unexpected = new("unexpected error",
    "the program hit a condition it does not handle",
    "try again with PFW_VERBOSE=1; if it repeats, open an issue with this code and the exact command");

  public static PfwErrorInfo Get(PfwErrorCode code)
    => ((int)code / 100) switch {
      1 => CommandLine(code),
      2 => Certificates(code),
      3 => Connection(code),
      4 => Broker(code),
      5 => GnuPg(code),
      6 => Prompt(code),
      var _ => General(code)
    };

  private static PfwErrorInfo CommandLine(PfwErrorCode code)
    => code switch {
      PfwErrorCode.UnknownCommand => new PfwErrorInfo("unknown command",
        "the command or subcommand does not exist in this version",
        "run the same program with --help to list the available commands"),
      PfwErrorCode.InvalidOption => new PfwErrorInfo("invalid or incomplete arguments",
        "an option is unknown, has no value, or cannot be used here",
        "run '<command> --help' to see the accepted arguments"),
      PfwErrorCode.InvalidValue => new PfwErrorInfo("invalid value",
        "a value does not have the expected format",
        "run '<command> --help' to see the accepted format"),
      PfwErrorCode.UnsupportedPlatform => new PfwErrorInfo("pfw-relay only runs on Linux under WSL2",
        "this system is not a WSL2 distribution",
        "run pfw-relay inside a WSL2 distribution; on Windows, use pfw.exe"),
      PfwErrorCode.ExecutablePathUnavailable => new PfwErrorInfo("the program could not determine its own path",
        "the operating system did not report a usable path for the running executable",
        "run the program from its installed location, using its full path"),
      PfwErrorCode.OpenSslUnavailable => new PfwErrorInfo("OpenSSL was not found in this distribution",
        "pfw-relay uses the system libssl for its certificates and TLS, and none could be loaded",
        "install it: 'sudo dnf install openssl', 'sudo apt install openssl' or 'sudo pacman -S openssl'"),
      var _ => _unexpected
    };

  private static PfwErrorInfo Certificates(PfwErrorCode code)
    => code switch {
      PfwErrorCode.BrokerNotPinned => new PfwErrorInfo("this relay does not trust the Windows broker yet",
        "no broker certificate is pinned in the relay directory",
        "pfw-relay identity trust-broker <path to broker.cer>"),
      PfwErrorCode.BrokerMismatch => new PfwErrorInfo("the broker is not the one this relay trusts",
        "the broker presented a different certificate, usually because it was renewed or reset on Windows",
        "if you renewed or reset it: pfw-relay identity trust-broker <path to broker.cer> --replace"),
      PfwErrorCode.RelayCertificateExpired => new PfwErrorInfo("the relay certificate has expired",
        "relay certificates are valid for one year",
        "in WSL: pfw-relay identity renew; then on Windows: pfw client replace <client.cer> wsl:<distro>"),
      PfwErrorCode.PinnedBrokerExpired => new PfwErrorInfo("the pinned broker certificate has expired",
        "broker certificates are valid for one year",
        "on Windows: pfw broker renew, stop and start; then in WSL: " +
        "pfw-relay identity trust-broker <path to broker.cer> --replace"),
      PfwErrorCode.BrokerCertificateExpired => new PfwErrorInfo("the broker certificate has expired",
        "broker certificates are valid for one year",
        "pfw broker renew, then pin the new broker.cer in each WSL distribution"),
      PfwErrorCode.RelayIdentityMissing => new PfwErrorInfo("this relay has no identity yet",
        "the relay key and certificate were not found",
        "pfw-relay identity init, then pair client.cer on Windows"),
      PfwErrorCode.RelayIdentityExists => new PfwErrorInfo("this relay already has an identity",
        "creating another one would break the existing pairing",
        "keep using it, or replace it with: pfw-relay identity renew"),
      PfwErrorCode.RelayPermissionsTooBroad => new PfwErrorInfo("other users can access the relay private key",
        "client.pfx must be readable only by your Linux user",
        "pfw-relay doctor --fix; keep the relay directory out of /mnt"),
      PfwErrorCode.CertificateUnreadable => new PfwErrorInfo("a certificate could not be read",
        "the file is missing, inaccessible, or not a certificate",
        "check the path and make sure it points to the right client.cer or broker.cer"),
      PfwErrorCode.CertificateNotValid => new PfwErrorInfo("the certificate is outside its validity period",
        "it has expired, or the clock of one of the systems is wrong",
        "check the date on Windows and in WSL; if it has expired, renew it on the side that owns it"),
      PfwErrorCode.AnotherBrokerPinned => new PfwErrorInfo("this relay already trusts a different broker",
        "replacing a pinned broker must be explicit",
        "if the change is expected, run the same command with --replace"),
      PfwErrorCode.ClientAlreadyPaired => new PfwErrorInfo("this client certificate is already paired",
        "the broker already accepts this client.cer",
        "nothing to do; to change its origin: pfw client revoke <client.cer>, then approve it again"),
      PfwErrorCode.ClientNotPaired => new PfwErrorInfo("this client certificate is not paired",
        "gpg-agent access can only be granted to a client that is already paired",
        "pfw client approve <client.cer> wsl:<distro>, then run this command again"),
      PfwErrorCode.InvalidOrigin => new PfwErrorInfo("invalid client origin",
        "the origin must be 'wsl:' plus the distribution name: 5 to 80 letters, digits, '-', '_', '.' or ':'",
        "use the name shown by 'wsl --list', for example wsl:archlinux"),
      PfwErrorCode.BrokerIdentityMissing => new PfwErrorInfo("the broker has no identity yet",
        "the broker key and certificate were not found",
        "pfw broker init"),
      PfwErrorCode.BrokerIdentityDamaged => new PfwErrorInfo("the broker identity cannot be used",
        "its files are incomplete or damaged, or belong to another Windows user",
        "pfw broker reset, then pfw broker init; pair every WSL distribution again"),
      var _ => _unexpected
    };

  private static PfwErrorInfo Connection(PfwErrorCode code)
    => code switch {
      PfwErrorCode.BrokerUnreachable => new PfwErrorInfo("the Windows broker did not answer",
        "the broker is stopped, or it did not recognize this distribution within 15 seconds",
        "on Windows: pfw broker start, then pfw doctor"),
      PfwErrorCode.VsockUnavailable => new PfwErrorInfo("this system cannot open a VM socket to Windows",
        "the distribution runs on WSL1, or its kernel has no AF_VSOCK support",
        "check with 'wsl --list --verbose'; convert it with 'wsl --set-version <distro> 2'"),
      PfwErrorCode.TlsHandshakeFailed => new PfwErrorInfo("the secure connection could not be established",
        "the TLS handshake between the relay and the broker failed or timed out",
        "run pfw doctor on Windows and pfw-relay doctor in WSL"),
      PfwErrorCode.BrokerClosedConnection => new PfwErrorInfo("the broker refused this connection",
        "this client is not paired, lacks gpg-agent or SSH access, or the Windows agent is unavailable",
        "run pfw doctor on Windows: it shows the reason recorded by the broker"),
      PfwErrorCode.ConnectionLost => new PfwErrorInfo("the connection was lost during the session",
        "the broker, the relay or the calling program stopped before the session ended",
        "try again; if it repeats, run pfw doctor on Windows"),
      var _ => _unexpected
    };

  private static PfwErrorInfo Broker(PfwErrorCode code)
    => code switch {
      PfwErrorCode.HyperVServiceNotRegistered => new PfwErrorInfo("the Hyper-V socket service is not registered",
        "Windows needs a one-time registration before WSL can reach the broker",
        "run 'pfw configure --bridge' and execute the command it prints in an elevated Command Prompt"),
      PfwErrorCode.BrokerStartFailed => new PfwErrorInfo("the broker could not be started",
        "the background process could not be created or exited right away",
        "run 'pfw broker run' to see the error in this terminal"),
      PfwErrorCode.BrokerListenFailed => new PfwErrorInfo("the broker could not listen for WSL connections",
        "another broker is already listening, or the WSL virtual machine is restarting",
        "pfw broker stop, close any 'pfw broker run', then pfw broker start"),
      PfwErrorCode.ClientRejectedNotPaired => new PfwErrorInfo("a WSL client was refused: not paired",
        "its certificate is not paired with this broker or has expired",
        "pfw client approve <client.cer> wsl:<distro> (after a renewal: pfw client replace)"),
      PfwErrorCode.ClientRejectedNoAgentAccess => new PfwErrorInfo("a WSL client was refused: no gpg-agent access",
        "the client is paired for pinentry, but gpg-agent access must be granted separately",
        "pfw client approve-agent <client.cer>"),
      PfwErrorCode.BrokerSessionFailed => new PfwErrorInfo("a WSL session ended with an error",
        "the WSL side or the Windows agent closed the connection during the session",
        "try again; if it repeats, run 'pfw broker run' with PFW_VERBOSE=1"),
      PfwErrorCode.AutostartEntryInvalid => new PfwErrorInfo("the broker autostart entry cannot be used",
        "the PinentryForWindowsBroker value in HKCU Run is inaccessible, broken, or belongs to another program",
        "inspect that value in the registry, then run: pfw broker autostart enable"),
      PfwErrorCode.ClientRejectedNoSshAccess => new PfwErrorInfo("a WSL client was refused: no SSH access",
        "the client is paired, but use of the Windows SSH keys must be granted separately",
        "pfw client approve-ssh <client.cer>"),
      var _ => _unexpected
    };

  private static PfwErrorInfo GnuPg(PfwErrorCode code)
    => code switch {
      PfwErrorCode.GpgConfNotFound => new PfwErrorInfo("gpgconf was not found",
        "GnuPG is not installed here, or is not in PATH",
        "install GnuPG and open a new terminal; 'gpgconf --version' must work"),
      PfwErrorCode.GpgConfFailed => new PfwErrorInfo("gpgconf did not return a usable answer",
        "it failed, timed out, or did not report the requested path",
        "run 'gpgconf --list-dirs' and fix the error it shows"),
      PfwErrorCode.AgentSocketUnavailable => new PfwErrorInfo("the Windows gpg-agent could not be reached",
        "its S.gpg-agent.extra socket is missing or nothing is listening on it",
        "on Windows: gpgconf --kill gpg-agent, then gpgconf --launch gpg-agent"),
      PfwErrorCode.AgentSocketInvalid => new PfwErrorInfo("the gpg-agent socket file is invalid",
        "S.gpg-agent.extra does not have the format written by GnuPG for Windows",
        "check --gpg-extra-socket, if used; then run gpgconf --kill gpg-agent on Windows"),
      PfwErrorCode.AgentForwardingDisabled => new PfwErrorInfo("the broker is not forwarding gpg-agent",
        "the broker was started without --enable-gpg-agent",
        "on Windows: pfw broker stop, then pfw broker start --enable-gpg-agent"),
      PfwErrorCode.SocketPathInvalid => new PfwErrorInfo("the agent socket path cannot be used",
        "it must be an absolute path on the Linux filesystem, outside /mnt",
        "omit the path to use the default, or choose one under $XDG_RUNTIME_DIR"),
      PfwErrorCode.SocketInUse => new PfwErrorInfo("the agent socket is already in use",
        "another process is listening on the same path",
        "pfw-relay agent status; stop the other relay with: pfw-relay agent stop"),
      PfwErrorCode.AgentRelayStartFailed => new PfwErrorInfo("the agent relay could not be started",
        "the background process could not be created, exited right away, or did not open its socket",
        "run 'pfw-relay agent run' to see the error in this terminal"),
      PfwErrorCode.SshAgentUnavailable => new PfwErrorInfo("the Windows SSH agent could not be reached",
        "nothing answers on its named pipe, or it closed the connection without a valid answer",
        "'ssh-add -l' must work on Windows; with GnuPG, set enable-win32-openssh-support in gpg-agent.conf"),
      PfwErrorCode.SshForwardingDisabled => new PfwErrorInfo("the broker is not forwarding the SSH agent",
        "the broker was started without --enable-ssh-agent, or its version does not support it",
        "on Windows: pfw broker stop, then pfw broker start --enable-ssh-agent"),
      PfwErrorCode.SshAgentPipeUntrusted => new PfwErrorInfo("the SSH agent pipe belongs to another user",
        "its owner is not you, SYSTEM or Administrators, so another program may be posing as the agent",
        "find the program that created the pipe and close it; check --ssh-agent-pipe, if used"),
      var _ => _unexpected
    };

  private static PfwErrorInfo Prompt(PfwErrorCode code)
    => code switch {
      PfwErrorCode.WindowsSecurityFailed => new PfwErrorInfo("Windows could not show the prompt",
        "Windows returned an error instead of an answer, for example without an interactive desktop",
        "sign in to the Windows desktop, unlock it and try again"),
      PfwErrorCode.PromptHelperFailed => new PfwErrorInfo("the prompt process failed",
        "the process that shows the passphrase window could not start or ended early",
        "try again; check whether security software is blocking pfw.exe"),
      PfwErrorCode.PassphraseTooLong => new PfwErrorInfo("the passphrase is too long",
        "it exceeds the limit of 4096 bytes in UTF-8",
        "use a shorter passphrase"),
      PfwErrorCode.HelloCacheUnavailable => new PfwErrorInfo("the Windows Hello cache could not be used",
        "the verification was cancelled or failed, or Windows Hello or its passkey is unavailable",
        "type the passphrase normally; if it repeats: pfw cache clear"),
      var _ => _unexpected
    };

  private static PfwErrorInfo General(PfwErrorCode code)
    => code switch {
      PfwErrorCode.FileAccessFailed => new PfwErrorInfo("a file or directory could not be accessed",
        "it is missing, in use, or your user has no permission",
        "check that the path exists and that your user can read and write it"),
      var _ => _unexpected
    };
}
