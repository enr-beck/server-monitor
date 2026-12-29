# server-monitor

A small Windows tray app (`ServerTray.exe`) that shows CPU, RAM and disk usage of a Linux server via SSH and notifies you when it goes down.

- **No agent:** nothing to install on the server, a regular SSH user is enough
- **At a glance:** CPU load as a number in the tray, color-coded by the highest value of CPU, RAM and disk
- **Details on click:** usage, CPU history, load, uptime and response time
- **Notifications:** outage, recovery and sustained high load, plus an optional website check

## Build

Run `build.cmd`. It only needs the C# compiler included in Windows.

## Usage

See [GUIDE.md](GUIDE.md) for setup and operation.

`config.ini` is created on first start and is deliberately not checked in.
