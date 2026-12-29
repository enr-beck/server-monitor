// Monitoring logic without UI: configuration, SSH metrics, reachability, alarms.
// Deliberately C# 5, so the compiler included in Windows is sufficient.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ServerTray
{
    public class Config
    {
        public string Name = "Hetzner";
        public string Host = "";
        public int Port = 22;
        public string User = "";
        public string KeyPath = "";
        public string Url = "";
        public string Disk = "/";
        public int Interval = 10;
        public double Warn = 75, Critical = 90;
        public int AlarmMinutes = 5;
        public string InternetCheck = "1.1.1.1:443, 8.8.8.8:53";
        public string SshProgram = "";

        public const string Template =
@"# ServerTray - after saving, choose ""Reload configuration"" in the tray menu.
# Do not put passwords in here. Login uses your SSH key.

# Display name
name = Hetzner

# IP address or hostname of the server
host =
port = 22
user =

# Path to the private key. Empty = SSH defaults (~/.ssh, ssh-agent)
key =

# Optional: website to check as well, e.g. https://example.com
url =

# Monitored drive / mount point
disk = /

# Seconds between measurements (at least 5)
interval = 10

# Thresholds for yellow and red (percent)
warning = 75
critical = 90

# Notify when a value has been critical for this many minutes in a row
alarm_minutes = 5

# Cross-check whether your own internet works (only used when a check fails)
internet_check = 1.1.1.1:443, 8.8.8.8:53

# Optional: a different SSH client. Empty = the one included in Windows
ssh_program =
";


        public static Config Parse(string text)
        {
            var c = new Config();
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim().TrimStart('\uFEFF');
                int eq = line.IndexOf('=');
                if (line.StartsWith("#") || eq < 1) continue;
                string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                string v = line.Substring(eq + 1).Trim();
                switch (k)
                {
                    case "name": if (v != "") c.Name = v; break;
                    case "host": c.Host = v; break;
                    case "port": c.Port = (int)Num(k, v, 1, 65535, 22); break;
                    case "user": c.User = v; break;
                    case "key": c.KeyPath = Environment.ExpandEnvironmentVariables(v.Trim('"')); break;
                    case "url": c.Url = v; break;
                    case "disk": if (v != "") c.Disk = v; break;
                    case "interval": c.Interval = (int)Num(k, v, 5, 3600, 10); break;
                    case "warning": c.Warn = Num(k, v, 1, 100, 75); break;
                    case "critical": c.Critical = Num(k, v, 1, 100, 90); break;
                    case "alarm_minutes": c.AlarmMinutes = (int)Num(k, v, 1, 1440, 5); break;
                    case "internet_check": c.InternetCheck = v; break;
                    case "ssh_program": c.SshProgram = Environment.ExpandEnvironmentVariables(v.Trim('"')); break;
                }
            }
            if (c.KeyPath.StartsWith("~"))
                c.KeyPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + c.KeyPath.Substring(1);
            return c;
        }

        static double Num(string key, string v, double min, double max, double dflt)
        {
            if (v == "") return dflt;
            double d;
            if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) || d < min || d > max)
                throw new FormatException("\"" + key + "\" must be between " + min + " and " + max + ".");
            return d;
        }

        // Returns null if everything is fine, otherwise the reason.
        public string Problem()
        {
            if (Host == "") return "\"host\" is missing in the configuration.";
            if (User == "") return "\"user\" is missing in the configuration.";
            // Strict validation so that no value can be passed off as an ssh option.
            if (!Regex.IsMatch(Host, @"^[A-Za-z0-9][A-Za-z0-9.:\-]*$")) return "\"host\" is invalid.";
            if (!Regex.IsMatch(User, @"^[A-Za-z0-9_][A-Za-z0-9._\-]*$")) return "\"user\" is invalid.";
            if (!Regex.IsMatch(Disk, @"^/[A-Za-z0-9._/\-]*$")) return "\"disk\" is invalid.";
            if (KeyPath.Contains("\"")) return "\"key\" is invalid.";
            if (KeyPath != "" && !File.Exists(KeyPath)) return "SSH key not found: " + KeyPath;
            Uri u;
            if (Url != "" && (!Uri.TryCreate(Url, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https")))
                return "\"url\" must start with http:// or https://.";
            return null;
        }
    }

    public class Metrics
    {
        public double? Cpu;
        public double Ram, Disk;
        public double MemTotalKb, MemUsedKb, DiskTotalKb, DiskUsedKb;
        public double Load1, Load5, Load15, UptimeSeconds;
        public int Cores;
        public DateTime Time;
    }

    // Turns the lines printed by the remote script into metrics.
    public class MetricsParser
    {
        readonly Dictionary<string, string> block = new Dictionary<string, string>();
        double lastTotal = -1, lastIdle;

        // Returns metrics at the end of a block (END), otherwise null.
        public Metrics Feed(string line)
        {
            line = line.Trim();
            if (line == "BEGIN") { block.Clear(); return null; }
            if (line != "END")
            {
                int sp = line.IndexOf(' ');
                if (sp > 0) block[line.Substring(0, sp)] = line.Substring(sp + 1).Trim();
                return null;
            }
            if (!block.ContainsKey("cpu") || !block.ContainsKey("MemTotal:")) return null;
            var m = new Metrics { Time = DateTime.UtcNow };

            double[] cpu = Nums("cpu");
            double total = 0;
            // Only the first 8 fields: "guest" is already included in "user".
            for (int i = 0; i < cpu.Length && i < 8; i++) total += cpu[i];
            double idle = At(cpu, 3) + At(cpu, 4);
            if (lastTotal >= 0 && total > lastTotal)
                m.Cpu = Clamp(100.0 * (1 - (idle - lastIdle) / (total - lastTotal)));
            lastTotal = total; lastIdle = idle;

            m.MemTotalKb = At(Nums("MemTotal:"), 0);
            double avail = block.ContainsKey("MemAvailable:")
                ? At(Nums("MemAvailable:"), 0)
                : At(Nums("MemFree:"), 0) + At(Nums("Buffers:"), 0) + At(Nums("Cached:"), 0);
            m.MemUsedKb = Math.Max(0, m.MemTotalKb - avail);
            m.Ram = m.MemTotalKb > 0 ? Clamp(100 * m.MemUsedKb / m.MemTotalKb) : 0;

            double[] disk = Nums("disk"); // size, used, available
            m.DiskTotalKb = At(disk, 0); m.DiskUsedKb = At(disk, 1);
            double usable = m.DiskUsedKb + At(disk, 2); // like "df": excludes reserved blocks
            m.Disk = usable > 0 ? Clamp(100 * m.DiskUsedKb / usable) : 0;

            double[] load = Nums("load");
            m.Load1 = At(load, 0); m.Load5 = At(load, 1); m.Load15 = At(load, 2);
            m.UptimeSeconds = At(Nums("uptime"), 0);
            m.Cores = (int)At(Nums("cores"), 0);
            return m;
        }

        double[] Nums(string key)
        {
            string s;
            var r = new List<double>();
            if (!block.TryGetValue(key, out s)) return r.ToArray();
            foreach (string p in s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                double d;
                if (!double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) break;
                r.Add(d);
            }
            return r.ToArray();
        }
        static double At(double[] a, int i) { return i < a.Length ? a[i] : 0; }
        static double Clamp(double d) { return Math.Max(0, Math.Min(100, d)); }
    }

    public enum State { NotConfigured, Starting, Up, Degraded, Down, LocalOffline }

    public class Snapshot
    {
        public State State = State.Starting;
        public Metrics Metrics;          // null if there are no current values
        public string SshError;
        public int? LatencyMs;
        public bool? UrlOk;              // null = not checked
        public string UrlDetail = "";
        public DateTime? DownSince;
        public string ConfigProblem;
        public double[] CpuHistory = new double[0];
    }

    public class Notice
    {
        public string Title, Text;
        public bool Bad;
    }

    public class ServerMonitor : IDisposable
    {
        public readonly Config Cfg;
        public readonly ConcurrentQueue<Notice> Notices = new ConcurrentQueue<Notice>();
        const int HistorySize = 60;

        readonly object gate = new object();
        readonly Snapshot s = new Snapshot();
        readonly Queue<double> cpuHistory = new Queue<double>();
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly AutoResetEvent wakeCheck = new AutoResetEvent(false), wakeSsh = new AutoResetEvent(false);
        readonly Dictionary<string, DateTime> criticalSince = new Dictionary<string, DateTime>();
        readonly HashSet<string> alarmed = new HashSet<string>();
        Process ssh;
        int failures, urlFailures;
        bool urlAlarm;
        DateTime firstFailure, lastProbe = DateTime.MinValue, lastUrl = DateTime.MinValue;

        public ServerMonitor(Config cfg)
        {
            Cfg = cfg;
            s.ConfigProblem = cfg.Problem();
            if (s.ConfigProblem != null) s.State = State.NotConfigured;
        }

        public void Start()
        {
            if (s.ConfigProblem != null) return;
            new Thread(CheckLoop) { IsBackground = true, Name = "Reachability" }.Start();
            new Thread(SshLoop) { IsBackground = true, Name = "SSH" }.Start();
        }

        public void CheckNow()
        {
            lock (gate) { lastProbe = lastUrl = DateTime.MinValue; }
            wakeCheck.Set(); wakeSsh.Set();
        }

        public Snapshot Get()
        {
            lock (gate)
            {
                return new Snapshot
                {
                    State = s.State, Metrics = Fresh() ? s.Metrics : null, SshError = s.SshError,
                    LatencyMs = s.LatencyMs, UrlOk = s.UrlOk, UrlDetail = s.UrlDetail,
                    DownSince = s.DownSince, ConfigProblem = s.ConfigProblem, CpuHistory = cpuHistory.ToArray()
                };
            }
        }

        public void Dispose()
        {
            stop.Set();
            KillSsh();
        }

        void KillSsh()
        {
            lock (gate)
            {
                try { if (ssh != null && !ssh.HasExited) ssh.Kill(); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }

        bool Fresh()
        {
            return s.Metrics != null && (DateTime.UtcNow - s.Metrics.Time).TotalSeconds < Cfg.Interval * 1.5 + 5;
        }

        void Say(bool bad, string title, string text)
        {
            Notices.Enqueue(new Notice { Bad = bad, Title = title, Text = text });
        }

        // ---------- Reachability ----------

        void CheckLoop()
        {
            do
            {
                try { CheckOnce(); }
                catch (Exception ex) { lock (gate) s.UrlDetail = "Check failed: " + ex.Message; }
            }
            while (WaitHandle.WaitAny(new WaitHandle[] { stop, wakeCheck }, Cfg.Interval * 1000) != 0);
        }

        void CheckOnce()
        {
            bool fresh, probe, checkUrl;
            lock (gate)
            {
                fresh = Fresh();
                // Incoming metrics prove reachability. In that case probe the SSH port only
                // once a minute to avoid flooding the server log.
                probe = !fresh || (DateTime.UtcNow - lastProbe).TotalSeconds >= 60;
                checkUrl = Cfg.Url != "" &&
                    (urlFailures > 0 || (DateTime.UtcNow - lastUrl).TotalSeconds >= Math.Max(30, Cfg.Interval));
            }

            if (probe)
            {
                int? ms = TcpProbe(Cfg.Host, Cfg.Port, 5000);
                lock (gate) { lastProbe = DateTime.UtcNow; s.LatencyMs = ms; }
                if (ms != null || fresh) MarkUp();
                else MarkFailure();
            }
            else MarkUp();

            State st;
            lock (gate) st = s.State;
            if (Cfg.Url != "" && (st == State.Down || st == State.LocalOffline))
                lock (gate) { s.UrlOk = null; s.UrlDetail = "not checked"; }
            else if (checkUrl) CheckUrl();

            lock (gate)
            {
                if (s.State == State.Up || s.State == State.Degraded)
                    s.State = s.UrlOk == false || (s.SshError != null && !Fresh()) ? State.Degraded : State.Up;
            }
        }

        void MarkUp()
        {
            string back = null;
            lock (gate)
            {
                failures = 0;
                if (s.State == State.Down && s.DownSince != null)
                    back = Duration((DateTime.UtcNow - s.DownSince.Value).TotalSeconds);
                s.DownSince = null;
                if (s.State != State.Up && s.State != State.Degraded) { s.State = State.Up; wakeSsh.Set(); }
            }
            if (back != null) Say(false, Cfg.Name + " is reachable again", "Outage lasted " + back + ".");
        }

        void MarkFailure()
        {
            bool internet = InternetWorks();
            bool announce = false;
            lock (gate)
            {
                if (!internet)
                {
                    // No verdict on the server possible. An outage already reported stays in place.
                    failures = 0;
                    if (s.State != State.Down) s.State = State.LocalOffline;
                }
                else
                {
                    if (failures++ == 0) firstFailure = DateTime.UtcNow;
                    // Only the second failure counts, a single hiccup triggers nothing.
                    if (failures >= 2 && s.State != State.Down)
                    {
                        s.State = State.Down; s.DownSince = firstFailure; announce = true;
                    }
                }
            }
            if (announce)
            {
                KillSsh();
                Say(true, Cfg.Name + " is unreachable", Cfg.Host + ":" + Cfg.Port + " does not respond.");
            }
            else if (internet) { lock (gate) if (failures == 1) wakeSoon = true; }
            if (wakeSoon) { wakeSoon = false; if (!stop.WaitOne(3000)) wakeCheck.Set(); }
        }
        bool wakeSoon;

        bool InternetWorks()
        {
            bool any = false;
            foreach (string t in Cfg.InternetCheck.Split(','))
            {
                string[] p = t.Trim().Split(':');
                int port;
                if (p.Length != 2 || !int.TryParse(p[1], out port)) continue;
                any = true;
                if (TcpProbe(p[0], port, 3000) != null) return true;
            }
            return !any; // without a cross-check every failure counts as a server outage
        }

        public static int? TcpProbe(string host, int port, int timeoutMs)
        {
            try
            {
                IPAddress ip;
                IPAddress[] ips = IPAddress.TryParse(host, out ip) ? new[] { ip } : Dns.GetHostAddresses(host);
                foreach (IPAddress a in ips)
                    using (var c = new TcpClient(a.AddressFamily))
                    {
                        var w = Stopwatch.StartNew();
                        try
                        {
                            IAsyncResult r = c.BeginConnect(a, port, null, null);
                            if (!r.AsyncWaitHandle.WaitOne(timeoutMs)) continue;
                            c.EndConnect(r);
                            return (int)Math.Max(1, w.ElapsedMilliseconds);
                        }
                        catch (SocketException) { }
                    }
            }
            catch (SocketException) { }
            return null;
        }

        void CheckUrl()
        {
            bool ok = false; string detail;
            var w = Stopwatch.StartNew();
            try
            {
                var rq = (HttpWebRequest)WebRequest.Create(Cfg.Url);
                rq.Timeout = 10000; rq.KeepAlive = false; rq.UserAgent = "ServerTray";
                using (var rs = (HttpWebResponse)rq.GetResponse())
                {
                    ok = true;
                    detail = "HTTP " + (int)rs.StatusCode + ", " + w.ElapsedMilliseconds + " ms";
                }
            }
            catch (WebException ex)
            {
                var rs = ex.Response as HttpWebResponse;
                if (rs != null) { detail = "HTTP " + (int)rs.StatusCode; rs.Close(); }
                else if (ex.Status == WebExceptionStatus.TrustFailure) detail = "invalid certificate";
                else if (ex.Status == WebExceptionStatus.Timeout) detail = "timed out";
                else if (ex.Status == WebExceptionStatus.NameResolutionFailure) detail = "name not resolvable";
                else detail = "no connection";
            }
            // Errors without working internet say nothing about the website.
            if (!ok && !detail.StartsWith("HTTP") && !InternetWorks())
            {
                lock (gate) { s.UrlOk = null; s.UrlDetail = "not checked"; }
                return;
            }
            bool sayDown = false, sayUp = false;
            lock (gate)
            {
                lastUrl = DateTime.UtcNow; s.UrlDetail = detail;
                if (ok) { urlFailures = 0; s.UrlOk = true; sayUp = urlAlarm; urlAlarm = false; }
                else if (++urlFailures >= 2) { s.UrlOk = false; sayDown = !urlAlarm; urlAlarm = true; }
            }
            if (sayDown) Say(true, Cfg.Name + ": website is down", Cfg.Url + " – " + detail);
            if (sayUp) Say(false, Cfg.Name + ": website is back", Cfg.Url + " – " + detail);
        }

        // ---------- Metrics via SSH ----------

        // One permanent session instead of one login per measurement. If the connection drops,
        // "echo" fails and the script on the server exits by itself.
        public static string RemoteScript(Config c)
        {
            return ("\nLC_ALL=C; export LC_ALL\n" +
                "wait=1\n" +
                "while :; do\n" +
                "  echo BEGIN || exit 0\n" +
                "  head -n 1 /proc/stat\n" +
                "  grep -E '^(MemTotal|MemFree|MemAvailable|Buffers|Cached):' /proc/meminfo\n" +
                "  echo \"load $(cat /proc/loadavg)\"\n" +
                "  echo \"uptime $(cat /proc/uptime)\"\n" +
                "  echo \"cores $(nproc 2>/dev/null || grep -c ^processor /proc/cpuinfo)\"\n" +
                "  echo \"disk $(df -P -k " + c.Disk + " | tail -n 1 | sed 's/^.* \\([0-9][0-9]*  *[0-9][0-9]*  *[0-9][0-9]*\\)  *[0-9][0-9]*% .*$/\\1/')\"\n" +
                "  echo END || exit 0\n" +
                "  sleep $wait || exit 0\n" +
                "  wait=" + c.Interval + "\n" +
                "done\n").Replace("\r", "");
        }

        void SshLoop()
        {
            int delay = 0;
            while (true)
            {
                if (delay > 0 && WaitHandle.WaitAny(new WaitHandle[] { stop, wakeSsh }, delay * 1000) == 0) return;
                if (stop.WaitOne(0)) return;
                State st;
                lock (gate) st = s.State;
                if (st == State.Down || st == State.LocalOffline || st == State.Starting) { delay = 2; continue; }

                bool gotData = false; string error;
                try { error = RunSsh(ref gotData); }
                catch (System.ComponentModel.Win32Exception ex) { error = "SSH client does not start: " + ex.Message; }
                catch (IOException) { error = "SSH connection lost"; }
                if (stop.WaitOne(0)) return;
                lock (gate) s.SshError = error;
                // Back off on errors, otherwise fail2ban or similar may block our own IP.
                delay = gotData ? 5 : Math.Min(300, Math.Max(30, delay * 2));
            }
        }

        string RunSsh(ref bool gotData)
        {
            string exe = Cfg.SshProgram;
            if (exe == "")
            {
                exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"OpenSSH\ssh.exe");
                if (!File.Exists(exe)) exe = "ssh.exe";
            }
            string args = "-T -o BatchMode=yes -o ConnectTimeout=10 -o ServerAliveInterval=10 -o ServerAliveCountMax=2 " +
                "-o ClearAllForwardings=yes -p " + Cfg.Port +
                (Cfg.KeyPath != "" ? " -o IdentitiesOnly=yes -i \"" + Cfg.KeyPath + "\"" : "") +
                " -l " + Cfg.User + " " + Cfg.Host + " \"sh -s\"";
            var err = new StringBuilder();
            using (var p = new Process())
            {
                p.StartInfo = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                p.ErrorDataReceived += delegate(object o, DataReceivedEventArgs e)
                {
                    if (e.Data != null) lock (err) if (err.Length < 8000) err.AppendLine(e.Data);
                };
                lock (gate)
                {
                    if (stop.WaitOne(0)) return null;
                    p.Start(); ssh = p;
                }
                try
                {
                    p.BeginErrorReadLine();
                    byte[] script = Encoding.ASCII.GetBytes(RemoteScript(Cfg));
                    try
                    {
                        p.StandardInput.BaseStream.Write(script, 0, script.Length);
                        p.StandardInput.Close();
                    }
                    catch (IOException) { } // ssh has already exited, the reason is in stderr

                    var parser = new MetricsParser();
                    string line;
                    while ((line = p.StandardOutput.ReadLine()) != null)
                    {
                        Metrics m = parser.Feed(line);
                        if (m == null) continue;
                        gotData = true;
                        Accept(m);
                    }
                    p.WaitForExit();
                }
                finally
                {
                    KillSsh();
                    lock (gate) ssh = null;
                }
            }
            lock (err) return ExplainSshError(err.ToString());
        }

        public static string ExplainSshError(string e)
        {
            if (e.Contains("IDENTIFICATION HAS CHANGED"))
                return "The server's host key has changed! Accept it only after verifying.";
            if (e.Contains("Host key verification failed")) return "Server not known yet: connect once via ssh in a terminal";
            if (e.Contains("UNPROTECTED PRIVATE KEY")) return "Key file is readable by others, restrict its permissions";
            if (e.Contains("Permission denied")) return "SSH login denied: check user, key or passphrase";
            if (e.Contains("timed out")) return "SSH timed out";
            string[] lines = e.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return lines.Length == 0 ? "SSH connection closed" : "SSH: " + lines[lines.Length - 1];
        }

        void Accept(Metrics m)
        {
            lock (gate)
            {
                s.Metrics = m; s.SshError = null;
                if (m.Cpu != null)
                {
                    cpuHistory.Enqueue(m.Cpu.Value);
                    while (cpuHistory.Count > HistorySize) cpuHistory.Dequeue();
                }
            }
            if (m.Cpu != null) Alarm("CPU", m.Cpu.Value, m.Time);
            Alarm("RAM", m.Ram, m.Time);
            Alarm("Disk", m.Disk, m.Time);
        }

        // Notifies once after a sustained critical value. Re-arms only 5 points below the limit.
        public void Alarm(string what, double value, DateTime now)
        {
            if (value >= Cfg.Critical)
            {
                if (!criticalSince.ContainsKey(what)) criticalSince[what] = now;
                if ((now - criticalSince[what]).TotalMinutes >= Cfg.AlarmMinutes && alarmed.Add(what))
                    Say(true, Cfg.Name + ": " + what + " at " + Math.Round(value) + " %",
                        "For at least " + Cfg.AlarmMinutes + " min above " + Cfg.Critical + " %.");
            }
            else
            {
                criticalSince.Remove(what);
                if (value < Cfg.Critical - 5) alarmed.Remove(what);
            }
        }

        public static string Duration(double sec)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, sec));
            if (t.TotalDays >= 1) return (int)t.TotalDays + " d " + t.Hours + " h";
            if (t.TotalHours >= 1) return (int)t.TotalHours + " h " + t.Minutes + " min";
            if (t.TotalMinutes >= 1) return (int)t.TotalMinutes + " min";
            return (int)t.TotalSeconds + " s";
        }
    }
}
