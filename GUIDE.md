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

## Icon

| Display | Meaning |
|---|---|
| Number | CPU load in percent |
| Green / yellow / red | highest value of CPU, RAM and disk (default thresholds: 75 / 90 %) |
| `–` | no metrics. Yellow: server is reachable but SSH fails (see the details window for the reason) |
| `!` red | server is unreachable |
| `?` gray | not configured, or your own internet is down |

## Good to know

- Nothing is installed on the server. A regular user without root privileges is sufficient.
- An outage is only reported after two failed checks, typically after about 30 to 60 seconds.
- When a check fails, the app connects to 1.1.1.1 and 8.8.8.8 to see whether your own internet works. To turn this off, leave `internet_check =` empty.
- After SSH errors the app waits 30 seconds to 5 minutes so that tools like fail2ban do not block you. "Check now" retries immediately.
- The source code is in `src`. Rebuild with `build.cmd` (quit the app first).
