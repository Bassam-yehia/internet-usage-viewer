using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace InternetUsageViewer
{
    public sealed class QuerySegment
    {
        public string StartDate { get; set; }
        public string StartIso { get; set; }
        public string EndIso { get; set; }
        public int DayCount { get; set; }
        public bool UsePerDay { get; set; }
    }

    public static class WinRtUsageClient
    {
        private const string SyncScript = @"
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$inv = [System.Globalization.CultureInfo]::InvariantCulture
[System.Threading.Thread]::CurrentThread.CurrentCulture = $inv
[System.Threading.Thread]::CurrentThread.CurrentUICulture = $inv

$dusmStatus = 'Unknown'
try {
    $dusmStatus = [string](Get-Service -Name 'DusmSvc' -ErrorAction Stop).Status
} catch {}

Add-Type -AssemblyName System.Runtime.WindowsRuntime
$asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and
    $_.GetParameters().Count -eq 1 -and
    $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
})[0]

function To-Task {
    param($WinRtTask, [Type]$ResultType)
    $asTask = $asTaskGeneric.MakeGenericMethod($ResultType)
    return $asTask.Invoke($null, @($WinRtTask))
}

$null = [Windows.Networking.Connectivity.NetworkInformation, Windows.Networking.Connectivity, ContentType=WindowsRuntime]
$null = [Windows.Networking.Connectivity.ConnectionProfile, Windows.Networking.Connectivity, ContentType=WindowsRuntime]

$hasAsyncUsage = $false
$hasAttribUsage = $false
$cpType = [Windows.Networking.Connectivity.ConnectionProfile]
if ($cpType.GetMethod('GetNetworkUsageAsync') -ne $null) {
    $hasAsyncUsage = $true
    $null = [Windows.Networking.Connectivity.NetworkUsageStates, Windows.Networking.Connectivity, ContentType=WindowsRuntime]
    $null = [Windows.Networking.Connectivity.DataUsageGranularity, Windows.Networking.Connectivity, ContentType=WindowsRuntime]
    $null = [Windows.Networking.Connectivity.TriStates, Windows.Networking.Connectivity, ContentType=WindowsRuntime]
    $usageListType = [System.Collections.Generic.IReadOnlyList[Windows.Networking.Connectivity.NetworkUsage]]
    $states = New-Object Windows.Networking.Connectivity.NetworkUsageStates
    $states.Shared  = [Windows.Networking.Connectivity.TriStates]::DoNotCare
    $states.Roaming = [Windows.Networking.Connectivity.TriStates]::DoNotCare
}
if ($cpType.GetMethod('GetAttributedNetworkUsageAsync') -ne $null) {
    $hasAttribUsage = $true
}

$segments = @((ConvertFrom-Json $env:NUV_SEGMENTS))
$priorityList = @()
if ($env:NUV_PRIORITY) {
    $priorityList = @((ConvertFrom-Json $env:NUV_PRIORITY))
}
$prioritySet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($pn in $priorityList) {
    if ($pn) { [void]$prioritySet.Add([string]$pn) }
}
$fullSweep = ($env:NUV_FULL -eq '1')

$allProfiles = @([Windows.Networking.Connectivity.NetworkInformation]::GetConnectionProfiles())
$profileCount = $allProfiles.Count

# Select target profiles for Phase-1 fast sync vs Phase-2 full sweep
$targetProfiles = @()
foreach ($p in $allProfiles) {
    if ($fullSweep) {
        $targetProfiles += $p
    } else {
        $conn = ''
        try { $conn = [string]$p.GetNetworkConnectivityLevel() } catch {}
        if (($conn -ne '' -and $conn -ne 'None') -or $prioritySet.Contains([string]$p.ProfileName)) {
            $targetProfiles += $p
        }
    }
}

# Total scan segments (split <=58 days) to filter idle profiles quickly
$scanChunks = @((ConvertFrom-Json $env:NUV_CHUNKS))
$activeProfilesList = @()
$idleKeys = @()

