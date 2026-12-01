using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace InternetUsageViewer
{
    public sealed class StoredDailyEntry
    {
        public string SourceKey { get; set; }
        public string Date { get; set; }
        public long SentBytes { get; set; }
        public long RecvBytes { get; set; }
        public double DurationSec { get; set; }
        public string Origin { get; set; }
    }

    public sealed class StoredAppEntry
    {
        public string SourceKey { get; set; }
        public string SourceName { get; set; }
        public string DisplayName { get; set; }
        public string AttributionId { get; set; }
        public long SentBytes { get; set; }
        public long RecvBytes { get; set; }
    }

    public sealed class HistoryVaultData
    {
        public int SchemaVersion { get; set; }
        public string LastFullSyncUtc { get; set; }
        public Dictionary<string, ProfileMeta> Profiles { get; set; }
        public Dictionary<string, StoredDailyEntry> DailyEntries { get; set; }
        public List<string> IdleProfileKeys { get; set; }

        public HistoryVaultData()
        {
            SchemaVersion = 1;
            Profiles = new Dictionary<string, ProfileMeta>();
            DailyEntries = new Dictionary<string, StoredDailyEntry>();
            IdleProfileKeys = new List<string>();
        }
    }

    public sealed class LiveSyncProfile
    {
        public ProfileMeta Meta { get; set; }
        public long TotalSent60d { get; set; }
        public long TotalRecv60d { get; set; }
        public double TotalDuration60d { get; set; }
        public List<StoredDailyEntry> Daily { get; set; }

        public LiveSyncProfile()
        {
            Daily = new List<StoredDailyEntry>();
        }
    }

    public sealed class LiveSyncResult
    {
        public string QueryStartIso { get; set; }
        public string QueryEndIso { get; set; }
        public string DusmStatus { get; set; }
        public bool SupportsApps { get; set; }
        public int ProfilesTotal { get; set; }
        public List<LiveSyncProfile> ActiveProfiles { get; set; }
        public List<string> ScannedIdleKeys { get; set; }
        public List<AdapterInfo> Adapters { get; set; }

        public LiveSyncResult()
        {
            ActiveProfiles = new List<LiveSyncProfile>();
            ScannedIdleKeys = new List<string>();
            Adapters = new List<AdapterInfo>();
            DusmStatus = "Unknown";
        }
    }

    public sealed class HistoryVault
    {
        private readonly string _vaultPath;

        public HistoryVault(string customPath)
        {
            if (!string.IsNullOrEmpty(customPath))
            {
                _vaultPath = customPath;
            }
            else
            {
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                _vaultPath = Path.Combine(localApp, "InternetUsageViewer", "history_v1.json");
            }
        }

        public string VaultPath
        {
            get { return _vaultPath; }
        }

        public HistoryVaultData Load()
        {
            try
            {
                if (!File.Exists(_vaultPath))
                {
                    return new HistoryVaultData();
                }
                string json = File.ReadAllText(_vaultPath);
                if (string.IsNullOrEmpty(json))
                {
                    return new HistoryVaultData();
                }
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = int.MaxValue;
                HistoryVaultData data = ser.Deserialize<HistoryVaultData>(json);
                if (data == null)
                {
                    return new HistoryVaultData();
                }
                if (data.Profiles == null) data.Profiles = new Dictionary<string, ProfileMeta>();
                if (data.DailyEntries == null) data.DailyEntries = new Dictionary<string, StoredDailyEntry>();
                if (data.IdleProfileKeys == null) data.IdleProfileKeys = new List<string>();
                return data;
            }
            catch
            {
                return new HistoryVaultData();
            }
        }

        public void Save(HistoryVaultData data)
        {
            string dir = Path.GetDirectoryName(_vaultPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            string json = ser.Serialize(data);

            string tmp = _vaultPath + ".tmp";
            File.WriteAllText(tmp, json);
            if (File.Exists(_vaultPath))
            {
                try
                {
                    File.Replace(tmp, _vaultPath, null);
                    return;
                }
                catch
                {
                    File.Delete(_vaultPath);
                }
            }
            File.Move(tmp, _vaultPath);
        }

        public static void MergeLiveSync(HistoryVaultData vault, LiveSyncResult sync, bool isFullSweep)
        {
            DateTime cutoffLive = DateTime.Now.Date.AddDays(-59);
            string cutoffStr = cutoffLive.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            // Demote older entries beyond the live 60-day SRUM window to "archived"
            foreach (KeyValuePair<string, StoredDailyEntry> kv in vault.DailyEntries)
            {
                if (kv.Value != null && string.CompareOrdinal(kv.Value.Date, cutoffStr) < 0)
                {
                    kv.Value.Origin = "archived";
                }
            }

            for (int i = 0; i < sync.ActiveProfiles.Count; i++)
            {
                LiveSyncProfile lp = sync.ActiveProfiles[i];
                if (lp.Meta == null || string.IsNullOrEmpty(lp.Meta.SourceKey))
                {
                    continue;
                }
                vault.Profiles[lp.Meta.SourceKey] = lp.Meta;
                vault.IdleProfileKeys.Remove(lp.Meta.SourceKey);

                for (int j = 0; j < lp.Daily.Count; j++)
                {
                    StoredDailyEntry de = lp.Daily[j];
                    if (de == null || string.IsNullOrEmpty(de.Date))
                    {
                        continue;
                    }
                    de.SourceKey = lp.Meta.SourceKey;
                    if (string.IsNullOrEmpty(de.Origin))
                    {
                        de.Origin = string.CompareOrdinal(de.Date, cutoffStr) < 0 ? "archived" : "live";
                    }
                    string entryKey = lp.Meta.SourceKey + "|" + de.Date;
                    vault.DailyEntries[entryKey] = de;
                }
            }

            if (isFullSweep)
            {
                vault.LastFullSyncUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                HashSet<string> idleSet = new HashSet<string>(vault.IdleProfileKeys);
                for (int i = 0; i < sync.ScannedIdleKeys.Count; i++)
                {
                    idleSet.Add(sync.ScannedIdleKeys[i]);
                }
                vault.IdleProfileKeys = new List<string>(idleSet);
            }
        }
    }

    public static class UsageAggregator
    {
        public static void GetVaultCoverage(HistoryVaultData vault, out string earliest, out string latest, out int uniqueDays)
        {
            earliest = string.Empty;
            latest = string.Empty;
            HashSet<string> days = new HashSet<string>();
            if (vault != null && vault.DailyEntries != null)
            {
                foreach (StoredDailyEntry entry in vault.DailyEntries.Values)
                {
                    if (entry == null || string.IsNullOrEmpty(entry.Date)) continue;
                    if ((entry.SentBytes + entry.RecvBytes) <= 0) continue;
                    days.Add(entry.Date);
                    if (string.IsNullOrEmpty(earliest) || string.CompareOrdinal(entry.Date, earliest) < 0)
                    {
                        earliest = entry.Date;
                    }
                    if (string.IsNullOrEmpty(latest) || string.CompareOrdinal(entry.Date, latest) > 0)
                    {
                        latest = entry.Date;
                    }
                }
            }
            uniqueDays = days.Count;
        }

        public static UsageReport BuildReportFromVault(
            HistoryVaultData vault,
            DateTime firstDay,
            DateTime lastDay,
            HashSet<string> selectedKeys,
            List<AppRecord> liveAppsForRange,
            bool supportsApps,
            List<AdapterInfo> adapters,
            string dusmStatus,
            string queryStartIso,
            string queryEndIso)
        {
            UsageReport report = new UsageReport();
            report.FirstDay = firstDay.Date;
            report.LastDay = lastDay.Date;
            report.QueryStartIso = string.IsNullOrEmpty(queryStartIso)
                ? firstDay.Date.ToString("yyyy-MM-dd 00:00", CultureInfo.InvariantCulture)
                : queryStartIso;
            report.QueryEndIso = string.IsNullOrEmpty(queryEndIso)
                ? lastDay.Date.ToString("yyyy-MM-dd 23:59", CultureInfo.InvariantCulture)
                : queryEndIso;
            report.SupportsApps = supportsApps;
            report.DusmStatus = string.IsNullOrEmpty(dusmStatus) ? "Unknown" : dusmStatus;
            if (adapters != null)
            {
                report.Adapters.AddRange(adapters);
            }

            string earliest, latest;
            int totalVaultDays;
            GetVaultCoverage(vault, out earliest, out latest, out totalVaultDays);
            report.VaultEarliestDate = earliest;
            report.VaultLatestDate = latest;
            report.VaultTotalDays = totalVaultDays;

            string startStr = firstDay.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string endStr = lastDay.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            // Accumulate per-profile totals across the requested date range
            Dictionary<string, ProfileReport> profileTotals = new Dictionary<string, ProfileReport>();
            List<StoredDailyEntry> inRangeEntries = new List<StoredDailyEntry>();

            if (vault != null && vault.DailyEntries != null)
            {
                foreach (StoredDailyEntry entry in vault.DailyEntries.Values)
                {
                    if (entry == null || string.IsNullOrEmpty(entry.Date)) continue;
                    if (string.CompareOrdinal(entry.Date, startStr) < 0 || string.CompareOrdinal(entry.Date, endStr) > 0)
                    {
                        continue;
                    }
                    if ((entry.SentBytes + entry.RecvBytes) <= 0)
                    {
                        continue;
                    }
                    inRangeEntries.Add(entry);

                    ProfileReport pr;
                    if (!profileTotals.TryGetValue(entry.SourceKey, out pr))
                    {
                        ProfileMeta meta;
                        if (vault.Profiles == null || !vault.Profiles.TryGetValue(entry.SourceKey, out meta))
                        {
                            meta = new ProfileMeta
                            {
                                SourceKey = entry.SourceKey,
                                Name = entry.SourceKey.Split(new string[] { "||" }, StringSplitOptions.None)[0],
                                AdapterType = "Unknown",
                                AdapterId = string.Empty,
                                Connectivity = string.Empty
                            };
                        }
                        pr = new ProfileReport { Meta = meta };
                        profileTotals[entry.SourceKey] = pr;
                    }
                    pr.SentBytes += entry.SentBytes;
                    pr.RecvBytes += entry.RecvBytes;
                    pr.DurationSec += entry.DurationSec;
                }
            }

            List<ProfileReport> allProfiles = new List<ProfileReport>(profileTotals.Values);
            allProfiles.Sort(delegate(ProfileReport a, ProfileReport b)
            {
                return b.TotalBytes.CompareTo(a.TotalBytes);
            });
            report.AllAvailableProfiles = allProfiles;

            if (selectedKeys != null)
            {
                List<string> sk = new List<string>(selectedKeys);
                sk.Sort(StringComparer.Ordinal);
                report.SelectedSourceKeys = sk;
            }

            HashSet<string> activeSourceNames = new HashSet<string>();
            for (int i = 0; i < allProfiles.Count; i++)
            {
                ProfileReport pr = allProfiles[i];
                if (selectedKeys == null || selectedKeys.Contains(pr.Meta.SourceKey))
                {
                    report.Profiles.Add(pr);
                    activeSourceNames.Add(pr.Meta.Name);
                }
            }

            // Aggregate DailyTotals for selected sources
            Dictionary<string, DailyRecord> dailyMap = new Dictionary<string, DailyRecord>();
            for (int i = 0; i < inRangeEntries.Count; i++)
            {
                StoredDailyEntry e = inRangeEntries[i];
                if (selectedKeys != null && !selectedKeys.Contains(e.SourceKey))
                {
                    continue;
                }

                DailyRecord dr;
                if (!dailyMap.TryGetValue(e.Date, out dr))
                {
                    dr = new DailyRecord
                    {
                        Date = e.Date,
                        Origin = string.IsNullOrEmpty(e.Origin) ? "live" : e.Origin
                    };
                    dailyMap[e.Date] = dr;
                }
                dr.SentBytes += e.SentBytes;
                dr.RecvBytes += e.RecvBytes;
                dr.DurationSec += e.DurationSec;
                if (e.Origin == "archived")
                {
                    dr.Origin = "archived";
                }

                ProfileMeta pm;
                string sName = (vault.Profiles != null && vault.Profiles.TryGetValue(e.SourceKey, out pm))
                    ? pm.Name
                    : e.SourceKey;
                if (!dr.Sources.Contains(sName))
                {
                    dr.Sources.Add(sName);
                }
            }

            List<DailyRecord> dailyList = new List<DailyRecord>(dailyMap.Values);
            for (int i = 0; i < dailyList.Count; i++)
            {
                dailyList[i].Sources.Sort(StringComparer.OrdinalIgnoreCase);
            }
            dailyList.Sort(delegate(DailyRecord a, DailyRecord b)
            {
                return string.CompareOrdinal(b.Date, a.Date);
            });
            report.DailyTotals = dailyList;

            // Aggregate AppTotals (when provided) for selected sources + unattributed delta
            if (liveAppsForRange != null && liveAppsForRange.Count > 0 && report.Profiles.Count > 0)
            {
                Dictionary<string, AppRecord> appMap = new Dictionary<string, AppRecord>();
                long attribSentSum = 0;
                long attribRecvSum = 0;

                for (int i = 0; i < liveAppsForRange.Count; i++)
                {
                    AppRecord srcApp = liveAppsForRange[i];
                    if (srcApp.IsUnattributedDelta) continue;

                    bool matchesSelected = false;
                    for (int s = 0; s < srcApp.Sources.Count; s++)
                    {
                        if (activeSourceNames.Contains(srcApp.Sources[s]))
                        {
                            matchesSelected = true;
                            break;
                        }
                    }
                    if (!matchesSelected) continue;

                    attribSentSum += srcApp.SentBytes;
                    attribRecvSum += srcApp.RecvBytes;

                    string key = srcApp.DisplayName + "||" + srcApp.AttributionId;
                    AppRecord agg;
                    if (!appMap.TryGetValue(key, out agg))
                    {
                        agg = new AppRecord
                        {
                            DisplayName = srcApp.DisplayName,
                            AttributionId = srcApp.AttributionId,
                            IsUnattributedDelta = false
                        };
                        appMap[key] = agg;
                    }
                    agg.SentBytes += srcApp.SentBytes;
                    agg.RecvBytes += srcApp.RecvBytes;
                    for (int s = 0; s < srcApp.Sources.Count; s++)
                    {
                        string sn = srcApp.Sources[s];
                        if (activeSourceNames.Contains(sn) && !agg.Sources.Contains(sn))
                        {
                            agg.Sources.Add(sn);
                        }
                    }
                }

                long deltaSent = Math.Max(0L, report.TotalSentBytes - attribSentSum);
                long deltaRecv = Math.Max(0L, report.TotalRecvBytes - attribRecvSum);
                if ((deltaSent + deltaRecv) > 0 && appMap.Count > 0)
                {
                    AppRecord delta = new AppRecord
                    {
                        DisplayName = "Unattributed System / Background Traffic",
                        AttributionId = "(Not attributed to a specific app by Windows, or archived >60d)",
                        SentBytes = deltaSent,
                        RecvBytes = deltaRecv,
                        IsUnattributedDelta = true
                    };
                    foreach (string sn in activeSourceNames)
                    {
                        delta.Sources.Add(sn);
                    }
                    delta.Sources.Sort(StringComparer.OrdinalIgnoreCase);
                    appMap["__UNATTRIBUTED_DELTA__"] = delta;
                }

                List<AppRecord> appList = new List<AppRecord>(appMap.Values);
                for (int i = 0; i < appList.Count; i++)
                {
                    appList[i].Sources.Sort(StringComparer.OrdinalIgnoreCase);
                }
                appList.Sort(delegate(AppRecord a, AppRecord b)
                {
                    return b.TotalBytes.CompareTo(a.TotalBytes);
                });
                report.AppTotals = appList;
            }

            return report;
        }
    }

    public static class AutoArchiveManager
    {
        private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "InternetUsageViewerAutoArchive";

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunSubKey, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(ValueName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public static void SetEnabled(bool enabled, string exePath)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunSubKey, true))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("Unable to open HKCU Run registry key.");
                }
                if (enabled)
                {
                    key.SetValue(ValueName, string.Format("\"{0}\" --sync", exePath), RegistryValueKind.String);
                }
                else
                {
                    key.DeleteValue(ValueName, false);
                }
            }
        }
    }
}
