# Using Windows-Hosted GnuPG Keys from WSL2 and Dev Containers

> These steps apply to 2.2.0 through 2.3.x. In 3.0.0, forwarding moves to the tunnel module; this guide will be
> rewritten for it.

By default, Pinentry for Windows only forwards **pinentry** prompts from WSL2 to the Windows desktop — private keys stay
in whichever environment owns them.

When your signing key lives on **Windows** (for example, a **YubiKey** or other OpenPGP smart card managed by Windows
`gpg-agent` and `scdaemon`), you can opt in to forwarding Windows GnuPG's restricted **`S.gpg-agent.extra`** socket to
WSL2 over the same `AF_HYPERV` / `AF_VSOCK` + mutual TLS 1.3 transport. Dev Containers running on WSL2 can then
bind-mount that Unix socket while keeping the relay's TLS private key (`client.pfx`) outside the container.

This socket does not serve SSH. To use the same key with `ssh`, see
[Using Windows-Hosted SSH Keys](wsl-windows-ssh-agent.md).

## Security model

- **Double opt-in (fail-closed):** Pairing a WSL distribution for pinentry (`pfw client approve`) does **not** grant
  `gpg-agent` access. You must both:
  1. Start the Windows broker with `--enable-gpg-agent`, and
  2. Explicitly approve that client certificate with `pfw client approve-agent <client.cer>`.
- **Restricted socket only:** The broker connects exclusively to Windows GnuPG's `agent-extra-socket`
  (`S.gpg-agent.extra`), never the unrestricted `S.gpg-agent`. GnuPG itself rejects private key export, `PASSWD`, and
  administrative commands on the extra socket.
- **Separate revocation and renewal:**
  - `pfw client revoke-agent <client.cer>` revokes agent forwarding while keeping pinentry pairing intact.
  - `pfw client replace` drops any prior `.agent-extra` approval; re-run `pfw client approve-agent` after renewing a relay
    certificate.
- **YubiKey recommendation:** Enable **Touch Policy** (`On` or `Fixed`) on your YubiKey for `SIG`, `DEC`, and `AUT`.
  Even if an untrusted process inside a Dev Container reaches the mounted socket, it cannot extract the key or sign
  silently without a physical touch.
- **Window title during PIN prompts:** When signing through `S.gpg-agent.extra`, the PIN dialog is spawned by **Windows
  `gpg-agent`** itself rather than by the WSL broker. Because `gpg-agent` does not pass remote client identity to
  pinentry, Windows Security shows the standard `Pinentry for Windows` title (without a `[distro]` label).
- **No new elevated registry registration:** Agent forwarding is multiplexed over the existing Hyper-V service ID using
  TLS 1.3 ALPN (`pfw-gpg-agent-extra/1`). Existing v2.1.x pinentry relays continue to work unchanged.

## 1. Enable agent forwarding on Windows