foreach ($p in $targetProfiles) {
    $adapterId = ''
    $ianaType = 0
    if ($null -ne $p.NetworkAdapter) {
        $adapterId = [string]$p.NetworkAdapter.NetworkAdapterId
        $ianaType = [int]$p.NetworkAdapter.IanaInterfaceType
    }

    $totSent = [uint64]0
    $totRecv = [uint64]0
    $totDurTicks = [int64]0

    if ($hasAsyncUsage) {
        $chunkTasks = New-Object 'System.Collections.Generic.List[System.Threading.Tasks.Task]'
        foreach ($ch in $scanChunks) {
            $cs = [DateTimeOffset]::Parse([string]$ch.StartIso, $inv)
            $ce = [DateTimeOffset]::Parse([string]$ch.EndIso, $inv)
            $chunkTasks.Add((To-Task ($p.GetNetworkUsageAsync($cs, $ce, [Windows.Networking.Connectivity.DataUsageGranularity]::Total, $states)) $usageListType))
        }
        if ($chunkTasks.Count -gt 0) {
            try { [System.Threading.Tasks.Task]::WhenAll($chunkTasks).Wait(-1) | Out-Null } catch {}
        }
        foreach ($t in $chunkTasks) {
            if (-not $t.IsFaulted) {
                foreach ($u in @($t.Result)) {
                    $totSent += $u.BytesSent
                    $totRecv += $u.BytesReceived
                    $totDurTicks += $u.ConnectionDuration.Ticks
                }
            }
        }
    } else {
        foreach ($ch in $scanChunks) {
            $cs = [DateTimeOffset]::Parse([string]$ch.StartIso, $inv)
            $ce = [DateTimeOffset]::Parse([string]$ch.EndIso, $inv)
            try {
                $du = $p.GetLocalUsage($cs, $ce)
                $totSent += $du.BytesSent
                $totRecv += $du.BytesReceived
            } catch {}
        }
    }

    if (($totSent + $totRecv) -eq 0) {
        $idleKeys += [PSCustomObject]@{
            name = [string]$p.ProfileName
            adapter_id = $adapterId
            iana_type = $ianaType
            is_wlan = [bool]$p.IsWlanConnectionProfile
            is_wwan = [bool]$p.IsWwanConnectionProfile
        }
        continue
    }

    # Fetch accurate DST-split daily buckets for this active profile
    $dailyOut = @()
    if ($hasAsyncUsage) {
        $segEntries = @()
        $segTasks = New-Object 'System.Collections.Generic.List[System.Threading.Tasks.Task]'
        foreach ($seg in $segments) {
            $ss = [DateTimeOffset]::Parse([string]$seg.StartIso, $inv)
            $se = [DateTimeOffset]::Parse([string]$seg.EndIso, $inv)
            $gran = if ($seg.UsePerDay) { [Windows.Networking.Connectivity.DataUsageGranularity]::PerDay } else { [Windows.Networking.Connectivity.DataUsageGranularity]::Total }
            $tsk = To-Task ($p.GetNetworkUsageAsync($ss, $se, $gran, $states)) $usageListType
            $segTasks.Add($tsk)
            $segEntries += [PSCustomObject]@{ seg = $seg; task = $tsk }
        }
        if ($segTasks.Count -gt 0) {
            try { [System.Threading.Tasks.Task]::WhenAll($segTasks).Wait(-1) | Out-Null } catch {}
        }
        foreach ($entry in $segEntries) {
            if ($entry.task.IsFaulted) { continue }
            $list = @($entry.task.Result)
            $segBaseDate = [DateTime]::ParseExact([string]$entry.seg.StartDate, 'yyyy-MM-dd', $inv)
            for ($i = 0; $i -lt $list.Count; $i++) {
                $d = $list[$i]
                if (($d.BytesSent + $d.BytesReceived) -gt 0) {
                    $dStr = $segBaseDate.AddDays($i).ToString('yyyy-MM-dd', $inv)
                    $dailyOut += [PSCustomObject]@{
                        date = $dStr
                        sent = [uint64]$d.BytesSent
                        recv = [uint64]$d.BytesReceived
                        duration_sec = [math]::Round($d.ConnectionDuration.TotalSeconds, 1)
                    }
                }
            }
        }
    } else {
        # Windows 8.0 GetLocalUsage fallback per day
        foreach ($seg in $segments) {
            $ss = [DateTimeOffset]::Parse([string]$seg.StartIso, $inv)
            $se = [DateTimeOffset]::Parse([string]$seg.EndIso, $inv)
            try {
                $du = $p.GetLocalUsage($ss, $se)
                if (($du.BytesSent + $du.BytesReceived) -gt 0) {
                    $dailyOut += [PSCustomObject]@{
                        date = [string]$seg.StartDate
                        sent = [uint64]$du.BytesSent
                        recv = [uint64]$du.BytesReceived
                        duration_sec = 0.0
                    }
                }
            } catch {}
        }
    }

    $connLevel = ''
    try { $connLevel = [string]$p.GetNetworkConnectivityLevel() } catch {}

    $activeProfilesList += [PSCustomObject]@{
        name = [string]$p.ProfileName
        adapter_id = $adapterId
        iana_type = $ianaType
        is_wlan = [bool]$p.IsWlanConnectionProfile
        is_wwan = [bool]$p.IsWwanConnectionProfile
        connectivity = $connLevel
        sent = $totSent
        recv = $totRecv
        duration_sec = [math]::Round(([TimeSpan]::FromTicks($totDurTicks)).TotalSeconds, 1)
        daily = $dailyOut
    }
}

