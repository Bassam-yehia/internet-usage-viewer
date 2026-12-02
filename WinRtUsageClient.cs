using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices.WindowsRuntime;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;

namespace InternetUsageViewer
{
    public sealed class QuerySegment
    {
        public string StartDate { get; set; }
        public string StartIso { get; set; }
        public string EndIso { get; set; }
        public int DayCount { get; set; }
        public bool UsePerDay { get; set; }
        public DateTimeOffset StartOffset { get; set; }
        public DateTimeOffset EndOffset { get; set; }
    }

    internal sealed class WinRtApi
    {
        public readonly Type NetInfoType;
        public readonly MethodInfo GetConnectionProfilesMethod;
        public readonly PropertyInfo PropProfileName;
        public readonly PropertyInfo PropNetworkAdapter;
        public readonly PropertyInfo PropIsWlan;
        public readonly PropertyInfo PropIsWwan;
        public readonly MethodInfo MethodGetConnLevel;
        public readonly MethodInfo MethodGetLocalUsage;
        public readonly MethodInfo MethodGetUsageAsync;
        public readonly MethodInfo MethodGetAttribAsync;

        public readonly PropertyInfo PropAdapterId;
        public readonly PropertyInfo PropIanaType;

        public readonly object StatesDoNotCare;
        public readonly object GranularityTotal;
        public readonly object GranularityPerDay;

        public readonly MethodInfo AsTaskUsage;
        public readonly MethodInfo AsTaskAttrib;

        public readonly PropertyInfo UsageSent;
        public readonly PropertyInfo UsageRecv;
        public readonly PropertyInfo UsageDuration;

        public readonly PropertyInfo DataUsageSent;
        public readonly PropertyInfo DataUsageRecv;

        public readonly PropertyInfo AttribName;
        public readonly PropertyInfo AttribId;
        public readonly PropertyInfo AttribSent;
        public readonly PropertyInfo AttribRecv;

        public bool HasAsyncUsage { get { return MethodGetUsageAsync != null; } }
        public bool HasAttribUsage { get { return MethodGetAttribAsync != null; } }

        private WinRtApi()
        {
            NetInfoType = Type.GetType("Windows.Networking.Connectivity.NetworkInformation, Windows, ContentType=WindowsRuntime", true);
            Type cpType = Type.GetType("Windows.Networking.Connectivity.ConnectionProfile, Windows, ContentType=WindowsRuntime", true);
            Type naType = Type.GetType("Windows.Networking.Connectivity.NetworkAdapter, Windows, ContentType=WindowsRuntime", true);

            GetConnectionProfilesMethod = NetInfoType.GetMethod("GetConnectionProfiles");
            PropProfileName = cpType.GetProperty("ProfileName");
            PropNetworkAdapter = cpType.GetProperty("NetworkAdapter");
            PropIsWlan = cpType.GetProperty("IsWlanConnectionProfile");
            PropIsWwan = cpType.GetProperty("IsWwanConnectionProfile");
            MethodGetConnLevel = cpType.GetMethod("GetNetworkConnectivityLevel");
            MethodGetLocalUsage = cpType.GetMethod("GetLocalUsage", new Type[] { typeof(DateTimeOffset), typeof(DateTimeOffset) });
            MethodGetUsageAsync = cpType.GetMethod("GetNetworkUsageAsync");
            MethodGetAttribAsync = cpType.GetMethod("GetAttributedNetworkUsageAsync");

            PropAdapterId = naType.GetProperty("NetworkAdapterId");
            PropIanaType = naType.GetProperty("IanaInterfaceType");

            Type dataUsageType = Type.GetType("Windows.Networking.Connectivity.DataUsage, Windows, ContentType=WindowsRuntime", false);
            if (dataUsageType != null)
            {
                DataUsageSent = dataUsageType.GetProperty("BytesSent");
                DataUsageRecv = dataUsageType.GetProperty("BytesReceived");
            }

            MethodInfo asTaskGeneric = typeof(WindowsRuntimeSystemExtensions).GetMethods()
                .First(delegate(MethodInfo m)
                {
                    return m.Name == "AsTask" &&
                           m.GetParameters().Length == 1 &&
                           m.GetParameters()[0].ParameterType.Name == "IAsyncOperation`1";
                });

            if (MethodGetUsageAsync != null)
            {
                Type statesType = Type.GetType("Windows.Networking.Connectivity.NetworkUsageStates, Windows, ContentType=WindowsRuntime", true);
                Type granType = Type.GetType("Windows.Networking.Connectivity.DataUsageGranularity, Windows, ContentType=WindowsRuntime", true);
                Type triType = Type.GetType("Windows.Networking.Connectivity.TriStates, Windows, ContentType=WindowsRuntime", true);
                Type usageType = Type.GetType("Windows.Networking.Connectivity.NetworkUsage, Windows, ContentType=WindowsRuntime", true);

                StatesDoNotCare = Activator.CreateInstance(statesType);
                object doNotCare = Enum.Parse(triType, "DoNotCare");
                statesType.GetField("Shared").SetValue(StatesDoNotCare, doNotCare);
                statesType.GetField("Roaming").SetValue(StatesDoNotCare, doNotCare);

                GranularityTotal = Enum.Parse(granType, "Total");
                GranularityPerDay = Enum.Parse(granType, "PerDay");

                UsageSent = usageType.GetProperty("BytesSent");
                UsageRecv = usageType.GetProperty("BytesReceived");
                UsageDuration = usageType.GetProperty("ConnectionDuration");

                Type usageListType = typeof(IReadOnlyList<>).MakeGenericType(usageType);
                AsTaskUsage = asTaskGeneric.MakeGenericMethod(usageListType);
            }

            if (MethodGetAttribAsync != null)
            {
                Type attrType = Type.GetType("Windows.Networking.Connectivity.AttributedNetworkUsage, Windows, ContentType=WindowsRuntime", true);
                AttribName = attrType.GetProperty("AttributionName");
                AttribId = attrType.GetProperty("AttributionId");
                AttribSent = attrType.GetProperty("BytesSent");
                AttribRecv = attrType.GetProperty("BytesReceived");

                Type attrListType = typeof(IReadOnlyList<>).MakeGenericType(attrType);
                AsTaskAttrib = asTaskGeneric.MakeGenericMethod(attrListType);
            }
        }

