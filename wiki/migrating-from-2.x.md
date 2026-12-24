# Migrating from 2.x

Version 3 changes three things that need your attention:

- The Linux program is called `pfw`, like the Windows one, instead of `pfw-relay`.
- `gpg-agent` and SSH forwarding left `pfw` and moved to the optional [`tunnel` module](tunnel.md).
- Some `pfw client` commands have new names, because access is now a grant per protocol.

These steps start from 2.3.x.

## Before you start

- **Do you use forwarding?** You do if `gpg` or `ssh` in WSL2 uses keys that live on Windows. Some steps are only for
  you, and their order matters.
- **Update both sides.** Forwarding needs 3.x and the module on Windows and in every distribution that uses it.
- **Going back needs some work.** Client approvals are converted once, when the 3.x broker starts or `pfw client` runs.
  After returning to 2.3.x, approve `gpg-agent` and SSH access again.

What stays as it is: your pairings and certificates, the relay identity in `~/.config/PinentryForWindows/relay`, the
elevated Hyper-V registration, and the paths of the forwarded sockets.

## 1. Update Windows

1. Stop the broker, then update `pfw` with the tool you installed it with:

   ```powershell
   pfw broker stop
   scoop update pinentry-for-windows
   ```

   See [Install on Windows](../README.md#install-on-windows) for `ubi` and the setup script (`-Update`). If `pfw` is not
   on your `PATH`, use the full path of the installed executable.

2. **Only if you use forwarding**, install the module and let `pfw doctor` move your settings to it, in this order:

   ```powershell
   pfw module install tunnel
   pfw doctor --fix
   ```

   The repair enables in the module what the sign-in autostart entry was forwarding, then removes the old options from
   that entry. Without the module, it only removes them. `setup-bridge.ps1`, `pfw configure` and
   `pfw broker autostart enable` also write the entry without the old options, so do not run them before this step.

3. The repair cannot see options that you passed to `pfw broker start` by hand, and it does not move a custom
   `--gpg-extra-socket` or `--ssh-agent-pipe`. In these cases, enable the targets yourself:

   ```powershell
   pfw tunnel enable gpg   # add --socket <FILE> if you used --gpg-extra-socket
   pfw tunnel enable ssh   # add --pipe <NAME> if you used --ssh-agent-pipe
   ```

4. Start the broker and check the result:

   ```powershell
   pfw broker start
   pfw doctor
   pfw client list
   ```

   `pfw client list` must show the same clients as before. Those that could use `gpg-agent` or SSH now have the grants
   `pfw-gpg-agent-extra/1` or `pfw-ssh-agent/1`.

## 2. Update each WSL2 distribution

1. **Only if you use forwarding**, stop the 2.x relay while its program is still installed:

   ```bash
   systemctl --user stop pfw-agent-relay.service   # if you installed the service
   pfw-relay agent stop                            # if you started it by hand
   ```

2. Install `pfw`. The setup script also points `gpg-agent.conf` at it and removes the old program:

   ```bash
   curl -fsSL https://exec.baliestri.dev/pfw-setup-wsl.sh | bash -s -- --activate
   ```

   If you installed `pfw-relay` with Nix or `ubi`, install `pfw` the same way, as in
   [Add a WSL2 distribution](../README.md#add-a-wsl2-distribution), and then update `gpg-agent.conf`:

   ```bash
   pfw configure --activate-pinentry
   ```

   In a flake of your own, replace the package `pfw-relay` with `pfw`. The old name still works in 3.x, with a warning.

3. Check the result. `pfw doctor` warns when `gpg-agent.conf` still names the old program or the 2.x service is still
   installed:

   ```bash
   pfw doctor
   ```

4. **Only if you use forwarding**, install the module, choose the targets, and start the tunnel:

   ```bash
   pfw module install tunnel
   pfw tunnel configure
   pfw tunnel service install   # without systemd: pfw tunnel start
   ```

   `pfw tunnel configure` may offer to install the service; if you accept, skip the last command. Installing the service
   also removes `pfw-agent-relay.service`. `SSH_AUTH_SOCK`, `no-autostart` in `gpg.conf`, and the mounts of your Dev
   Containers need no change, but restart the containers so that they see the new sockets.

If you do not use forwarding and the 2.x service is still there, remove it with
`systemctl --user disable --now pfw-agent-relay.service`.

## What changed

### Windows commands

| 2.3.x                                 | 3.x                                     |
| ------------------------------------- | --------------------------------------- |
| `pfw broker start --enable-gpg-agent` | `pfw tunnel enable gpg`                 |
| `pfw broker start --enable-ssh-agent` | `pfw tunnel enable ssh`                 |
| `--gpg-extra-socket <path>`           | `pfw tunnel enable gpg --socket <path>` |
| `--ssh-agent-pipe <name>`             | `pfw tunnel enable ssh --pipe <name>`   |
| `pfw client revoke <cert>`            | `pfw client remove <client>`            |
| `pfw client approve-agent <cert>`     | `pfw tunnel allow <client> gpg`         |
| `pfw client revoke-agent <cert>`      | `pfw tunnel deny <client> gpg`          |
| `pfw client approve-ssh <cert>`       | `pfw tunnel allow <client> ssh`         |
| `pfw client revoke-ssh <cert>`        | `pfw tunnel deny <client> ssh`          |

`<client>` can still be the path of the certificate; `wsl:<distro>` and the first 8 or more digits of the fingerprint
also work. `pfw client revoke` still exists, but it now takes a protocol away from a client and keeps the pairing.

The broker accepts the four old forwarding options and ignores them with a notice, so scripts that pass them still start
it.

### WSL2 commands

| 2.3.x                                       | 3.x                                             |
| ------------------------------------------- | ----------------------------------------------- |
| `pfw-relay`, `pfw-relay doctor`, and others | `pfw`, `pfw doctor`, and others                 |
| `pfw-relay agent start [--ssh]`             | `pfw tunnel start`                              |
| `pfw-relay agent run [--ssh]`               | `pfw tunnel run`                                |
| `pfw-relay agent stop` / `status`           | `pfw tunnel stop` / `status`                    |
| `pfw-relay agent service install [--ssh]`   | `pfw tunnel service install`                    |
| `pfw-relay agent service uninstall`         | `pfw tunnel service uninstall`                  |
| `pfw-relay configure --start-agent [--ssh]` | `pfw tunnel configure`, then `pfw tunnel start` |
| `pfw-relay configure --install-service`     | `pfw tunnel service install`                    |

`pfw tunnel enable ssh` replaces `--ssh`. The tunnel has no option for another socket path or relay directory.

### Files and names

| 2.3.x                                                                     | 3.x                        |
| ------------------------------------------------------------------------- | -------------------------- |
| Release files `pfw-relay-linux-<arch>`                                    | `pfw-linux-<arch>`         |
| `~/.local/bin/pfw-relay-linux-<arch>`                                     | `~/.local/bin/pfw`         |
| `pfw-agent-relay.service`                                                 | `pfw-tunnel.service`       |
| [PFW405](errors.md#pfw405) and [PFW408](errors.md#pfw408), access refused | [PFW409](errors.md#pfw409) |