$adaptersOut = @()
try {
    foreach ($na in (Get-NetAdapter -ErrorAction SilentlyContinue)) {
        $adaptersOut += [PSCustomObject]@{
            name = [string]$na.Name
            desc = [string]$na.InterfaceDescription
            status = [string]$na.Status
            guid = [string]$na.InterfaceGuid
        }
    }
} catch {}

$payload = [PSCustomObject]@{
    query_start = [string]$scanChunks[0].StartIso
    query_end = [string]$scanChunks[$scanChunks.Count - 1].EndIso
    dusm_status = $dusmStatus
    supports_apps = $hasAttribUsage
    profiles_total = $profileCount
    profiles = $activeProfilesList
    idle = $idleKeys
    adapters = $adaptersOut
}

$payload | ConvertTo-Json -Depth 6 -Compress
";

        private const string TopAppsScript = @"
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$inv = [System.Globalization.CultureInfo]::InvariantCulture
[System.Threading.Thread]::CurrentThread.CurrentCulture = $inv
[System.Threading.Thread]::CurrentThread.CurrentUICulture = $inv

Add-Type -AssemblyName System.Runtime.WindowsRuntime
$asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and
    $_.GetParameters().Count -eq 1 -and
    $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
})[0]

function To-Task {
    param($WinRtTask, [Type]$ResultType)
    $asTask = $asTaskGeneric.MakeGenericMethod($ResultType)
    return $asTask.Invoke($null, @($WinRtTask))
}

$null = [Windows.Networking.Connectivity.NetworkInformation, Windows.Networking.Connectivity, ContentType=WindowsRuntime]
$null = [Windows.Networking.Connectivity.ConnectionProfile, Windows.Networking.Connectivity, ContentType=WindowsRuntime]

if ([Windows.Networking.Connectivity.ConnectionProfile].GetMethod('GetAttributedNetworkUsageAsync') -eq $null) {
    Write-Output '{""supports_apps"":false,""apps"":[]}'
    exit 0
}

$null = [Windows.Networking.Connectivity.NetworkUsageStates, Windows.Networking.Connectivity, ContentType=WindowsRuntime]
$null = [Windows.Networking.Connectivity.TriStates, Windows.Networking.Connectivity, ContentType=WindowsRuntime]
$attrListType = [System.Collections.Generic.IReadOnlyList[Windows.Networking.Connectivity.AttributedNetworkUsage]]
$states = New-Object Windows.Networking.Connectivity.NetworkUsageStates
$states.Shared  = [Windows.Networking.Connectivity.TriStates]::DoNotCare
$states.Roaming = [Windows.Networking.Connectivity.TriStates]::DoNotCare