        private static readonly object _lock = new object();
        private static WinRtApi _instance;

        public static WinRtApi Get()
        {
            if (_instance != null) return _instance;
            lock (_lock)
            {
                if (_instance == null)
                {
                    _instance = new WinRtApi();
                }
                return _instance;
            }
        }
    }

    public static class WinRtUsageClient
    {
        public static DateTimeOffset CreateLocalMidnight(DateTime date, TimeZoneInfo tz)
        {
            DateTime d = date.Date;
            TimeSpan offset = tz.GetUtcOffset(d);
            return new DateTimeOffset(d, offset);
        }

        public static List<QuerySegment> BuildChunkedRangeWindows(
            DateTime firstDay,
            DateTime lastDay,
            DateTimeOffset nowLocal,
            TimeZoneInfo tz)
        {
            List<QuerySegment> chunks = new List<QuerySegment>();
            DateTime cur = firstDay.Date;
            DateTime endLimit = lastDay.Date;
            if (endLimit > nowLocal.Date)
            {
                endLimit = nowLocal.Date;
            }

            while (cur <= endLimit)
            {
                DateTime chunkEnd = cur.AddDays(57);
                if (chunkEnd > endLimit)
                {
                    chunkEnd = endLimit;
                }
                DateTimeOffset sOff = CreateLocalMidnight(cur, tz);
                DateTimeOffset eOff = (chunkEnd == nowLocal.Date)
                    ? nowLocal
                    : CreateLocalMidnight(chunkEnd.AddDays(1), tz);

                QuerySegment seg = new QuerySegment();
                seg.StartDate = cur.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                seg.StartOffset = sOff;
                seg.EndOffset = eOff;
                seg.StartIso = sOff.ToString("o", CultureInfo.InvariantCulture);
                seg.EndIso = eOff.ToString("o", CultureInfo.InvariantCulture);
                seg.DayCount = (chunkEnd - cur).Days + 1;
                seg.UsePerDay = false;
                chunks.Add(seg);

                cur = chunkEnd.AddDays(1);
            }
            return chunks;
        }

        public static List<QuerySegment> BuildDstSafeDailyWindows(
            DateTimeOffset nowLocal,
            TimeZoneInfo tz,
            bool supportsPerDayAsync)
        {
            return BuildDstSafeDailyWindows(nowLocal, tz, supportsPerDayAsync, 61);
        }

