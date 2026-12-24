# Using Windows-Hosted GnuPG and SSH Keys with the Tunnel Module

By default, Pinentry for Windows only forwards **pinentry** prompts from WSL2 to the Windows desktop: private keys stay
in whichever environment owns them.

When your keys live on **Windows**, for example on a **YubiKey** or another OpenPGP smart card, the optional `tunnel`
[module](modules.md) lets programs in WSL2 and in Dev Containers use them. The keys stay on Windows; WSL2 only asks for
signatures and decryption. The module forwards two targets, and you choose each one separately:

| Target | Windows side                                                               | Socket in WSL2 |
| ------ | -------------------------------------------------------------------------- | -------------- |
| `gpg`  | The restricted `S.gpg-agent.extra` socket of `gpg-agent`                   | `S.gpg-agent`  |
| `ssh`  | The pipe `\\.\pipe\openssh-ssh-agent`, of GnuPG or the OpenSSH `ssh-agent` | `S.ssh-agent`  |

Both use the connection of the WSL2 bridge: `AF_VSOCK` / `AF_HYPERV` with mutual TLS 1.3. The module is installed on
both sides, and there is nothing else to register on Windows.

If you used agent forwarding in 2.x, follow [Migrating from 2.x](migrating-from-2.x.md) first.

## Security model

- **Off by default, with two separate choices.** Pairing a distribution for pinentry gives it no access to your keys.
  For each target, you must both:
  1. enable it in the module on Windows, with `pfw tunnel enable <gpg|ssh>`, and
  2. allow each client, with `pfw tunnel allow <client> <gpg|ssh>`.
- **Each target is a permission of its own.** An SSH signature can log in to your servers as you, so access to `gpg`
  does not include `ssh`. The permissions are the grants `pfw-gpg-agent-extra/1` and `pfw-ssh-agent/1`, which
  `pfw client list` shows.
- **`gpg`: restricted socket only.** The module never connects to the unrestricted `S.gpg-agent`. On the extra socket,
  GnuPG itself rejects private key export, `PASSWD`, and administrative commands.
- **`ssh`: list and sign only.** The module forwards requests to list the public keys, to sign, and to bind a session to
  its SSH host (`session-bind@openssh.com`). Any other request, such as adding or removing keys and locking the agent,
  receives a failure and never reaches the agent.
