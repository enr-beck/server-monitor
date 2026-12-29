# ServerTray guide

Shows the load of a Linux server as a tray icon and notifies you about outages.

## Setup

1. **Connect once in a terminal** so that Windows knows the server (confirm the fingerprint):
   `ssh -i C:\path\to\key user@server`
   This must work without a password prompt. If the key has a passphrase, load it into the Windows ssh-agent first using `ssh-add`.
2. **Start `ServerTray.exe`.** On first start, `config.ini` opens: fill in `host`, `user` and, if needed, `key`, then save.
3. **Right-click the tray icon → "Reload configuration".**
4. Windows hides new icons behind the `^` arrow: drag the icon from there onto the taskbar.
5. Optional: right-click → "Start with Windows".

## Recommended: a dedicated monitoring user

ServerTray also works with `root` or your regular user, but it does not need their privileges. With a separate user and key, a stolen key does not give anyone root or your own account.

**1. Create a key on your PC** (PowerShell):

```powershell
ssh-keygen -t ed25519 -f $env:USERPROFILE\.ssh\server_monitor
```

If you leave the passphrase empty, ServerTray can connect right away, but anyone who gets hold of the key file can log in as this user. If you set one, load the key into the Windows ssh-agent using `ssh-add`.

**2. Show the public key** and copy the whole line:

```powershell
Get-Content $env:USERPROFILE\.ssh\server_monitor.pub
```

**3. Create the user on the server** (as root). Paste the copied line between the quotes in the first line:

```sh
KEY='ssh-ed25519 AAAA... you@pc'
useradd -m -s /bin/sh monitor
usermod -p '*' monitor
mkdir -p /home/monitor/.ssh
echo "restrict $KEY" > /home/monitor/.ssh/authorized_keys
chmod 700 /home/monitor/.ssh
chmod 600 /home/monitor/.ssh/authorized_keys
chown -R monitor: /home/monitor/.ssh
```

- `usermod -p '*'` disables password login for this user, the key still works.
- `restrict` blocks port forwarding, agent forwarding and interactive terminals for this key. Commands can still be run with the user's regular permissions.

**4. Test the login from your PC.** Confirm the fingerprint if asked. The command should print the server's uptime:

```powershell
ssh -i $env:USERPROFILE\.ssh\server_monitor monitor@server uptime
```

**5. Enter the user in `config.ini`** and choose "Reload configuration":

```ini
user = monitor
key = ~\.ssh\server_monitor
```

**If the login is denied:**

- `AllowUsers` or `AllowGroups` in `/etc/ssh/sshd_config` may restrict who can log in. Add `monitor` there and reload the SSH service.
- On systems with SELinux (RHEL, Rocky, AlmaLinux, Fedora), run `restorecon -R /home/monitor/.ssh`.

To remove the user including its home directory later, run `userdel -r monitor`.

## Icon

| Display | Meaning |
|---|---|
| Number | CPU load in percent |
| Green / yellow / red | highest value of CPU, RAM and disk (default thresholds: 75 / 90 %) |
| `–` | no metrics. Yellow: server is reachable but SSH fails (see the details window for the reason) |
| `!` red | server is unreachable |
| `?` gray | not configured, or your own internet is down |

## Good to know

- Nothing is installed on the server. A regular user without root privileges is sufficient, see [above](#recommended-a-dedicated-monitoring-user).
- An outage is only reported after two failed checks, typically after about 30 to 60 seconds.
- When a check fails, the app connects to 1.1.1.1 and 8.8.8.8 to see whether your own internet works. To turn this off, leave `internet_check =` empty.
- After SSH errors the app waits 30 seconds to 5 minutes so that tools like fail2ban do not block you. "Check now" retries immediately.
- The source code is in `src`. Rebuild with `build.cmd` (quit the app first).