        public static List<QuerySegment> BuildDstSafeDailyWindows(
            DateTimeOffset nowLocal,
            TimeZoneInfo tz,
            bool supportsPerDayAsync,
            int daysBack)
        {
            if (daysBack < 1) daysBack = 1;
            if (daysBack > 61) daysBack = 61;

            List<QuerySegment> segments = new List<QuerySegment>();
            DateTime today = nowLocal.Date;
            DateTime startDay = today.AddDays(-(daysBack - 1));
            DateTime perDayMin = today.AddDays(-59);

            if (!supportsPerDayAsync)
            {
                for (DateTime d = startDay; d <= today; d = d.AddDays(1))
                {
                    DateTimeOffset sOff = CreateLocalMidnight(d, tz);
                    DateTimeOffset eOff = (d == today) ? nowLocal : CreateLocalMidnight(d.AddDays(1), tz);
                    segments.Add(new QuerySegment
                    {
                        StartDate = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        StartOffset = sOff,
                        EndOffset = eOff,
                        StartIso = sOff.ToString("o", CultureInfo.InvariantCulture),
                        EndIso = eOff.ToString("o", CultureInfo.InvariantCulture),
                        DayCount = 1,
                        UsePerDay = false
                    });
                }
                return segments;
            }

            DateTime cur = startDay;
            if (cur < perDayMin)
            {
                DateTimeOffset bStart = CreateLocalMidnight(cur, tz);
                DateTimeOffset bEnd = CreateLocalMidnight(perDayMin, tz);
                segments.Add(new QuerySegment
                {
                    StartDate = cur.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    StartOffset = bStart,
                    EndOffset = bEnd,
                    StartIso = bStart.ToString("o", CultureInfo.InvariantCulture),
                    EndIso = bEnd.ToString("o", CultureInfo.InvariantCulture),
                    DayCount = (perDayMin - cur).Days,
                    UsePerDay = false
                });
                cur = perDayMin;
            }

            while (cur <= today)
            {
                TimeSpan offCur = tz.GetUtcOffset(cur);
                TimeSpan offNext = tz.GetUtcOffset(cur.AddDays(1));
                if (offCur != offNext)
                {
                    DateTimeOffset tStart = new DateTimeOffset(cur, offCur);
                    DateTimeOffset tEnd = (cur == today) ? nowLocal : new DateTimeOffset(cur.AddDays(1), offNext);
                    segments.Add(new QuerySegment
                    {
                        StartDate = cur.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        StartOffset = tStart,
                        EndOffset = tEnd,
                        StartIso = tStart.ToString("o", CultureInfo.InvariantCulture),
                        EndIso = tEnd.ToString("o", CultureInfo.InvariantCulture),
                        DayCount = 1,
                        UsePerDay = false
                    });
                    cur = cur.AddDays(1);
                    continue;
                }

                DateTime runEnd = cur;
                int runCount = 1;
                while (runEnd < today && runCount < 58)
                {
                    DateTime candidate = runEnd.AddDays(1);
                    if (tz.GetUtcOffset(candidate) != offCur || tz.GetUtcOffset(candidate.AddDays(1)) != offCur)
                    {
                        break;
                    }
                    runEnd = candidate;
                    runCount++;
                }

                DateTimeOffset rStart = new DateTimeOffset(cur, offCur);
                DateTimeOffset rEnd = (runEnd == today) ? nowLocal : new DateTimeOffset(runEnd.AddDays(1), offCur);
                segments.Add(new QuerySegment
                {
                    StartDate = cur.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    StartOffset = rStart,
                    EndOffset = rEnd,
                    StartIso = rStart.ToString("o", CultureInfo.InvariantCulture),
                    EndIso = rEnd.ToString("o", CultureInfo.InvariantCulture),
                    DayCount = runCount,
                    UsePerDay = runCount > 1
                });
                cur = runEnd.AddDays(1);
            }

            return segments;
        }

