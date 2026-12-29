# ServerTray

Zeigt die Auslastung eines Linux-Servers als Tray-Icon und meldet Ausfälle.

## Einrichten

1. **Einmal im Terminal verbinden**, damit Windows den Server kennt (Fingerabdruck bestätigen):
   `ssh -i C:\Pfad\zum\key benutzer@server`
   Das muss ohne Passwortabfrage klappen. Hat der Key eine Passphrase, vorher per `ssh-add` in den Windows-ssh-agent laden.
2. **`ServerTray.exe` starten.** Beim ersten Start öffnet sich `config.ini`: `host`, `benutzer` und bei Bedarf `key` eintragen, speichern.
3. **Rechtsklick auf das Tray-Icon → „Konfiguration neu laden“.**
4. Windows versteckt neue Icons hinter dem Pfeil `^`: Icon von dort auf die Taskleiste ziehen.
5. Optional: Rechtsklick → „Mit Windows starten“.

## Icon

| Anzeige | Bedeutung |
|---|---|
| Zahl | CPU-Last in Prozent |
| Grün / Gelb / Rot | höchster Wert aus CPU, RAM und Festplatte (Grenzen: 75 / 90 %) |
| `–` | keine Messwerte. Gelb: Server erreichbar, SSH klappt nicht (Grund im Detailfenster) |
| `!` rot | Server nicht erreichbar |
| `?` grau | nicht eingerichtet oder eigenes Internet gestört |

## Gut zu wissen

- Auf dem Server wird nichts installiert. Ein normaler Benutzer ohne Root-Rechte genügt.
- Ein Ausfall wird erst nach zwei Fehlversuchen gemeldet, typischerweise nach etwa 30 bis 60 Sekunden.
- Bei einem Ausfall testet die App per Verbindung zu 1.1.1.1 und 8.8.8.8, ob dein Internet geht. Abschalten: `internet_check =` leer lassen.
- Nach SSH-Fehlern wartet die App 30 Sekunden bis 5 Minuten, damit z. B. fail2ban dich nicht sperrt. „Jetzt prüfen“ versucht es sofort.
- Quellcode liegt in `src`, neu bauen mit `build.cmd` (App vorher beenden).
