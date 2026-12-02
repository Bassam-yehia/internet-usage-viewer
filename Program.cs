using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace InternetUsageViewer
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            OsSupportInfo osInfo = OsGuard.Check();
            if (!osInfo.IsSupported)
            {
                MessageBox.Show(osInfo.UnsupportedReason, "Unsupported Windows Version", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }

            if (args != null && args.Length > 0)
            {
                if (string.Equals(args[0], "--sync", StringComparison.OrdinalIgnoreCase))
                {
                    return RunHeadlessSync(osInfo);
                }
                if (string.Equals(args[0], "--render-preview", StringComparison.OrdinalIgnoreCase) && args.Length >= 4)
                {
                    return RenderPreviewScreenshots(osInfo, args[1], args[2], args[3]);
                }
            }

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow win = new MainWindow(osInfo, true);
            app.Run(win);
            return 0;
        }

        private static int RunHeadlessSync(OsSupportInfo osInfo)
        {
            try
            {
                HistoryVault vault = new HistoryVault(null);
                HistoryVaultData data = vault.Load();
                LiveSyncResult sync = WinRtUsageClient.SyncHistoryAsync(30, null, false, osInfo.SupportsPerDayAsync, CancellationToken.None).GetAwaiter().GetResult();
                HistoryVault.MergeLiveSync(data, sync, false);
                vault.Save(data);
                return 0;
            }
            catch
            {
                return 2;
            }
        }

        private static int RenderPreviewScreenshots(OsSupportInfo osInfo, string darkPath, string lightPath, string narrowPath)
        {
            Application app = new Application();
            MainWindow win = new MainWindow(osInfo, false);

            // Populate from real HistoryVault if populated, otherwise deterministic sample
            HistoryVault vault = new HistoryVault(null);
            HistoryVaultData data = vault.Load();
            DateTime firstDay, lastDay;
            List<AppRecord> apps = new List<AppRecord>();
            List<AdapterInfo> adapters = new List<AdapterInfo>
            {
                new AdapterInfo { Name = "Wi-Fi", Description = "Intel Wi-Fi", Status = "Up" },
                new AdapterInfo { Name = "Ethernet", Description = "Intel Ethernet", Status = "Disconnected" }
            };

            if (data.DailyEntries.Count > 0)
            {
                lastDay = DateTime.Today;
                firstDay = lastDay.AddDays(-29);
            }
            else
            {
                lastDay = new DateTime(2026, 12, 1);
                firstDay = new DateTime(2026, 11, 24);
                string k1 = UsageFormatter.MakeSourceKey("WEECAD95", "Wi-Fi", "1");
                string k2 = UsageFormatter.MakeSourceKey("BAM", "Wi-Fi", "1");
                string k3 = UsageFormatter.MakeSourceKey("REDMI 15C", "Wi-Fi", "1");
                data.Profiles[k1] = new ProfileMeta { SourceKey = k1, Name = "WEECAD95", AdapterType = "Wi-Fi" };
                data.Profiles[k2] = new ProfileMeta { SourceKey = k2, Name = "BAM", AdapterType = "Wi-Fi" };
                data.Profiles[k3] = new ProfileMeta { SourceKey = k3, Name = "REDMI 15C", AdapterType = "Wi-Fi" };
                long g = 1024L * 1024L * 1024L;
                data.DailyEntries[k1 + "|2026-11-28"] = new StoredDailyEntry { SourceKey = k1, Date = "2026-11-28", SentBytes = 4 * g, RecvBytes = 2 * g, DurationSec = 3600, Origin = "live" };
                data.DailyEntries[k2 + "|2026-11-29"] = new StoredDailyEntry { SourceKey = k2, Date = "2026-11-29", SentBytes = 2 * g, RecvBytes = 3 * g, DurationSec = 3600, Origin = "live" };
                data.DailyEntries[k1 + "|2026-11-30"] = new StoredDailyEntry { SourceKey = k1, Date = "2026-11-30", SentBytes = 7 * g, RecvBytes = 5 * g, DurationSec = 7200, Origin = "live" };
                data.DailyEntries[k3 + "|2026-12-01"] = new StoredDailyEntry { SourceKey = k3, Date = "2026-12-01", SentBytes = 1 * g, RecvBytes = 1 * g, DurationSec = 1800, Origin = "live" };
            }

            win.LoadTestState(data, apps, adapters, firstDay, lastDay);
            win.ShowActivated = false;
            win.Left = -20000;
            win.Top = -20000;
            win.Show();
            RenderElementToPng(win, 1220, 800, darkPath);

            win.ApplyTheme(AppTheme.Light);
            RenderElementToPng(win, 1220, 800, lightPath);

            win.ApplyTheme(AppTheme.Dark);
            RenderElementToPng(win, 820, 560, narrowPath);
            win.Close();
            return 0;
        }

        private static void RenderElementToPng(Window win, double width, double height, string outPath)
        {
            win.Width = width;
            win.Height = height;
            win.UpdateLayout();
            win.Dispatcher.Invoke(delegate {}, System.Windows.Threading.DispatcherPriority.Render);

            FrameworkElement root = win.Content as FrameworkElement;
            if (root == null) return;
            Size sz = new Size(win.ActualWidth > 0 ? win.ActualWidth : width, win.ActualHeight > 0 ? win.ActualHeight : height);
            root.Measure(sz);
            root.Arrange(new Rect(sz));
            root.UpdateLayout();

            int pw = Math.Max(1, (int)Math.Round(sz.Width));
            int ph = Math.Max(1, (int)Math.Round(sz.Height));
            RenderTargetBitmap rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);

            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                Brush bg = win.Background != null ? win.Background : Brushes.Black;
                dc.DrawRectangle(bg, null, new Rect(0, 0, pw, ph));
                dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, pw, ph));
            }
            rtb.Render(dv);

            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
            {
                enc.Save(fs);
            }
        }
    }
}