$targetNames = @((ConvertFrom-Json $env:NUV_APP_PROFILES))
$nameSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($n in $targetNames) { if ($n) { [void]$nameSet.Add([string]$n) } }

$chunks = @((ConvertFrom-Json $env:NUV_CHUNKS))
$allProfiles = @([Windows.Networking.Connectivity.NetworkInformation]::GetConnectionProfiles())

$results = @()
foreach ($p in $allProfiles) {
    if (-not $nameSet.Contains([string]$p.ProfileName)) { continue }
    $tasks = New-Object 'System.Collections.Generic.List[System.Threading.Tasks.Task]'
    foreach ($ch in $chunks) {
        $cs = [DateTimeOffset]::Parse([string]$ch.StartIso, $inv)
        $ce = [DateTimeOffset]::Parse([string]$ch.EndIso, $inv)
        $tasks.Add((To-Task ($p.GetAttributedNetworkUsageAsync($cs, $ce, $states)) $attrListType))
    }
    if ($tasks.Count -gt 0) {
        try { [System.Threading.Tasks.Task]::WhenAll($tasks).Wait(-1) | Out-Null } catch {}
    }
    foreach ($t in $tasks) {
        if (-not $t.IsFaulted) {
            foreach ($a in @($t.Result)) {
                if (($a.BytesSent + $a.BytesReceived) -gt 0) {
                    $results += [PSCustomObject]@{
                        source = [string]$p.ProfileName
                        name = [string]$a.AttributionName
                        id = [string]$a.AttributionId
                        sent = [uint64]$a.BytesSent
                        recv = [uint64]$a.BytesReceived
                    }
                }
            }
        }
    }
}

