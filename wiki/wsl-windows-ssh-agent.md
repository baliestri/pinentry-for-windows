# Using Windows-Hosted SSH Keys from WSL2 and Dev Containers

> These steps apply to 2.2.0 through 2.3.x. In 3.0.0, forwarding moves to the tunnel module; this guide will be
> rewritten for it.

When your SSH key is served by an agent on **Windows**, such as the authentication key of a YubiKey through GnuPG,
`pfw-relay` can make it available to `ssh`, `git` and other programs in WSL2. The key stays on Windows; WSL2 only asks
for signatures.

The broker connects to the named pipe `\\.\pipe\openssh-ssh-agent`. GnuPG for Windows and the OpenSSH `ssh-agent`
service both use this name.

## Security model

- **Separate permission, off by default.** An SSH signature can log in to your servers as you, so neither pairing nor
  `gpg-agent` access grants it. You must both:
  1. start the Windows broker with `--enable-ssh-agent`, and
  2. approve the client certificate with `pfw client approve-ssh <client.cer>`.
- **List and sign only.** The broker forwards requests to list the public keys, to sign, and to bind a session to its
  SSH host (`session-bind@openssh.com`). Any other request, such as adding or removing keys and locking the agent,
  receives a failure and never reaches Windows.
- **Pipe owner check.** The broker refuses a pipe that does not belong to you, SYSTEM or Administrators
  ([PFW511](errors.md#pfw511)), because any local program could create a pipe with that name.
- **Revocation and renewal.** `pfw client revoke-ssh <client.cer>` removes this permission and keeps the others.
  `pfw client replace` and `pfw client revoke` also remove it.
- **While the relay runs, any program of your Linux user can ask for signatures.** Windows decides whether each one
  needs a PIN. With a YubiKey, enable the touch policy for `AUT`, so that no signature happens without you.

## 1. Prepare the agent on Windows

Check which keys the agent offers:

```powershell
ssh-add -l
```

If your key is listed, go to the next step. To serve a GnuPG key, add this line to the Windows `gpg-agent.conf`, whose
directory is shown by `gpgconf --list-dirs homedir`:

```text
enable-win32-openssh-support
```

Then restart the agent:

```powershell
gpgconf --kill gpg-agent
gpgconf --launch gpg-agent
```

Only one program can serve the pipe. If the Windows service `ssh-agent` is running, stop it before using GnuPG.

## 2. Enable SSH forwarding on Windows

The distribution must already be paired (see [Add a WSL2 distribution](../README.md#add-a-wsl2-distribution)).

```powershell
pfw client approve-ssh '\\wsl.localhost\archlinux\home\YOUR_USER\.config\PinentryForWindows\relay\client.cer'
pfw broker stop
pfw broker start --enable-ssh-agent
```

Options are not remembered between starts. If you also use
[`gpg-agent` forwarding](wsl-windows-gpg-agent.md), pass `--enable-gpg-agent` too. To start at sign-in, pass the same
options to `pfw broker autostart enable`.

`pfw doctor` shows `(ssh-agent)` next to the client and checks whether the pipe exists. To use another local pipe, add
`--ssh-agent-pipe <name>`.

## 3. Use it in WSL2

```bash
pfw-relay agent start --ssh
```

With systemd, install the service instead:

```bash
pfw-relay agent service install --ssh
```

Both open `S.ssh-agent` next to the `gpg-agent` socket, in `${XDG_RUNTIME_DIR}/pfw` by default, with mode `0600`. They
also print the line to add to your shell profile, for example:

```bash
export SSH_AUTH_SOCK="$XDG_RUNTIME_DIR/pfw/S.ssh-agent"
```

Open a new shell and test:

```bash
ssh-add -l
ssh -T git@github.com
```

If the relay was already running without `--ssh`, run `pfw-relay agent stop` first. `pfw-relay doctor` tells whether
`SSH_AUTH_SOCK` points to the relay.

## 4. Use it in a Dev Container

Mount only the socket. The container never sees the relay's private key:

```json
{
  "mounts": [
    "source=${localEnv:XDG_RUNTIME_DIR}/pfw/S.ssh-agent,target=/tmp/pfw-ssh-agent.sock,type=bind"
  ],
  "containerEnv": {
    "SSH_AUTH_SOCK": "/tmp/pfw-ssh-agent.sock"
  }
}
```

The container user needs the same numeric ID as your WSL2 user to open the socket. Restarting the relay creates a new
socket, so restart the container afterwards.

## Limits

- **One request at a time.** The broker sends the requests of all clients one after the other. While Windows waits for a
  PIN or a touch, other SSH requests from WSL2 wait too, even if the program that asked has already been closed.
- **GnuPG can stop serving SSH.** `gpg-agent` (seen with GnuPG 2.5.24) stops serving the pipe until it is restarted if a
  client connects at the moment it opens the pipe again. The broker avoids that moment for its own requests, but
  programs on Windows use the same pipe and can still cause it. `ssh-add -l` then fails on Windows too. To recover, run
  `gpgconf --kill gpg-agent` and `gpgconf --launch gpg-agent`.

## Troubleshooting

`ssh` and `ssh-add` only say that the agent refused or closed the connection. Run `pfw-relay agent run --ssh` in a
terminal to see the reason:

| Error                           | Meaning                                                        |
| ------------------------------- | -------------------------------------------------------------- |
| [PFW304](errors.md#pfw304)      | Windows refused the connection; `pfw doctor` shows the reason  |
| [PFW408](errors.md#pfw408)      | On Windows: `approve-ssh` is missing                           |
| [PFW509](errors.md#pfw509)      | On Windows: no agent answers on the pipe                       |
| [PFW510](errors.md#pfw510)      | The broker runs without `--enable-ssh-agent`, or is too old    |