Assuming the WSL2 bridge is already paired (see [Add a WSL2 distribution](../README.md#add-a-wsl2-distribution)):

1. Approve the paired WSL client certificate for `S.gpg-agent.extra`:

   ```powershell
   pfw client approve-agent '\\wsl.localhost\archlinux\home\YOUR_USER\.config\PinentryForWindows\relay\client.cer'
   ```

2. Start (or restart) the Windows broker in the background (no terminal window needed; defaults to
   `%LOCALAPPDATA%\PinentryForWindows\broker`):

   ```powershell
   pfw broker start --enable-gpg-agent
   pfw broker status
   ```

   To start it automatically at Windows sign-in (and stop it later if needed):

   ```powershell
   pfw broker autostart enable --enable-gpg-agent
   # Later, to stop or remove autostart:
   # pfw broker stop
   # pfw broker autostart disable
   ```

   By default, the broker resolves `S.gpg-agent.extra` via `gpgconf --list-dirs agent-extra-socket` (and launches
   `gpg-agent` once if it is not yet running). Pass `--gpg-extra-socket <path>` together with `--enable-gpg-agent` to
   override the socket file path explicitly, or use `pfw broker run --enable-gpg-agent` to run in the foreground.

3. Confirm the client shows `(gpg-agent-extra)` in diagnostics:

   ```powershell
   pfw doctor
   ```

## 2. Expose the Unix socket in WSL2

Start the relay in the background (defaults to `${XDG_RUNTIME_DIR}/pfw/S.gpg-agent`, or `/tmp/pfw-<uid>/S.gpg-agent`
when `XDG_RUNTIME_DIR` is unset; paths under `/mnt/` are rejected):

```bash
pfw-relay agent start
pfw-relay agent status
# Later, to stop:
# pfw-relay agent stop
```

On WSL2 distributions with **systemd** enabled, install the user service instead so it starts automatically and
restarts on failure:

```bash
pfw-relay agent service install
# Later, to remove:
# pfw-relay agent service uninstall
```

There is one user service, `pfw-agent-relay.service`, for both the GPG and the SSH socket. Installing it again keeps
`--ssh` if it was already there; uninstall it first to drop the SSH socket. Because it is a user service, check it with
`systemctl --user status pfw-agent-relay`, without `sudo`.

Pass an explicit `<socket-path>` and/or `--dir <relay-directory>` to override the defaults, or run
`pfw-relay agent run` to stay in the foreground. The relay creates the parent directory with `0700` and the Unix
socket with `0600`, refuses to overwrite an active listener, and removes the socket file on clean exit.

### Point `gpg` at the relay

`gpg` looks for its agent on its own socket, not on the relay socket. To use the Windows keys with your normal GnuPG
home, tell `gpg` not to start an agent, then restart the relay:

```bash
echo 'no-autostart' >> "$(gpgconf --list-dirs homedir)/gpg.conf"
gpgconf --kill gpg-agent
pfw-relay agent stop
pfw-relay agent service install   # or: pfw-relay agent start
```

While `gpg.conf` has `no-autostart`, the relay links the `gpg-agent` socket to its own each time it starts, so the link
comes back after WSL restarts. It never replaces the socket of a running agent. `pfw-relay doctor` checks this path.

Put `no-autostart` in `gpg.conf` only: `gpg-agent` does not know this option and fails to start when `gpg-agent.conf`
has it. Without `no-autostart`, `gpg` keeps using its own agent and your local keys.

If `gpg` cannot reach the agent, run `pfw-relay agent run` to see the error. The usual ones are
[PFW201](errors.md#pfw201) (the broker certificate is not pinned in this distribution) and
[PFW304](errors.md#pfw304) (the broker refused the connection, often for [PFW405](errors.md#pfw405), a missing
`approve-agent`).

To test directly in WSL2 (using a separate GnuPG home with **public keys only**):

```bash
export GNUPGHOME="$HOME/.gnupg-windows-bridge-test"
mkdir -p "$GNUPGHOME" && chmod 700 "$GNUPGHOME"
gpg --import /path/to/your-public-key.asc
printf 'no-autostart\n' > "$GNUPGHOME/gpg.conf"
gpgconf --create-socketdir
ln -sfn "${XDG_RUNTIME_DIR:-/tmp}/pfw/S.gpg-agent" "$(gpgconf --list-dirs agent-socket)"

# Triggers Windows gpg-agent -> scdaemon -> YubiKey (PIN via Windows pfw.exe + touch)
echo "test" | gpg --clearsign

# Expected to fail: S.gpg-agent.extra blocks secret key export and direct card commands (gpg --card-status)
gpg --export-secret-keys
```

## 3. Use from a Dev Container (keeping `client.pfx` out of the container)

Run `pfw-relay agent start` (or `pfw-relay agent service install`) in WSL2, then bind-mount **only** the Unix socket into your Dev Container. The container
never sees `~/.config/PinentryForWindows/relay/client.pfx`.

Example `.devcontainer/devcontainer.json` snippet:

```json
{
  "mounts": [
    "source=${localEnv:XDG_RUNTIME_DIR}/pfw/S.gpg-agent,target=/tmp/pfw-gpg-agent/S.gpg-agent,type=bind"
  ],
  "postStartCommand": "mkdir -p ~/.gnupg && chmod 700 ~/.gnupg && grep -qxF 'no-autostart' ~/.gnupg/gpg.conf 2>/dev/null || echo 'no-autostart' >> ~/.gnupg/gpg.conf && gpgconf --create-socketdir && ln -sfn /tmp/pfw-gpg-agent/S.gpg-agent \"$(gpgconf --list-dirs agent-socket)\""
}
```

Inside the container:
1. Import **only your public key** (`gpg --import your-public-key.asc`) and set trust as needed.
2. Configure Git signing (`git config --global user.signingkey <KEYID>` and `git config --global commit.gpgsign true`).
3. Run `git commit -S`: `gpg` in the container talks to the mounted socket → WSL2 `pfw-relay` → Windows broker →
   Windows `S.gpg-agent.extra` → `scdaemon` → your YubiKey (with PIN prompts handled natively by Windows `pfw.exe`).