$out = [PSCustomObject]@{
    supports_apps = $true
    apps = $results
}
$out | ConvertTo-Json -Depth 4 -Compress
";

        public static string ResolvePowerShellExe()
        {
            string sysRoot = Environment.GetEnvironmentVariable("SystemRoot");
            if (string.IsNullOrEmpty(sysRoot))
            {
                sysRoot = @"C:\Windows";
            }
            string builtin = Path.Combine(sysRoot, @"System32\WindowsPowerShell\v1.0\powershell.exe");
            if (File.Exists(builtin))
            {
                return builtin;
            }
            return "powershell.exe";
        }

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
            List<QuerySegment> segments = new List<QuerySegment>();
            DateTime today = nowLocal.Date;
            DateTime earliestBoundary = today.AddDays(-60);
            DateTime perDayMin = today.AddDays(-59);

            if (!supportsPerDayAsync)
            {
                // Windows 8.0: emit 1-day segments for GetLocalUsage
                for (DateTime d = earliestBoundary; d <= today; d = d.AddDays(1))
                {
                    DateTimeOffset sOff = CreateLocalMidnight(d, tz);
                    DateTimeOffset eOff = (d == today) ? nowLocal : CreateLocalMidnight(d.AddDays(1), tz);
                    QuerySegment seg = new QuerySegment();
                    seg.StartDate = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    seg.StartIso = sOff.ToString("o", CultureInfo.InvariantCulture);
                    seg.EndIso = eOff.ToString("o", CultureInfo.InvariantCulture);
                    seg.DayCount = 1;
                    seg.UsePerDay = false;
                    segments.Add(seg);
                }
                return segments;
            }

            // Boundary day -60 queried safely via Total
            DateTimeOffset bStart = CreateLocalMidnight(earliestBoundary, tz);
            DateTimeOffset bEnd = CreateLocalMidnight(perDayMin, tz);
            segments.Add(new QuerySegment
            {
                StartDate = earliestBoundary.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                StartIso = bStart.ToString("o", CultureInfo.InvariantCulture),
                EndIso = bEnd.ToString("o", CultureInfo.InvariantCulture),
                DayCount = 1,
                UsePerDay = false
            });

            // Days -59 .. today split cleanly around any DST transition days
            DateTime cur = perDayMin;
            while (cur <= today)
            {
                TimeSpan offCur = tz.GetUtcOffset(cur);
                TimeSpan offNext = tz.GetUtcOffset(cur.AddDays(1));
                if (offCur != offNext)
                {
                    // Single DST transition day queried via Total (exact 23h or 25h calendar day)
                    DateTimeOffset tStart = new DateTimeOffset(cur, offCur);
                    DateTimeOffset tEnd = (cur == today) ? nowLocal : new DateTimeOffset(cur.AddDays(1), offNext);
                    segments.Add(new QuerySegment
                    {
                        StartDate = cur.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        StartIso = tStart.ToString("o", CultureInfo.InvariantCulture),
                        EndIso = tEnd.ToString("o", CultureInfo.InvariantCulture),
                        DayCount = 1,
                        UsePerDay = false
                    });
                    cur = cur.AddDays(1);
                    continue;
                }

                // Accumulate contiguous uniform-offset days up to 58 days max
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
                    StartIso = rStart.ToString("o", CultureInfo.InvariantCulture),
                    EndIso = rEnd.ToString("o", CultureInfo.InvariantCulture),
                    DayCount = runCount,
                    UsePerDay = runCount > 1
                });
                cur = runEnd.AddDays(1);
            }

            return segments;
        }

        public static Task<LiveSyncResult> Sync60DayHistoryAsync(
            IEnumerable<string> priorityProfileNames,
            bool fullSweep,
            bool supportsPerDayAsync,
            CancellationToken ct)
        {
            return Task.Factory.StartNew(delegate
            {
                DateTimeOffset nowLocal = DateTimeOffset.Now;
                TimeZoneInfo tz = TimeZoneInfo.Local;
                List<QuerySegment> dailySegments = BuildDstSafeDailyWindows(nowLocal, tz, supportsPerDayAsync);
                List<QuerySegment> scanChunks = BuildChunkedRangeWindows(nowLocal.Date.AddDays(-60), nowLocal.Date, nowLocal, tz);

                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, string> extraEnv = new Dictionary<string, string>();
                extraEnv["NUV_SEGMENTS"] = ser.Serialize(dailySegments);
                extraEnv["NUV_CHUNKS"] = ser.Serialize(scanChunks);
                extraEnv["NUV_FULL"] = fullSweep ? "1" : "0";
                List<string> prio = priorityProfileNames != null
                    ? new List<string>(priorityProfileNames)
                    : new List<string>();
                extraEnv["NUV_PRIORITY"] = ser.Serialize(prio);

                string json = RunPowerShell(SyncScript, extraEnv, 180000, ct);
                return ParseSyncPayload(json);
            }, ct);
        }

        public static Task<List<AppRecord>> QueryTopAppsForRangeAsync(
            DateTime firstDay,
            DateTime lastDay,
            IList<string> activeProfileNames,
            CancellationToken ct)
        {
            return Task.Factory.StartNew(delegate
            {
                if (activeProfileNames == null || activeProfileNames.Count == 0)
                {
                    return new List<AppRecord>();
                }
                DateTimeOffset nowLocal = DateTimeOffset.Now;
                TimeZoneInfo tz = TimeZoneInfo.Local;
                DateTime clampedFirst = firstDay.Date;
                DateTime clampedLast = lastDay.Date > nowLocal.Date ? nowLocal.Date : lastDay.Date;
                if (clampedFirst > clampedLast)
                {
                    return new List<AppRecord>();
                }

                List<QuerySegment> chunks = BuildChunkedRangeWindows(clampedFirst, clampedLast, nowLocal, tz);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, string> extraEnv = new Dictionary<string, string>();
                extraEnv["NUV_CHUNKS"] = ser.Serialize(chunks);
                extraEnv["NUV_APP_PROFILES"] = ser.Serialize(activeProfileNames);

                string json = RunPowerShell(TopAppsScript, extraEnv, 120000, ct);
                return ParseTopAppsPayload(json);
            }, ct);
        }

        private static string RunPowerShell(
            string script,
            Dictionary<string, string> extraEnv,
            int timeoutMs,
            CancellationToken ct)
        {
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = ResolvePowerShellExe();
            psi.Arguments = "-NoProfile -MTA -ExecutionPolicy Bypass -EncodedCommand " + encoded;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            foreach (KeyValuePair<string, string> kv in extraEnv)
            {
                psi.EnvironmentVariables[kv.Key] = kv.Value;
            }

            using (Process proc = new Process())
            {
                proc.StartInfo = psi;
                proc.Start();

                StringBuilder outSb = new StringBuilder();
                StringBuilder errSb = new StringBuilder();
                Task outTask = Task.Factory.StartNew(delegate { outSb.Append(proc.StandardOutput.ReadToEnd()); });
                Task errTask = Task.Factory.StartNew(delegate { errSb.Append(proc.StandardError.ReadToEnd()); });

                int waited = 0;
                while (!proc.WaitForExit(150))
                {
                    waited += 150;
                    if (ct.IsCancellationRequested)
                    {
                        try { proc.Kill(); } catch {}
                        ct.ThrowIfCancellationRequested();
                    }
                    if (waited >= timeoutMs)
                    {
                        try { proc.Kill(); } catch {}
                        throw new TimeoutException("Windows Data Usage query timed out.");
                    }
                }
                Task.WaitAll(outTask, errTask);

                if (proc.ExitCode != 0)
                {
                    string errText = errSb.ToString().Trim();
                    if (string.IsNullOrEmpty(errText)) errText = outSb.ToString().Trim();
                    throw new InvalidOperationException("Windows Data Usage query failed:\n" + errText);
                }

                string result = outSb.ToString().Trim();
                if (string.IsNullOrEmpty(result))
                {
                    throw new InvalidOperationException("Windows Data Usage query returned empty output.");
                }
                return result;
            }
        }

        private static IEnumerable AsEnumerable(object val)
        {
            if (val == null) return new object[0];
            ArrayList arr = val as ArrayList;
            if (arr != null) return arr;
            object[] objArr = val as object[];
            if (objArr != null) return objArr;
            return new object[] { val };
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            object v;
            return (d != null && d.TryGetValue(key, out v) && v != null) ? Convert.ToString(v, CultureInfo.InvariantCulture) : string.Empty;
        }

        private static long GetLong(Dictionary<string, object> d, string key)
        {
            object v;
            return (d != null && d.TryGetValue(key, out v) && v != null) ? Convert.ToInt64(v, CultureInfo.InvariantCulture) : 0L;
        }

        private static int GetInt(Dictionary<string, object> d, string key)
        {
            object v;
            return (d != null && d.TryGetValue(key, out v) && v != null) ? Convert.ToInt32(v, CultureInfo.InvariantCulture) : 0;
        }

        private static double GetDouble(Dictionary<string, object> d, string key)
        {
            object v;
            return (d != null && d.TryGetValue(key, out v) && v != null) ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : 0.0;
        }

        private static bool GetBool(Dictionary<string, object> d, string key)
        {
            object v;
            return (d != null && d.TryGetValue(key, out v) && v != null) && Convert.ToBoolean(v, CultureInfo.InvariantCulture);
        }

        public static LiveSyncResult ParseSyncPayload(string json)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            Dictionary<string, object> root = ser.Deserialize<Dictionary<string, object>>(json);

            LiveSyncResult res = new LiveSyncResult();
            res.QueryStartIso = GetStr(root, "query_start");
            res.QueryEndIso = GetStr(root, "query_end");
            res.DusmStatus = GetStr(root, "dusm_status");
            res.SupportsApps = GetBool(root, "supports_apps");
            res.ProfilesTotal = GetInt(root, "profiles_total");

            object rawProfiles;
            if (root.TryGetValue("profiles", out rawProfiles))
            {
                foreach (object item in AsEnumerable(rawProfiles))
                {
                    Dictionary<string, object> pd = item as Dictionary<string, object>;
                    if (pd == null) continue;

                    string name = GetStr(pd, "name");
                    if (string.IsNullOrEmpty(name)) name = "Unnamed Network";
                    string adapterId = GetStr(pd, "adapter_id");
                    string adapterType = UsageFormatter.ResolveAdapterType(
                        GetInt(pd, "iana_type"),
                        GetBool(pd, "is_wlan"),
                        GetBool(pd, "is_wwan"));

                    ProfileMeta meta = new ProfileMeta
                    {
                        Name = name,
                        AdapterId = adapterId,
                        AdapterType = adapterType,
                        Connectivity = GetStr(pd, "connectivity"),
                        SourceKey = UsageFormatter.MakeSourceKey(name, adapterType, adapterId)
                    };

                    LiveSyncProfile lp = new LiveSyncProfile();
                    lp.Meta = meta;
                    lp.TotalSent60d = GetLong(pd, "sent");
                    lp.TotalRecv60d = GetLong(pd, "recv");
                    lp.TotalDuration60d = GetDouble(pd, "duration_sec");

                    object rawDaily;
                    if (pd.TryGetValue("daily", out rawDaily))
                    {
                        foreach (object dObj in AsEnumerable(rawDaily))
                        {
                            Dictionary<string, object> dd = dObj as Dictionary<string, object>;
                            if (dd == null) continue;
                            lp.Daily.Add(new StoredDailyEntry
                            {
                                SourceKey = meta.SourceKey,
                                Date = GetStr(dd, "date"),
                                SentBytes = GetLong(dd, "sent"),
                                RecvBytes = GetLong(dd, "recv"),
                                DurationSec = GetDouble(dd, "duration_sec"),
                                Origin = "live"
                            });
                        }
                    }
                    res.ActiveProfiles.Add(lp);
                }
            }

            object rawIdle;
            if (root.TryGetValue("idle", out rawIdle))
            {
                foreach (object item in AsEnumerable(rawIdle))
                {
                    Dictionary<string, object> idDict = item as Dictionary<string, object>;
                    if (idDict == null) continue;
                    string name = GetStr(idDict, "name");
                    string aType = UsageFormatter.ResolveAdapterType(
                        GetInt(idDict, "iana_type"),
                        GetBool(idDict, "is_wlan"),
                        GetBool(idDict, "is_wwan"));
                    res.ScannedIdleKeys.Add(UsageFormatter.MakeSourceKey(name, aType, GetStr(idDict, "adapter_id")));
                }
            }

            object rawAdapters;
            if (root.TryGetValue("adapters", out rawAdapters))
            {
                foreach (object item in AsEnumerable(rawAdapters))
                {
                    Dictionary<string, object> ad = item as Dictionary<string, object>;
                    if (ad == null) continue;
                    res.Adapters.Add(new AdapterInfo
                    {
                        Name = GetStr(ad, "name"),
                        Description = GetStr(ad, "desc"),
                        Status = GetStr(ad, "status"),
                        Guid = GetStr(ad, "guid")
                    });
                }
            }

            return res;
        }

        public static List<AppRecord> ParseTopAppsPayload(string json)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            Dictionary<string, object> root = ser.Deserialize<Dictionary<string, object>>(json);

            List<AppRecord> list = new List<AppRecord>();
            object rawApps;
            if (root != null && root.TryGetValue("apps", out rawApps))
            {
                foreach (object item in AsEnumerable(rawApps))
                {
                    Dictionary<string, object> ad = item as Dictionary<string, object>;
                    if (ad == null) continue;
                    string srcName = GetStr(ad, "source");
                    string rawName = GetStr(ad, "name");
                    string attrId = GetStr(ad, "id");
                    AppRecord rec = new AppRecord
                    {
                        DisplayName = UsageFormatter.ResolveFriendlyAppName(rawName, attrId),
                        AttributionId = string.IsNullOrEmpty(attrId) ? "(System)" : attrId,
                        SentBytes = GetLong(ad, "sent"),
                        RecvBytes = GetLong(ad, "recv")
                    };
                    if (!string.IsNullOrEmpty(srcName))
                    {
                        rec.Sources.Add(srcName);
                    }
                    list.Add(rec);
                }
            }
            return list;
        }
    }
}