- **`ssh`: pipe owner check.** The module refuses a pipe that does not belong to you, SYSTEM or Administrators
  ([PFW511](errors.md#pfw511)), because any local program could create a pipe with that name.
- **Revocation and renewal.** `pfw tunnel deny <client> <gpg|ssh>` takes one permission away and keeps the pairing. It
  applies to the next connection. `pfw client replace` and `pfw client remove` drop every permission, so run
  `pfw tunnel allow` again after renewing a relay certificate.
- **While the tunnel runs, any program of your Linux user can ask for signatures.** So can any program in a container
  that mounts the sockets. Windows decides whether each request needs a PIN. With a YubiKey, set the **touch policy** to
  `On` or `Fixed` for `SIG`, `DEC` and `AUT`, so that no signature happens without you.
- **Window title of PIN prompts.** The Windows `gpg-agent` opens these prompts, not the WSL2 broker, and it does not say
  who asked. Windows Security therefore shows `Pinentry for Windows` without a `[distro]` label.

## 1. Prepare the agent on Windows

For `gpg`, there is nothing to prepare: the module finds the extra socket with
`gpgconf --list-dirs agent-extra-socket` and launches `gpg-agent` if it is not running.

For `ssh`, check which keys the agent offers:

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

## 2. Enable forwarding on Windows

The distribution must already be paired (see [Add a WSL2 distribution](../README.md#add-a-wsl2-distribution)).

1. Install the module and enable the targets you want:

   ```powershell
   pfw module install tunnel
   pfw tunnel enable gpg
   pfw tunnel enable ssh
   ```

2. Allow the paired client, once for each target:

   ```powershell
   pfw tunnel allow wsl:archlinux gpg
   pfw tunnel allow wsl:archlinux ssh
   ```

3. Check the result. The broker must be running, but the steps above do not need it to restart:

   ```powershell
   pfw broker status   # if it is stopped: pfw broker start
   pfw client list     # shows the grants of each client
   pfw doctor          # see the section MODULE TUNNEL
   ```

`pfw tunnel configure` asks about each target instead of the first step. With `--yes` it enables both.

## 3. Start the tunnel in WSL2

### Install the module

Install it in the distribution too, and enable the same targets:

```bash
pfw module install tunnel
pfw tunnel enable gpg
pfw tunnel enable ssh
```

Skip the first command if you installed `pfw` [with this module from Nix](modules.md#modules-from-nix).

### Point `gpg` at the tunnel

Skip this if you only use `ssh`. `gpg` looks for its agent on its own socket, not on the socket of the tunnel. To use
the Windows keys with your normal GnuPG home, tell `gpg` not to start an agent, **before** starting the tunnel:

```bash
echo 'no-autostart' >> "$(gpgconf --list-dirs homedir)/gpg.conf"
gpgconf --kill gpg-agent
```

While `gpg.conf` has `no-autostart`, the tunnel links the `gpg-agent` socket to its own each time it starts, so the link
comes back after WSL restarts. It never replaces the socket of a running agent.

Put `no-autostart` in `gpg.conf` only: `gpg-agent` does not know this option and fails to start when `gpg-agent.conf`
has it. `pfw tunnel configure` offers to move it. Without `no-autostart`, `gpg` keeps using its own agent and your local
keys.

### Start it

With **systemd**, install the user service. It starts by itself and restarts on failure:

```bash
pfw tunnel service install
```

Without systemd, start the tunnel in the background:

```bash
pfw tunnel start
```

There is one tunnel, and one service, for every enabled target. After enabling or disabling a target in WSL2, restart
it: `systemctl --user restart pfw-tunnel`, or `pfw tunnel stop` and `pfw tunnel start`.

The sockets are in `${XDG_RUNTIME_DIR}/pfw`, or in `/tmp/pfw-<uid>` when `XDG_RUNTIME_DIR` is unset or under `/mnt/`.
The tunnel creates the directory with mode `0700` and the sockets with `0600`, refuses to replace an active listener,
and removes the sockets when it exits normally.

### Point `ssh` at the tunnel

Skip this if you only use `gpg`. Unless `SSH_AUTH_SOCK` is already right, starting the tunnel or installing the service
prints the line to add to your shell profile, for example:

```bash
export SSH_AUTH_SOCK="/run/user/1000/pfw/S.ssh-agent"
```

`pfw doctor` tells whether `SSH_AUTH_SOCK` points to the tunnel.

### Test it

In a new shell, for `ssh`:

```bash
ssh-add -l
ssh -T git@github.com
```

For `gpg`, import your **public** key if this GnuPG home does not have it yet, then sign something:

```bash
gpg --import /path/to/your-public-key.asc
echo "test" | gpg --clearsign
```

To try `gpg` without changing your normal GnuPG home, use a separate one:

```bash
export GNUPGHOME="$HOME/.gnupg-windows-bridge-test"
mkdir -p "$GNUPGHOME" && chmod 700 "$GNUPGHOME"
gpg --import /path/to/your-public-key.asc
printf 'no-autostart\n' > "$GNUPGHOME/gpg.conf"
gpgconf --create-socketdir
ln -sfn "$XDG_RUNTIME_DIR/pfw/S.gpg-agent" "$(gpgconf --list-dirs agent-socket)"
echo "test" | gpg --clearsign
```

`gpg --export-secret-keys` and `gpg --card-status` are expected to fail: the extra socket blocks both.

## 4. Use it in a Dev Container

Mount only the sockets. The container never sees `~/.config/PinentryForWindows/relay/client.pfx`, the private key of the
relay identity. Keep the lines of the targets you use:

```json
{
  "mounts": [
    "source=${localEnv:XDG_RUNTIME_DIR}/pfw/S.gpg-agent,target=/tmp/pfw-gpg-agent/S.gpg-agent,type=bind",
    "source=${localEnv:XDG_RUNTIME_DIR}/pfw/S.ssh-agent,target=/tmp/pfw-ssh-agent.sock,type=bind"
  ],
  "containerEnv": {
    "SSH_AUTH_SOCK": "/tmp/pfw-ssh-agent.sock"
  },
  "postStartCommand": "mkdir -p ~/.gnupg && chmod 700 ~/.gnupg && grep -qxF 'no-autostart' ~/.gnupg/gpg.conf 2>/dev/null || echo 'no-autostart' >> ~/.gnupg/gpg.conf && gpgconf --create-socketdir && ln -sfn /tmp/pfw-gpg-agent/S.gpg-agent \"$(gpgconf --list-dirs agent-socket)\""
}
```

`postStartCommand` is only for `gpg`, and `containerEnv` only for `ssh`. To sign commits with GnuPG inside the
container:

1. Import **only your public key** (`gpg --import your-public-key.asc`) and set trust as needed.
2. Configure Git (`git config --global user.signingkey <KEYID>` and `git config --global commit.gpgsign true`).
3. Run `git commit -S`. The PIN prompt opens on Windows.

The container user needs the same numeric ID as your WSL2 user to open the sockets. Restarting the tunnel creates new
sockets, so restart the container afterwards.

## Command reference

| Command                                           | Where   | What it does                                                 |
| ------------------------------------------------- | ------- | ------------------------------------------------------------ |
| `pfw tunnel enable <gpg\|ssh>`                    | Both    | Turn a target on. On Windows, see the options below          |
| `pfw tunnel disable <gpg\|ssh>`                   | Both    | Turn a target off                                            |
| `pfw tunnel configure [--yes]`                    | Both    | Ask about each target; `--yes` answers yes to every question |
| `pfw tunnel status`                               | Both    | Show the targets and, in WSL2, whether the tunnel is running |
| `pfw tunnel allow <client> <gpg\|ssh>`            | Windows | Let a paired client use a target                             |
| `pfw tunnel deny <client> <gpg\|ssh>`             | Windows | Take that permission away                                    |
| `pfw tunnel start` / `stop`                       | WSL2    | Run the tunnel in the background, or stop it                 |
| `pfw tunnel run`                                  | WSL2    | Run the tunnel in the terminal, showing its errors           |
| `pfw tunnel service <install\|uninstall\|status>` | WSL2    | Manage the user service `pfw-tunnel.service`                 |

- `<client>` is `wsl:<distro>`, the path of its `client.cer`, or the first 8 or more digits of its fingerprint.
- `pfw tunnel enable gpg --socket <FILE>` uses another extra socket. You start its `gpg-agent` yourself.
- `pfw tunnel enable ssh --pipe <NAME>` uses another local pipe.
- In WSL2, `pfw tunnel configure --yes` also moves a misplaced `no-autostart` and installs the service.

The choices are saved in `tunnel.json`, in `%LOCALAPPDATA%\PinentryForWindows` on Windows and in
`~/.config/PinentryForWindows` in WSL2.

## Limits

- **One SSH request at a time.** The SSH requests of all clients reach the agent one after the other. While Windows
  waits for a PIN or a touch, other SSH requests from WSL2 wait too.
- **Stopping `ssh` does not close the PIN window.** The window belongs to `gpg-agent`, which does not answer other SSH
  requests while it is open. Enter the PIN or cancel the window. After 30 seconds the broker ends the abandoned request
  and records [PFW707](errors.md#pfw707), but the window stays.
- **GnuPG can stop serving SSH.** `gpg-agent` (seen with GnuPG 2.5.24) stops serving the pipe until it is restarted if a
  client connects at the moment it opens the pipe again. The module avoids that moment for its own requests, but
  programs on Windows use the same pipe and can still cause it. `ssh-add -l` then fails on Windows too. To recover, run
  `gpgconf --kill gpg-agent` and `gpgconf --launch gpg-agent`.

## Troubleshooting

Run `pfw doctor` on both systems first: it checks the tunnel and names the command that fixes each problem. `gpg`, `ssh`
and `ssh-add` only say that the agent refused or closed the connection. To see the error, stop the tunnel and run
`pfw tunnel run` in a terminal:

| Error                      | Meaning                                                                       |
| -------------------------- | ----------------------------------------------------------------------------- |
| [PFW201](errors.md#pfw201) | The broker certificate is not pinned in this distribution                     |
| [PFW303](errors.md#pfw303) | The secure connection failed; the module may not be installed on Windows      |
| [PFW304](errors.md#pfw304) | Windows refused or ended the session; `pfw doctor` there shows the last error |

On Windows, the last broker error is usually one of these:

| Error                      | Meaning                                                                             |
| -------------------------- | ----------------------------------------------------------------------------------- |
| [PFW409](errors.md#pfw409) | The client has no permission: `pfw tunnel allow <client> <gpg\|ssh>`                |
| [PFW406](errors.md#pfw406) | The module ended with an error, for example because the target is not enabled there |
