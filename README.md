# server-monitor

A small Windows tray app (`ServerTray.exe`) that shows CPU, RAM and disk usage of a Linux server via SSH and notifies you when it goes down.

<img src="docs/screenshot.png" width="320" alt="Details window with CPU, RAM and disk usage, CPU history, load, uptime and response time">

- **No agent:** nothing to install on the server, a regular SSH user is enough
- **At a glance:** CPU load as a number in the tray, color-coded by the highest value of CPU, RAM and disk
- **Details on click:** usage, CPU history, load, uptime and response time
- **Notifications:** outage, recovery and sustained high load, plus an optional website check

## Download

Get `ServerTray.exe` from the [latest release](https://github.com/enr-beck/server-monitor/releases/latest). The file is not code-signed, so Windows may show a warning on first start.

## Build

Run `build.cmd`. It only needs the C# compiler included in Windows.

Pushing a tag such as `v1.0.0` builds the app on GitHub and publishes it as a release.

## Usage

See [GUIDE.md](GUIDE.md) for setup and operation, including how to create a [dedicated monitoring user](GUIDE.md#recommended-a-dedicated-monitoring-user) without root privileges.

`config.ini` is created on first start and is deliberately not checked in.
