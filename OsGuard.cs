using System;
using System.Runtime.InteropServices;

namespace InternetUsageViewer
{
    public sealed class OsSupportInfo
    {
        public bool IsSupported { get; set; }
        public string OsName { get; set; }
        public int Major { get; set; }
        public int Minor { get; set; }
        public int Build { get; set; }
        public bool SupportsPerDayAsync { get; set; }
        public bool SupportsAppAttribution { get; set; }
        public string UnsupportedReason { get; set; }
    }

    public static class OsGuard
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct RTL_OSVERSIONINFOW
        {
            public int dwOSVersionInfoSize;
            public int dwMajorVersion;
            public int dwMinorVersion;
            public int dwBuildNumber;
            public int dwPlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szCSDVersion;
        }

        [DllImport("ntdll.dll", CharSet = CharSet.Unicode)]
        private static extern int RtlGetVersion(ref RTL_OSVERSIONINFOW versionInfo);

        public static OsSupportInfo Check()
        {
            RTL_OSVERSIONINFOW info = new RTL_OSVERSIONINFOW();
            info.dwOSVersionInfoSize = Marshal.SizeOf(typeof(RTL_OSVERSIONINFOW));
            int status = RtlGetVersion(ref info);
            if (status == 0 && info.dwMajorVersion > 0)
            {
                return EvaluateVersion(info.dwMajorVersion, info.dwMinorVersion, info.dwBuildNumber);
            }

            Version fallback = Environment.OSVersion.Version;
            return EvaluateVersion(fallback.Major, fallback.Minor, fallback.Build);
        }

        public static OsSupportInfo EvaluateVersion(int major, int minor, int build)
        {
            OsSupportInfo res = new OsSupportInfo();
            res.Major = major;
            res.Minor = minor;
            res.Build = build;

            if (major < 6 || (major == 6 && minor < 2))
            {
                res.IsSupported = false;
                res.OsName = string.Format("Windows {0}.{1} (Build {2})", major, minor, build);
                res.SupportsPerDayAsync = false;
                res.SupportsAppAttribution = false;
                res.UnsupportedReason =
                    "Windows 7 or older is not supported.\n\n" +
                    "Internet Usage Viewer requires Windows 8, Windows 8.1, Windows 10, or Windows 11.";
                return res;
            }

            res.IsSupported = true;
            res.UnsupportedReason = string.Empty;

            if (major == 6 && minor == 2)
            {
                res.OsName = "Windows 8";
                res.SupportsPerDayAsync = false;
                res.SupportsAppAttribution = false;
                return res;
            }

            if (major == 6 && minor == 3)
            {
                res.OsName = "Windows 8.1";
                res.SupportsPerDayAsync = true;
                res.SupportsAppAttribution = false;
                return res;
            }

            if (major == 10 && build < 22000)
            {
                res.OsName = "Windows 10";
                res.SupportsPerDayAsync = true;
                res.SupportsAppAttribution = true;
                return res;
            }

            res.OsName = "Windows 11";
            res.SupportsPerDayAsync = true;
            res.SupportsAppAttribution = true;
            return res;
        }
    }
}
