using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace InternetUsageViewer
{
    public sealed class DailyRecord
    {
        public string Date { get; set; }
        public long SentBytes { get; set; }
        public long RecvBytes { get; set; }
        public double DurationSec { get; set; }
        public List<string> Sources { get; set; }
        public string Origin { get; set; }

        public DailyRecord()
        {
            Sources = new List<string>();
            Origin = "live";
        }

        public long TotalBytes
        {
            get { return SentBytes + RecvBytes; }
        }
    }

    public sealed class AppRecord
    {
        public string DisplayName { get; set; }
        public string AttributionId { get; set; }
        public long SentBytes { get; set; }
        public long RecvBytes { get; set; }
        public List<string> Sources { get; set; }
        public bool IsUnattributedDelta { get; set; }

        public AppRecord()
        {
            Sources = new List<string>();
        }

        public long TotalBytes
        {
            get { return SentBytes + RecvBytes; }
        }
    }

    public sealed class ProfileMeta
    {
        public string SourceKey { get; set; }
        public string Name { get; set; }
        public string AdapterType { get; set; }
        public string AdapterId { get; set; }
        public string Connectivity { get; set; }
    }

    public sealed class ProfileReport
    {
        public ProfileMeta Meta { get; set; }
        public long SentBytes { get; set; }
        public long RecvBytes { get; set; }
        public double DurationSec { get; set; }
        public long UnattributedSent { get; set; }
        public long UnattributedRecv { get; set; }

        public long TotalBytes
        {
            get { return SentBytes + RecvBytes; }
        }
    }

    public sealed class AdapterInfo
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string Status { get; set; }
        public string Guid { get; set; }
    }

    public sealed class UsageReport
    {
        public DateTime FirstDay { get; set; }
        public DateTime LastDay { get; set; }
        public string QueryStartIso { get; set; }
        public string QueryEndIso { get; set; }
        public List<ProfileReport> Profiles { get; set; }
        public List<ProfileReport> AllAvailableProfiles { get; set; }
        public List<DailyRecord> DailyTotals { get; set; }
        public List<AppRecord> AppTotals { get; set; }
        public List<AdapterInfo> Adapters { get; set; }
        public string DusmStatus { get; set; }
        public bool SupportsApps { get; set; }
        public List<string> SelectedSourceKeys { get; set; }
        public string VaultEarliestDate { get; set; }
        public string VaultLatestDate { get; set; }
        public int VaultTotalDays { get; set; }

        public UsageReport()
        {
            Profiles = new List<ProfileReport>();
            AllAvailableProfiles = new List<ProfileReport>();
            DailyTotals = new List<DailyRecord>();
            AppTotals = new List<AppRecord>();
            Adapters = new List<AdapterInfo>();
            DusmStatus = "Unknown";
        }

        public long TotalSentBytes
        {
            get
            {
                long sum = 0;
                for (int i = 0; i < Profiles.Count; i++)
                {
                    sum += Profiles[i].SentBytes;
                }
                return sum;
            }
        }

        public long TotalRecvBytes
        {
            get
            {
                long sum = 0;
                for (int i = 0; i < Profiles.Count; i++)
                {
                    sum += Profiles[i].RecvBytes;
                }
                return sum;
            }
        }

        public long TotalBytes
        {
            get { return TotalSentBytes + TotalRecvBytes; }
        }

        public bool IsFiltered
        {
            get { return SelectedSourceKeys != null; }
        }

        public string SourceFilterLabel()
        {
            int avail = AllAvailableProfiles.Count > 0 ? AllAvailableProfiles.Count : Profiles.Count;
            if (!IsFiltered)
            {
                return avail > 0 ? string.Format("All ({0} active)", avail) : "All";
            }
            if (Profiles.Count == 0)
            {
                return string.Format("None selected (0 of {0})", avail);
            }
            List<string> names = new List<string>();
            for (int i = 0; i < Profiles.Count; i++)
            {
                names.Add(Profiles[i].Meta.Name);
            }
            string joined = string.Join(", ", names.ToArray());
            if (Profiles.Count == 1)
            {
                return joined;
            }
            return string.Format("{0} ({1} of {2})", joined, Profiles.Count, avail);
        }
    }

    public static class UsageFormatter
    {
        public const double GIB = 1024.0 * 1024.0 * 1024.0;
        public const double MIB = 1024.0 * 1024.0;
        public const double KIB = 1024.0;
        public const double GB_DEC = 1000000000.0;
        public const double MB_DEC = 1000000.0;

        private static readonly Dictionary<int, string> IanaLabels = new Dictionary<int, string>
        {
            { 6, "Ethernet" },
            { 23, "PPP / Dial-up" },
            { 24, "Loopback" },
            { 71, "Wi-Fi" },
            { 131, "Tunnel / VPN" },
            { 243, "Mobile Broadband (3GPP)" },
            { 244, "Mobile Broadband (3GPP2)" }
        };

        private static readonly Dictionary<string, string> FriendlyApps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "msedge.exe", "Microsoft Edge" },
            { "chrome.exe", "Google Chrome" },
            { "brave.exe", "Brave Browser" },
            { "firefox.exe", "Mozilla Firefox" },
            { "opera.exe", "Opera Browser" },
            { "code.exe", "VS Code" },
            { "language_server.exe", "Antigravity Language Server" },
            { "antigravity.exe", "Antigravity" },
            { "telegram.exe", "Telegram Desktop" },
            { "fdm.exe", "Free Download Manager" },
            { "onedrive.exe", "Microsoft OneDrive" },
            { "onedrive.sync.service.exe", "OneDrive Sync Service" },
            { "unity.exe", "Unity Editor" },
            { "unity hub.exe", "Unity Hub" },
            { "discord.exe", "Discord" },
            { "steam.exe", "Steam" },
            { "spotify.exe", "Spotify" },
            { "whatsapp.exe", "WhatsApp" },
            { "curl.exe", "cURL" },
            { "ssh.exe", "OpenSSH Client" },
            { "git-remote-https.exe", "Git (HTTPS)" },
            { "explorer.exe", "Windows Explorer" },
            { "svchost.exe", "Windows Service Host" }
        };

        public static string MakeSourceKey(string name, string adapterType, string adapterId)
        {
            return string.Format("{0}||{1}||{2}", name ?? string.Empty, adapterType ?? string.Empty, adapterId ?? string.Empty);
        }

        public static string ResolveAdapterType(int ianaType, bool isWlan, bool isWwan)
        {
            if (isWlan || ianaType == 71)
            {
                return "Wi-Fi";
            }
            if (isWwan || ianaType == 243 || ianaType == 244)
            {
                return "Cellular";
            }
            string label;
            if (IanaLabels.TryGetValue(ianaType, out label))
            {
                return label;
            }
            return ianaType != 0 ? string.Format("Other ({0})", ianaType) : "Unknown";
        }

        public static string ResolveFriendlyAppName(string rawName, string attributionId)
        {
            string cleanedName = (rawName ?? string.Empty).Trim();
            string cleanedId = (attributionId ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(cleanedName))
            {
                return cleanedName;
            }
            if (string.IsNullOrEmpty(cleanedId))
            {
                return "System / Unattributed";
            }

            if (cleanedId.IndexOf('\\') >= 0 || cleanedId.IndexOf('/') >= 0)
            {
                string norm = cleanedId.Replace('/', '\\');
                string[] parts = norm.Split(new char[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0)
                {
                    string exe = parts[parts.Length - 1];
                    string friendly;
                    if (FriendlyApps.TryGetValue(exe, out friendly))
                    {
                        return friendly;
                    }
                    if (parts.Length >= 2)
                    {
                        string parent = parts[parts.Length - 2];
                        string pl = parent.ToLowerInvariant();
                        if ((pl == "bin" || pl == "application" || pl == "resources" || pl == "system32" || pl == "x64") && parts.Length >= 3)
                        {
                            return string.Format("{0} ({1})", exe, parts[parts.Length - 3]);
                        }
                        return string.Format("{0} ({1})", exe, parent);
                    }
                    return exe;
                }
            }

            int underscore = cleanedId.IndexOf('_');
            if (underscore > 0)
            {
                return cleanedId.Substring(0, underscore);
            }
            string direct;
            if (FriendlyApps.TryGetValue(cleanedId, out direct))
            {
                return direct;
            }
            return cleanedId;
        }

        public static string FormatBinary(long bytes)
        {
            if (bytes < 1024L)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:N0} B", bytes);
            }
            if (bytes < 1024L * 1024L)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:F2} KB", bytes / KIB);
            }
            if (bytes < 1024L * 1024L * 1024L)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:F2} MB", bytes / MIB);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:F2} GiB", bytes / GIB);
        }

        public static string FormatDecimal(long bytes)
        {
            if (bytes < 1000L)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:N0} B", bytes);
            }
            if (bytes < 1000000L)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:F2} kB", bytes / 1000.0);
            }
            if (bytes < 1000000000L)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:F2} MB", bytes / MB_DEC);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:F2} GB", bytes / GB_DEC);
        }

        public static string FormatByMode(long bytes, string mode)
        {
            if (mode == "binary")
            {
                return FormatBinary(bytes);
            }
            if (mode == "decimal")
            {
                return FormatDecimal(bytes);
            }
            return string.Format("{0} ({1})", FormatBinary(bytes), FormatDecimal(bytes));
        }

        public static string FormatDuration(double seconds)
        {
            long totalSec = (long)Math.Max(0, Math.Round(seconds));
            if (totalSec == 0)
            {
                return "—";
            }
            long days = totalSec / 86400;
            long rem = totalSec % 86400;
            long hours = rem / 3600;
            rem = rem % 3600;
            long mins = rem / 60;
            long secs = rem % 60;
            if (days > 0)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}d {1:D2}h {2:D2}m", days, hours, mins);
            }
            if (hours > 0)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}h {1:D2}m", hours, mins);
            }
            if (mins > 0)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}m {1:D2}s", mins, secs);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0}s", secs);
        }

        public static string FormatSummaryText(UsageReport report, string unitMode)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(string.Format(
                "Internet Usage Report: {0:yyyy-MM-dd} to {1:yyyy-MM-dd}",
                report.FirstDay,
                report.LastDay));
            sb.AppendLine(string.Format("Sources: {0}", report.SourceFilterLabel()));
            if (!string.IsNullOrEmpty(report.VaultEarliestDate))
            {
                sb.AppendLine(string.Format(
                    "Local Vault Coverage: {0} to {1} ({2} days)",
                    report.VaultEarliestDate,
                    report.VaultLatestDate,
                    report.VaultTotalDays));
            }
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "Total Used: {0} ({1:N0} B)",
                FormatByMode(report.TotalBytes, unitMode),
                report.TotalBytes));
            sb.AppendLine(string.Format("  Uploaded (Sent):     {0}", FormatByMode(report.TotalSentBytes, unitMode)));
            sb.AppendLine(string.Format("  Downloaded (Recv):   {0}", FormatByMode(report.TotalRecvBytes, unitMode)));

            if (report.Profiles.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("By Internet Source:");
                for (int i = 0; i < report.Profiles.Count; i++)
                {
                    ProfileReport p = report.Profiles[i];
                    sb.AppendLine(string.Format(
                        "  - {0} [{1}]: {2} (Sent: {3} | Recv: {4})",
                        p.Meta.Name,
                        p.Meta.AdapterType,
                        FormatByMode(p.TotalBytes, unitMode),
                        FormatByMode(p.SentBytes, unitMode),
                        FormatByMode(p.RecvBytes, unitMode)));
                }
            }
            return sb.ToString().TrimEnd();
        }

        private static string CsvEscape(string value)
        {
            string s = value ?? string.Empty;
            if (s.IndexOfAny(new char[] { ',', '"', '\r', '\n' }) >= 0)
            {
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            }
            return s;
        }

        public static void ExportCsv(UsageReport report, string destPath)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(string.Format("Report Range,{0:yyyy-MM-dd} to {1:yyyy-MM-dd}", report.FirstDay, report.LastDay));
            sb.AppendLine(string.Format("Exact Window,{0} -> {1}", CsvEscape(report.QueryStartIso), CsvEscape(report.QueryEndIso)));
            sb.AppendLine(string.Format("Sources Filter,{0}", CsvEscape(report.SourceFilterLabel())));
            if (!string.IsNullOrEmpty(report.VaultEarliestDate))
            {
                sb.AppendLine(string.Format("Vault Coverage,{0} to {1} ({2} days)", report.VaultEarliestDate, report.VaultLatestDate, report.VaultTotalDays));
            }
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "Grand Total,{0} B,{1:F4} GiB (Windows),{2:F4} GB (ISP)",
                report.TotalBytes,
                report.TotalBytes / GIB,
                report.TotalBytes / GB_DEC));
            sb.AppendLine();

            sb.AppendLine("=== BY INTERNET SOURCE ===");
            sb.AppendLine("Source,Type,Sent (B),Received (B),Total (B),Total (GiB),Total (ISP GB),Connected Duration");
            for (int i = 0; i < report.Profiles.Count; i++)
            {
                ProfileReport p = report.Profiles[i];
                sb.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3},{4},{5:F4},{6:F4},{7}",
                    CsvEscape(p.Meta.Name),
                    CsvEscape(p.Meta.AdapterType),
                    p.SentBytes,
                    p.RecvBytes,
                    p.TotalBytes,
                    p.TotalBytes / GIB,
                    p.TotalBytes / GB_DEC,
                    CsvEscape(FormatDuration(p.DurationSec))));
            }
            sb.AppendLine();

            sb.AppendLine("=== DAILY BREAKDOWN ===");
            sb.AppendLine("Date,Origin,Sources,Sent (B),Received (B),Total (B),Total (GiB),Total (ISP GB)");
            for (int i = 0; i < report.DailyTotals.Count; i++)
            {
                DailyRecord d = report.DailyTotals[i];
                sb.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3},{4},{5},{6:F4},{7:F4}",
                    CsvEscape(d.Date),
                    CsvEscape(d.Origin),
                    CsvEscape(string.Join(", ", d.Sources.ToArray())),
                    d.SentBytes,
                    d.RecvBytes,
                    d.TotalBytes,
                    d.TotalBytes / GIB,
                    d.TotalBytes / GB_DEC));
            }
            sb.AppendLine();

            sb.AppendLine("=== TOP APPS ===");
            sb.AppendLine("Application,Sources,Sent (B),Received (B),Total (B),Total (GiB),Total (ISP GB),Attribution ID");
            for (int i = 0; i < report.AppTotals.Count; i++)
            {
                AppRecord a = report.AppTotals[i];
                sb.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3},{4},{5:F4},{6:F4},{7}",
                    CsvEscape(a.DisplayName),
                    CsvEscape(string.Join(", ", a.Sources.ToArray())),
                    a.SentBytes,
                    a.RecvBytes,
                    a.TotalBytes,
                    a.TotalBytes / GIB,
                    a.TotalBytes / GB_DEC,
                    CsvEscape(a.AttributionId)));
            }

            File.WriteAllText(destPath, sb.ToString(), new UTF8Encoding(true));
        }
    }
}
