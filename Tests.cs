using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace InternetUsageViewer
{
    public static class TestsRunner
    {
        private static int _passed = 0;

        private static void Assert(bool cond, string message)
        {
            if (!cond)
            {
                throw new InvalidOperationException("ASSERTION FAILED: " + message);
            }
            _passed++;
        }

        private static void TestOsGuardMatrix()
        {
            OsSupportInfo w7 = OsGuard.EvaluateVersion(6, 1, 7601);
            Assert(!w7.IsSupported, "Win7 should not be supported");

            OsSupportInfo vista = OsGuard.EvaluateVersion(6, 0, 6002);
            Assert(!vista.IsSupported, "Vista should not be supported");

            OsSupportInfo w8 = OsGuard.EvaluateVersion(6, 2, 9200);
            Assert(w8.IsSupported && w8.OsName == "Windows 8" && !w8.SupportsPerDayAsync && !w8.SupportsAppAttribution, "Win8 flags");

            OsSupportInfo w81 = OsGuard.EvaluateVersion(6, 3, 9600);
            Assert(w81.IsSupported && w81.OsName == "Windows 8.1" && w81.SupportsPerDayAsync && !w81.SupportsAppAttribution, "Win8.1 flags");

            OsSupportInfo w10 = OsGuard.EvaluateVersion(10, 0, 19045);
            Assert(w10.IsSupported && w10.OsName == "Windows 10" && w10.SupportsPerDayAsync && w10.SupportsAppAttribution, "Win10 flags");

            OsSupportInfo w11 = OsGuard.EvaluateVersion(10, 0, 22631);
            Assert(w11.IsSupported && w11.OsName == "Windows 11" && w11.SupportsPerDayAsync && w11.SupportsAppAttribution, "Win11 flags");
            Console.WriteLine("PASS: TestOsGuardMatrix");
        }

        private static void TestChunkingAndDstSplit()
        {
            // Chunking 365 days must never produce chunks > 58 days
            TimeZoneInfo tz = TimeZoneInfo.Local;
            DateTimeOffset now = new DateTimeOffset(2026, 12, 1, 20, 0, 0, tz.GetUtcOffset(new DateTime(2026, 12, 1)));
            List<QuerySegment> chunks = WinRtUsageClient.BuildChunkedRangeWindows(
                new DateTime(2025, 12, 1),
                new DateTime(2026, 12, 1),
                now,
                tz);
            Assert(chunks.Count >= 7, "365d should split into >=7 <=58d chunks");
            int sumDays = 0;
            for (int i = 0; i < chunks.Count; i++)
            {
                Assert(chunks[i].DayCount >= 1 && chunks[i].DayCount <= 58, "Chunk day count within 1..58");
                sumDays += chunks[i].DayCount;
            }
            Assert(sumDays == 366, "Chunk day sum must cover exact 366 inclusive days");

            // Test DST split with Cairo Standard Time (if present on OS) or local TZ
            TimeZoneInfo dstTz = tz;
            try { dstTz = TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time"); } catch {}
            DateTimeOffset dec1 = new DateTimeOffset(2026, 12, 1, 20, 0, 0, dstTz.GetUtcOffset(new DateTime(2026, 12, 1)));
            List<QuerySegment> segs = WinRtUsageClient.BuildDstSafeDailyWindows(dec1, dstTz, true);
            int totalDaysCovered = 0;
            for (int i = 0; i < segs.Count; i++)
            {
                Assert(segs[i].DayCount <= 58, "Daily segment <= 58 days");
                totalDaysCovered += segs[i].DayCount;
            }
            Assert(totalDaysCovered == 61, "Daily segments must cover exact 61 days (-60..today)");

            // Win8.0 mode emits 61 1-day segments with UsePerDay=false
            List<QuerySegment> w8Segs = WinRtUsageClient.BuildDstSafeDailyWindows(dec1, dstTz, false);
            Assert(w8Segs.Count == 61 && !w8Segs[0].UsePerDay, "Win8.0 emits 61 1-day segments");
            Console.WriteLine("PASS: TestChunkingAndDstSplit");
        }

        private static void TestVaultPersistenceFilteringAndExports()
        {
            string tmpVault = Path.Combine(Path.GetTempPath(), "nuv_test_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                HistoryVault vault = new HistoryVault(tmpVault);
                HistoryVaultData data = vault.Load();

                string kWee = UsageFormatter.MakeSourceKey("WEECAD95", "Wi-Fi", "1");
                string kBam = UsageFormatter.MakeSourceKey("BAM", "Wi-Fi", "1");
                data.Profiles[kWee] = new ProfileMeta { SourceKey = kWee, Name = "WEECAD95", AdapterType = "Wi-Fi" };
                data.Profiles[kBam] = new ProfileMeta { SourceKey = kBam, Name = "BAM", AdapterType = "Wi-Fi" };

                // Seed 100-day-old archived entries (beyond 60-day live SRUM)
                DateTime oldDay = DateTime.Now.Date.AddDays(-100);
                string oldStr = oldDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                data.DailyEntries[kWee + "|" + oldStr] = new StoredDailyEntry
                {
                    SourceKey = kWee,
                    Date = oldStr,
                    SentBytes = 1000,
                    RecvBytes = 2000,
                    DurationSec = 120,
                    Origin = "live"
                };

                // Merge a new live sync covering today
                LiveSyncResult sync = new LiveSyncResult { DusmStatus = "Running", ProfilesTotal = 2 };
                LiveSyncProfile p1 = new LiveSyncProfile { Meta = data.Profiles[kWee] };
                string todayStr = DateTime.Now.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                p1.Daily.Add(new StoredDailyEntry { SourceKey = kWee, Date = todayStr, SentBytes = 500, RecvBytes = 1500, DurationSec = 60, Origin = "live" });
                LiveSyncProfile p2 = new LiveSyncProfile { Meta = data.Profiles[kBam] };
                p2.Daily.Add(new StoredDailyEntry { SourceKey = kBam, Date = todayStr, SentBytes = 300, RecvBytes = 700, DurationSec = 30, Origin = "live" });
                sync.ActiveProfiles.Add(p1);
                sync.ActiveProfiles.Add(p2);

                HistoryVault.MergeLiveSync(data, sync, true);
                vault.Save(data);

                HistoryVaultData reloaded = vault.Load();
                Assert(reloaded.DailyEntries.ContainsKey(kWee + "|" + oldStr), "Archived >60d entry must be preserved");
                Assert(reloaded.DailyEntries[kWee + "|" + oldStr].Origin == "archived", "Old entry promoted to archived origin");

                // Query 120-day range across both archived + live
                List<AppRecord> apps = new List<AppRecord>
                {
                    new AppRecord { DisplayName = "Microsoft Edge", AttributionId = "msedge.exe", SentBytes = 400, RecvBytes = 1000, Sources = new List<string> { "WEECAD95" } },
                    new AppRecord { DisplayName = "Google Chrome", AttributionId = "chrome.exe", SentBytes = 300, RecvBytes = 700, Sources = new List<string> { "BAM" } }
                };

                UsageReport allRep = UsageAggregator.BuildReportFromVault(
                    reloaded, oldDay, DateTime.Now.Date, null, apps, true, null, "Running", null, null);
                Assert(allRep.TotalBytes == 6000, "All sources 120d total == 6000");
                Assert(allRep.Profiles.Count == 2, "2 active profiles");

                UsageReport weeOnly = UsageAggregator.BuildReportFromVault(
                    reloaded, oldDay, DateTime.Now.Date, new HashSet<string> { kWee }, apps, true, null, "Running", null, null);
                Assert(weeOnly.TotalBytes == 5000, "WEECAD95 only total == 5000");
                Assert(weeOnly.Profiles.Count == 1 && weeOnly.SourceFilterLabel() == "WEECAD95", "Single source filter label");

                UsageReport emptySel = UsageAggregator.BuildReportFromVault(
                    reloaded, oldDay, DateTime.Now.Date, new HashSet<string>(), apps, true, null, "Running", null, null);
                Assert(emptySel.TotalBytes == 0 && emptySel.Profiles.Count == 0, "Empty selection == 0");

                string summary = UsageFormatter.FormatSummaryText(weeOnly, "both");
                Assert(summary.IndexOf("WEECAD95", StringComparison.Ordinal) >= 0 && summary.IndexOf("BAM", StringComparison.Ordinal) < 0, "Summary respects source filter");

                string csvTmp = tmpVault + ".csv";
                UsageFormatter.ExportCsv(weeOnly, csvTmp);
                string csvText = File.ReadAllText(csvTmp);
                Assert(csvText.IndexOf("WEECAD95", StringComparison.Ordinal) >= 0 && csvText.IndexOf("Sources Filter", StringComparison.Ordinal) >= 0, "CSV export works");
                File.Delete(csvTmp);
            }
            finally
            {
                if (File.Exists(tmpVault)) File.Delete(tmpVault);
            }
            Console.WriteLine("PASS: TestVaultPersistenceFilteringAndExports");
        }

        private static LiveSyncResult TestNative30DayFastSyncSpeedAndAccuracy()
        {
            OsSupportInfo osInfo = OsGuard.Check();
            Assert(osInfo.IsSupported, "Current PC OS supported");

            System.Diagnostics.Stopwatch swSync = System.Diagnostics.Stopwatch.StartNew();
            LiveSyncResult sync30 = WinRtUsageClient.SyncHistoryAsync(30, null, false, osInfo.SupportsPerDayAsync, CancellationToken.None).GetAwaiter().GetResult();
            swSync.Stop();

            Assert(sync30.ProfilesTotal > 0, "30d ProfilesTotal > 0");
            Assert(sync30.ActiveProfiles.Count > 0, "30d ActiveProfiles > 0");

            LiveSyncProfile wee30 = null;
            List<string> activeNames = new List<string>();
            for (int i = 0; i < sync30.ActiveProfiles.Count; i++)
            {
                activeNames.Add(sync30.ActiveProfiles[i].Meta.Name);
                if (sync30.ActiveProfiles[i].Meta.Name == "WEECAD95") wee30 = sync30.ActiveProfiles[i];
            }
            Assert(wee30 != null, "WEECAD95 found in fast 30-day sync");
            Assert(wee30.Daily.Count >= 20 && wee30.Daily.Count <= 31, "WEECAD95 30d Daily.Count within 20..31");

            System.Diagnostics.Stopwatch swApps = System.Diagnostics.Stopwatch.StartNew();
            List<AppRecord> apps30 = osInfo.SupportsAppAttribution
                ? WinRtUsageClient.QueryTopAppsForRangeAsync(DateTime.Now.Date.AddDays(-29), DateTime.Now.Date, activeNames, CancellationToken.None).GetAwaiter().GetResult()
                : new List<AppRecord>();
            swApps.Stop();

            if (osInfo.SupportsAppAttribution)
            {
                Assert(apps30.Count > 0, "30d Top Apps returned >0 records");
            }
            long totalMs = swSync.ElapsedMilliseconds + swApps.ElapsedMilliseconds;
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "Fast 30d Benchmark: Sync={0} ms ({1} active/{2} total profiles) | TopApps={3} ms ({4} apps) | Combined={5} ms",
                swSync.ElapsedMilliseconds, sync30.ActiveProfiles.Count, sync30.ProfilesTotal, swApps.ElapsedMilliseconds, apps30.Count, totalMs));
            Assert(swSync.ElapsedMilliseconds < 15000, "Fast 30d sync completes under 15s (actual: " + swSync.ElapsedMilliseconds + " ms)");
            Console.WriteLine("PASS: TestNative30DayFastSyncSpeedAndAccuracy");
            return sync30;
        }

        private static void TestLiveWinRtAccuracyAnd90DayApps(LiveSyncResult sync30)
        {
            OsSupportInfo osInfo = OsGuard.Check();
            Assert(osInfo.IsSupported, "Current PC OS supported");

            List<QuerySegment> segs30 = WinRtUsageClient.BuildDstSafeDailyWindows(
                new DateTimeOffset(DateTime.Now.Year, DateTime.Now.Month, DateTime.Now.Day, 12, 0, 0, TimeZoneInfo.Local.GetUtcOffset(DateTime.Now)),
                TimeZoneInfo.Local,
                true,
                30);
            int days30 = 0;
            for (int i = 0; i < segs30.Count; i++) days30 += segs30[i].DayCount;
            Assert(days30 == 30, "30-day DST window builder covers exact 30 days");

            System.Diagnostics.Stopwatch sw60 = System.Diagnostics.Stopwatch.StartNew();
            LiveSyncResult sync = WinRtUsageClient.Sync60DayHistoryAsync(null, true, osInfo.SupportsPerDayAsync, CancellationToken.None).GetAwaiter().GetResult();
            sw60.Stop();
            Console.WriteLine("Deep 60d Sync Elapsed: " + sw60.ElapsedMilliseconds + " ms");

            Assert(sync.ProfilesTotal > 0, "ProfilesTotal > 0");
            Assert(sync.ActiveProfiles.Count > 0, "ActiveProfiles > 0");

            LiveSyncProfile wee = null;
            LiveSyncProfile wee30 = null;
            for (int i = 0; i < sync.ActiveProfiles.Count; i++)
            {
                if (sync.ActiveProfiles[i].Meta.Name == "WEECAD95") { wee = sync.ActiveProfiles[i]; break; }
            }
            for (int i = 0; i < sync30.ActiveProfiles.Count; i++)
            {
                if (sync30.ActiveProfiles[i].Meta.Name == "WEECAD95") { wee30 = sync30.ActiveProfiles[i]; break; }
            }
            Assert(wee != null, "WEECAD95 found in live 60-day sync");
            long sumDaily = 0;
            Dictionary<string, long> byDate60 = new Dictionary<string, long>();
            for (int i = 0; i < wee.Daily.Count; i++)
            {
                long tot = wee.Daily[i].SentBytes + wee.Daily[i].RecvBytes;
                sumDaily += tot;
                byDate60[wee.Daily[i].Date] = tot;
            }
            long tot60 = wee.TotalSent60d + wee.TotalRecv60d;
            double relDiff = tot60 > 0 ? Math.Abs(sumDaily - tot60) / (double)tot60 : 0.0;
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "Live WEECAD95 60d Check: DailySum={0:N0} B | Total60d={1:N0} B | Days={2} | RelDiff={3:P4}",
                sumDaily, tot60, wee.Daily.Count, relDiff));
            Assert(wee.Daily.Count >= 50, "Captured >= 50 active days in 60-day window");
            Assert(relDiff < 0.005, "DST-split DailySum matches Total60d within 0.5%");

            // Compare completed days (all except today) between Fast 30d and Deep 60d
            string todayStr = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            long matchSum30 = 0;
            long matchSum60 = 0;
            int overlapped = 0;
            for (int i = 0; i < wee30.Daily.Count; i++)
            {
                StoredDailyEntry d30 = wee30.Daily[i];
                if (d30.Date == todayStr) continue;
                long val60;
                if (byDate60.TryGetValue(d30.Date, out val60))
                {
                    matchSum30 += d30.SentBytes + d30.RecvBytes;
                    matchSum60 += val60;
                    overlapped++;
                }
            }
            Assert(overlapped >= 20, "At least 20 overlapping completed days between 30d and 60d syncs");
            Assert(matchSum30 == matchSum60, string.Format(CultureInfo.InvariantCulture,
                "Fast 30d exact byte parity with Deep 60d on completed days ({0:N0} vs {1:N0})", matchSum30, matchSum60));

            // 90-day chunked Top Apps query must not throw ArgumentException 0x80070057
            List<AppRecord> apps = WinRtUsageClient.QueryTopAppsForRangeAsync(
                DateTime.Now.Date.AddDays(-90),
                DateTime.Now.Date,
                new List<string> { "WEECAD95" },
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(apps.Count > 0, "90-day chunked Top Apps returned >0 records");
            Console.WriteLine("PASS: TestLiveWinRtAccuracyAnd90DayApps");
        }

        [STAThread]
        public static int Main()
        {
            try
            {
                TestOsGuardMatrix();
                TestChunkingAndDstSplit();
                TestVaultPersistenceFilteringAndExports();
                LiveSyncResult sync30 = TestNative30DayFastSyncSpeedAndAccuracy();
                TestLiveWinRtAccuracyAnd90DayApps(sync30);
                Console.WriteLine("ALL TESTS PASSED (" + _passed + " assertions).");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                return 1;
            }
        }
    }
}