        public static HashSet<string> FindRecentProfileNames(int daysBack)
        {
            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long ms = (long)Math.Max(1, daysBack) * 86400000L;

            try
            {
                string qNp = "*[System[(EventID=10000 or EventID=10001) and TimeCreated[timediff(@SystemTime) <= " + ms + "]]]";
                using (EventLogReader reader = new EventLogReader(new EventLogQuery("Microsoft-Windows-NetworkProfile/Operational", PathType.LogName, qNp)))
                {
                    EventRecord ev;
                    while ((ev = reader.ReadEvent()) != null)
                    {
                        using (ev)
                        {
                            if (ev.Properties != null && ev.Properties.Count > 0 && ev.Properties[0].Value != null)
                            {
                                string s = ev.Properties[0].Value.ToString();
                                if (!string.IsNullOrEmpty(s) && s != "Identifying..." && s != "Unidentified network")
                                {
                                    names.Add(s);
                                    int lastSp = s.LastIndexOf(' ');
                                    if (lastSp > 0)
                                    {
                                        int suffixNum;
                                        if (int.TryParse(s.Substring(lastSp + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out suffixNum))
                                        {
                                            names.Add(s.Substring(0, lastSp));
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch {}

            try
            {
                string qWlan = "*[System[(EventID=8001 or EventID=8002 or EventID=8003 or EventID=11000 or EventID=11001) and TimeCreated[timediff(@SystemTime) <= " + ms + "]]]";
                using (EventLogReader reader = new EventLogReader(new EventLogQuery("Microsoft-Windows-WLAN-AutoConfig/Operational", PathType.LogName, qWlan)))
                {
                    EventRecord ev;
                    while ((ev = reader.ReadEvent()) != null)
                    {
                        using (ev)
                        {
                            if (ev.Properties != null)
                            {
                                for (int i = 0; i < ev.Properties.Count; i++)
                                {
                                    EventProperty ep = ev.Properties[i];
                                    if (ep != null && ep.Value != null)
                                    {
                                        string val = ep.Value.ToString();
                                        if (!string.IsNullOrEmpty(val) && val.Length <= 32 && val[0] != '{')
                                        {
                                            names.Add(val);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch {}

            return names;
        }

        public static List<AdapterInfo> GetAdaptersNative()
        {
            List<AdapterInfo> list = new List<AdapterInfo>();
            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    list.Add(new AdapterInfo
                    {
                        Name = nic.Name ?? string.Empty,
                        Description = nic.Description ?? string.Empty,
                        Status = nic.OperationalStatus == OperationalStatus.Up ? "Up" : "Disconnected",
                        Guid = nic.Id ?? string.Empty
                    });
                }
            }
            catch {}
            return list;
        }

        public static string GetDusmStatusNative()
        {
            try
            {
                using (ServiceController sc = new ServiceController("DusmSvc"))
                {
                    return sc.Status.ToString();
                }
            }
            catch
            {
                return "Unknown";
            }
        }

        public static Task<LiveSyncResult> Sync60DayHistoryAsync(
            IEnumerable<string> priorityProfileNames,
            bool fullSweep,
            bool supportsPerDayAsync,
            CancellationToken ct)
        {
            return SyncHistoryAsync(61, priorityProfileNames, fullSweep, supportsPerDayAsync, ct);
        }

        public static Task<LiveSyncResult> SyncHistoryAsync(
            int daysBack,
            IEnumerable<string> priorityProfileNames,
            bool deepAllProfiles,
            bool supportsPerDayAsync,
            CancellationToken ct)
        {
            return RunOnMtaThread(delegate
            {
                ct.ThrowIfCancellationRequested();

                WinRtApi api = WinRtApi.Get();
                DateTimeOffset nowLocal = DateTimeOffset.Now;
                TimeZoneInfo tz = TimeZoneInfo.Local;

                List<QuerySegment> dailySegments = BuildDstSafeDailyWindows(nowLocal, tz, supportsPerDayAsync && api.HasAsyncUsage, daysBack);
                List<QuerySegment> scanChunks = BuildChunkedRangeWindows(nowLocal.Date.AddDays(-(daysBack - 1)), nowLocal.Date, nowLocal, tz);

                HashSet<string> prioritySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (priorityProfileNames != null)
                {
                    foreach (string pn in priorityProfileNames)
                    {
                        if (!string.IsNullOrEmpty(pn)) prioritySet.Add(pn);
                    }
                }

                HashSet<string> eventNames = deepAllProfiles ? new HashSet<string>() : FindRecentProfileNames(daysBack);

                IEnumerable rawProfiles = (IEnumerable)api.GetConnectionProfilesMethod.Invoke(null, null);
                List<object> allProfiles = new List<object>();
                foreach (object p in rawProfiles) allProfiles.Add(p);

                List<object> targetProfiles = new List<object>();
                if (deepAllProfiles || eventNames.Count == 0)
                {
                    targetProfiles.AddRange(allProfiles);
                }
                else
                {
                    for (int i = 0; i < allProfiles.Count; i++)
                    {
                        object p = allProfiles[i];
                        string pName = SafeGetString(api.PropProfileName, p);
                        string conn = SafeGetConnectivity(api, p);
                        if ((!string.IsNullOrEmpty(conn) && conn != "None") ||
                            prioritySet.Contains(pName) ||
                            eventNames.Contains(pName))
                        {
                            targetProfiles.Add(p);
                        }
                    }
                    if (targetProfiles.Count == 0)
                    {
                        targetProfiles.AddRange(allProfiles);
                    }
                }

                LiveSyncResult res = new LiveSyncResult();
                res.QueryStartIso = scanChunks[0].StartIso;
                res.QueryEndIso = scanChunks[scanChunks.Count - 1].EndIso;
                res.DusmStatus = GetDusmStatusNative();
                res.SupportsApps = api.HasAttribUsage;
                res.ProfilesTotal = allProfiles.Count;
                res.Adapters = GetAdaptersNative();

                if (!api.HasAsyncUsage)
                {
                    RunWin8LocalUsageSync(api, targetProfiles, dailySegments, res, ct);
                    return res;
                }

                bool singlePassFast = (!deepAllProfiles && daysBack <= 58);
                if (singlePassFast)
                {
                    RunSinglePassPerDaySync(api, targetProfiles, dailySegments, res, ct);
                }
                else
                {
                    RunTwoStageTotalThenPerDaySync(api, targetProfiles, scanChunks, dailySegments, res, ct);
                }

                return res;
            }, ct);
        }

        private static void RunSinglePassPerDaySync(
            WinRtApi api,
            List<object> targetProfiles,
            List<QuerySegment> dailySegments,
            LiveSyncResult res,
            CancellationToken ct)
        {
            List<Task> allTasks = new List<Task>();
            List<List<KeyValuePair<QuerySegment, Task>>> perProfileTasks = new List<List<KeyValuePair<QuerySegment, Task>>>();

            for (int i = 0; i < targetProfiles.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                object p = targetProfiles[i];
                List<KeyValuePair<QuerySegment, Task>> segTasks = new List<KeyValuePair<QuerySegment, Task>>();
                for (int s = 0; s < dailySegments.Count; s++)
                {
                    QuerySegment seg = dailySegments[s];
                    object gran = seg.UsePerDay ? api.GranularityPerDay : api.GranularityTotal;
                    object op = api.MethodGetUsageAsync.Invoke(p, new object[] { seg.StartOffset, seg.EndOffset, gran, api.StatesDoNotCare });
                    Task t = (Task)api.AsTaskUsage.Invoke(null, new object[] { op });
                    allTasks.Add(t);
                    segTasks.Add(new KeyValuePair<QuerySegment, Task>(seg, t));
                }
                perProfileTasks.Add(segTasks);
            }

            if (allTasks.Count > 0)
            {
                try { Task.WhenAll(allTasks).Wait(ct); } catch (OperationCanceledException) { throw; } catch {}
            }

            for (int i = 0; i < targetProfiles.Count; i++)
            {
                object p = targetProfiles[i];
                ProfileMeta meta = BuildProfileMeta(api, p);
                LiveSyncProfile lp = new LiveSyncProfile { Meta = meta };

                List<KeyValuePair<QuerySegment, Task>> segTasks = perProfileTasks[i];
                for (int s = 0; s < segTasks.Count; s++)
                {
                    QuerySegment seg = segTasks[s].Key;
                    Task t = segTasks[s].Value;
                    if (t.IsFaulted || t.IsCanceled) continue;

                    IEnumerable list = (IEnumerable)t.GetType().GetProperty("Result").GetValue(t, null);
                    DateTime segBase = DateTime.ParseExact(seg.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    int idx = 0;
                    foreach (object u in list)
                    {
                        long sent = Convert.ToInt64(api.UsageSent.GetValue(u, null), CultureInfo.InvariantCulture);
                        long recv = Convert.ToInt64(api.UsageRecv.GetValue(u, null), CultureInfo.InvariantCulture);
                        double dur = ((TimeSpan)api.UsageDuration.GetValue(u, null)).TotalSeconds;
                        if ((sent + recv) > 0)
                        {
                            string dStr = segBase.AddDays(idx).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                            lp.TotalSent60d += sent;
                            lp.TotalRecv60d += recv;
                            lp.TotalDuration60d += dur;
                            lp.Daily.Add(new StoredDailyEntry
                            {
                                SourceKey = meta.SourceKey,
                                Date = dStr,
                                SentBytes = sent,
                                RecvBytes = recv,
                                DurationSec = Math.Round(dur, 1),
                                Origin = "live"
                            });
                        }
                        idx++;
                    }
                }

                if ((lp.TotalSent60d + lp.TotalRecv60d) > 0)
                {
                    res.ActiveProfiles.Add(lp);
                }
                else
                {
                    res.ScannedIdleKeys.Add(meta.SourceKey);
                }
            }
        }

        private static void RunTwoStageTotalThenPerDaySync(
            WinRtApi api,
            List<object> targetProfiles,
            List<QuerySegment> scanChunks,
            List<QuerySegment> dailySegments,
            LiveSyncResult res,
            CancellationToken ct)
        {
            List<Task> chunkTasksAll = new List<Task>();
            List<List<Task>> perProfileChunkTasks = new List<List<Task>>();

            for (int i = 0; i < targetProfiles.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                object p = targetProfiles[i];
                List<Task> pChunks = new List<Task>();
                for (int c = 0; c < scanChunks.Count; c++)
                {
                    QuerySegment ch = scanChunks[c];
                    object op = api.MethodGetUsageAsync.Invoke(p, new object[] { ch.StartOffset, ch.EndOffset, api.GranularityTotal, api.StatesDoNotCare });
                    Task t = (Task)api.AsTaskUsage.Invoke(null, new object[] { op });
                    chunkTasksAll.Add(t);
                    pChunks.Add(t);
                }
                perProfileChunkTasks.Add(pChunks);
            }

            if (chunkTasksAll.Count > 0)
            {
                try { Task.WhenAll(chunkTasksAll).Wait(ct); } catch (OperationCanceledException) { throw; } catch {}
            }

            List<object> activeObjs = new List<object>();
            List<LiveSyncProfile> activeModels = new List<LiveSyncProfile>();
            List<Task> dailyTasksAll = new List<Task>();
            List<List<KeyValuePair<QuerySegment, Task>>> perActiveSegTasks = new List<List<KeyValuePair<QuerySegment, Task>>>();

            for (int i = 0; i < targetProfiles.Count; i++)
            {
                object p = targetProfiles[i];
                ProfileMeta meta = BuildProfileMeta(api, p);
                long totSent = 0;
                long totRecv = 0;
                double totDur = 0.0;

                List<Task> pChunks = perProfileChunkTasks[i];
                for (int c = 0; c < pChunks.Count; c++)
                {
                    Task t = pChunks[c];
                    if (t.IsFaulted || t.IsCanceled) continue;
                    IEnumerable list = (IEnumerable)t.GetType().GetProperty("Result").GetValue(t, null);
                    foreach (object u in list)
                    {
                        totSent += Convert.ToInt64(api.UsageSent.GetValue(u, null), CultureInfo.InvariantCulture);
                        totRecv += Convert.ToInt64(api.UsageRecv.GetValue(u, null), CultureInfo.InvariantCulture);
                        totDur += ((TimeSpan)api.UsageDuration.GetValue(u, null)).TotalSeconds;
                    }
                }

                if ((totSent + totRecv) <= 0)
                {
                    res.ScannedIdleKeys.Add(meta.SourceKey);
                    continue;
                }

                activeObjs.Add(p);
                activeModels.Add(new LiveSyncProfile
                {
                    Meta = meta,
                    TotalSent60d = totSent,
                    TotalRecv60d = totRecv,
                    TotalDuration60d = Math.Round(totDur, 1)
                });

                List<KeyValuePair<QuerySegment, Task>> segTasks = new List<KeyValuePair<QuerySegment, Task>>();
                for (int s = 0; s < dailySegments.Count; s++)
                {
                    QuerySegment seg = dailySegments[s];
                    object gran = seg.UsePerDay ? api.GranularityPerDay : api.GranularityTotal;
                    object op = api.MethodGetUsageAsync.Invoke(p, new object[] { seg.StartOffset, seg.EndOffset, gran, api.StatesDoNotCare });
                    Task t = (Task)api.AsTaskUsage.Invoke(null, new object[] { op });
                    dailyTasksAll.Add(t);
                    segTasks.Add(new KeyValuePair<QuerySegment, Task>(seg, t));
                }
                perActiveSegTasks.Add(segTasks);
            }

            if (dailyTasksAll.Count > 0)
            {
                try { Task.WhenAll(dailyTasksAll).Wait(ct); } catch (OperationCanceledException) { throw; } catch {}
            }

            for (int i = 0; i < activeModels.Count; i++)
            {
                LiveSyncProfile lp = activeModels[i];
                List<KeyValuePair<QuerySegment, Task>> segTasks = perActiveSegTasks[i];
                for (int s = 0; s < segTasks.Count; s++)
                {
                    QuerySegment seg = segTasks[s].Key;
                    Task t = segTasks[s].Value;
                    if (t.IsFaulted || t.IsCanceled) continue;

                    IEnumerable list = (IEnumerable)t.GetType().GetProperty("Result").GetValue(t, null);
                    DateTime segBase = DateTime.ParseExact(seg.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    int idx = 0;
                    foreach (object u in list)
                    {
                        long sent = Convert.ToInt64(api.UsageSent.GetValue(u, null), CultureInfo.InvariantCulture);
                        long recv = Convert.ToInt64(api.UsageRecv.GetValue(u, null), CultureInfo.InvariantCulture);
                        double dur = ((TimeSpan)api.UsageDuration.GetValue(u, null)).TotalSeconds;
                        if ((sent + recv) > 0)
                        {
                            lp.Daily.Add(new StoredDailyEntry
                            {
                                SourceKey = lp.Meta.SourceKey,
                                Date = segBase.AddDays(idx).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                                SentBytes = sent,
                                RecvBytes = recv,
                                DurationSec = Math.Round(dur, 1),
                                Origin = "live"
                            });
                        }
                        idx++;
                    }
                }
                res.ActiveProfiles.Add(lp);
            }
        }

        private static void RunWin8LocalUsageSync(
            WinRtApi api,
            List<object> targetProfiles,
            List<QuerySegment> dailySegments,
            LiveSyncResult res,
            CancellationToken ct)
        {
            if (api.MethodGetLocalUsage == null || api.DataUsageSent == null || api.DataUsageRecv == null)
            {
                return;
            }
            for (int i = 0; i < targetProfiles.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                object p = targetProfiles[i];
                ProfileMeta meta = BuildProfileMeta(api, p);
                LiveSyncProfile lp = new LiveSyncProfile { Meta = meta };

                for (int s = 0; s < dailySegments.Count; s++)
                {
                    QuerySegment seg = dailySegments[s];
                    try
                    {
                        object du = api.MethodGetLocalUsage.Invoke(p, new object[] { seg.StartOffset, seg.EndOffset });
                        if (du == null) continue;
                        long sent = Convert.ToInt64(api.DataUsageSent.GetValue(du, null), CultureInfo.InvariantCulture);
                        long recv = Convert.ToInt64(api.DataUsageRecv.GetValue(du, null), CultureInfo.InvariantCulture);
                        if ((sent + recv) > 0)
                        {
                            lp.TotalSent60d += sent;
                            lp.TotalRecv60d += recv;
                            lp.Daily.Add(new StoredDailyEntry
                            {
                                SourceKey = meta.SourceKey,
                                Date = seg.StartDate,
                                SentBytes = sent,
                                RecvBytes = recv,
                                DurationSec = 0.0,
                                Origin = "live"
                            });
                        }
                    }
                    catch {}
                }

                if ((lp.TotalSent60d + lp.TotalRecv60d) > 0)
                {
                    res.ActiveProfiles.Add(lp);
                }
                else
                {
                    res.ScannedIdleKeys.Add(meta.SourceKey);
                }
            }
        }

        public static Task<List<AppRecord>> QueryTopAppsForRangeAsync(
            DateTime firstDay,
            DateTime lastDay,
            IList<string> activeProfileNames,
            CancellationToken ct)
        {
            return RunOnMtaThread(delegate
            {
                List<AppRecord> list = new List<AppRecord>();
                if (activeProfileNames == null || activeProfileNames.Count == 0)
                {
                    return list;
                }

                WinRtApi api = WinRtApi.Get();
                if (!api.HasAttribUsage)
                {
                    return list;
                }

                DateTimeOffset nowLocal = DateTimeOffset.Now;
                TimeZoneInfo tz = TimeZoneInfo.Local;
                DateTime clampedFirst = firstDay.Date;
                DateTime clampedLast = lastDay.Date > nowLocal.Date ? nowLocal.Date : lastDay.Date;
                if (clampedFirst > clampedLast)
                {
                    return list;
                }

                List<QuerySegment> chunks = BuildChunkedRangeWindows(clampedFirst, clampedLast, nowLocal, tz);
                HashSet<string> nameSet = new HashSet<string>(activeProfileNames, StringComparer.OrdinalIgnoreCase);

                IEnumerable rawProfiles = (IEnumerable)api.GetConnectionProfilesMethod.Invoke(null, null);
                List<Task> allTasks = new List<Task>();
                List<KeyValuePair<string, Task>> profileTasks = new List<KeyValuePair<string, Task>>();

                foreach (object p in rawProfiles)
                {
                    ct.ThrowIfCancellationRequested();
                    string pname = SafeGetString(api.PropProfileName, p);
                    if (!nameSet.Contains(pname)) continue;

                    for (int c = 0; c < chunks.Count; c++)
                    {
                        QuerySegment ch = chunks[c];
                        object op = api.MethodGetAttribAsync.Invoke(p, new object[] { ch.StartOffset, ch.EndOffset, api.StatesDoNotCare });
                        Task t = (Task)api.AsTaskAttrib.Invoke(null, new object[] { op });
                        allTasks.Add(t);
                        profileTasks.Add(new KeyValuePair<string, Task>(pname, t));
                    }
                }

                if (allTasks.Count > 0)
                {
                    try { Task.WhenAll(allTasks).Wait(ct); } catch (OperationCanceledException) { throw; } catch {}
                }

                for (int i = 0; i < profileTasks.Count; i++)
                {
                    string pname = profileTasks[i].Key;
                    Task t = profileTasks[i].Value;
                    if (t.IsFaulted || t.IsCanceled) continue;

                    IEnumerable apps = (IEnumerable)t.GetType().GetProperty("Result").GetValue(t, null);
                    foreach (object a in apps)
                    {
                        long sent = Convert.ToInt64(api.AttribSent.GetValue(a, null), CultureInfo.InvariantCulture);
                        long recv = Convert.ToInt64(api.AttribRecv.GetValue(a, null), CultureInfo.InvariantCulture);
                        if ((sent + recv) <= 0) continue;

                        string rawName = SafeGetString(api.AttribName, a);
                        string attrId = SafeGetString(api.AttribId, a);
                        AppRecord rec = new AppRecord
                        {
                            DisplayName = UsageFormatter.ResolveFriendlyAppName(rawName, attrId),
                            AttributionId = string.IsNullOrEmpty(attrId) ? "(System)" : attrId,
                            SentBytes = sent,
                            RecvBytes = recv
                        };
                        rec.Sources.Add(pname);
                        list.Add(rec);
                    }
                }

                return list;
            }, ct);
        }

        private static ProfileMeta BuildProfileMeta(WinRtApi api, object profile)
        {
            string name = SafeGetString(api.PropProfileName, profile);
            if (string.IsNullOrEmpty(name)) name = "Unnamed Network";

            string adapterId = string.Empty;
            int ianaType = 0;
            object adapter = api.PropNetworkAdapter != null ? api.PropNetworkAdapter.GetValue(profile, null) : null;
            if (adapter != null)
            {
                object idVal = api.PropAdapterId != null ? api.PropAdapterId.GetValue(adapter, null) : null;
                adapterId = idVal != null ? idVal.ToString() : string.Empty;
                object ianaVal = api.PropIanaType != null ? api.PropIanaType.GetValue(adapter, null) : null;
                ianaType = ianaVal != null ? Convert.ToInt32(ianaVal, CultureInfo.InvariantCulture) : 0;
            }

            bool isWlan = api.PropIsWlan != null && Convert.ToBoolean(api.PropIsWlan.GetValue(profile, null), CultureInfo.InvariantCulture);
            bool isWwan = api.PropIsWwan != null && Convert.ToBoolean(api.PropIsWwan.GetValue(profile, null), CultureInfo.InvariantCulture);
            string adapterType = UsageFormatter.ResolveAdapterType(ianaType, isWlan, isWwan);

            return new ProfileMeta
            {
                Name = name,
                AdapterId = adapterId,
                AdapterType = adapterType,
                Connectivity = SafeGetConnectivity(api, profile),
                SourceKey = UsageFormatter.MakeSourceKey(name, adapterType, adapterId)
            };
        }

        private static string SafeGetString(PropertyInfo prop, object target)
        {
            if (prop == null || target == null) return string.Empty;
            try
            {
                object v = prop.GetValue(target, null);
                return v != null ? v.ToString() : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string SafeGetConnectivity(WinRtApi api, object profile)
        {
            if (api.MethodGetConnLevel == null || profile == null) return string.Empty;
            try
            {
                object v = api.MethodGetConnLevel.Invoke(profile, null);
                return v != null ? v.ToString() : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static Task<T> RunOnMtaThread<T>(Func<T> work, CancellationToken ct)
        {
            TaskCompletionSource<T> tcs = new TaskCompletionSource<T>();
            Thread th = new Thread(delegate()
            {
                try
                {
                    ct.ThrowIfCancellationRequested();
                    T result = work();
                    tcs.TrySetResult(result);
                }
                catch (OperationCanceledException)
                {
                    tcs.TrySetCanceled();
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            });
            th.IsBackground = true;
            th.SetApartmentState(ApartmentState.MTA);
            th.Start();
            return tcs.Task;
        }
    }
}
