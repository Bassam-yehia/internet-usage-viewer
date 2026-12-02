using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace InternetUsageViewer
{
    public sealed class SourceRowVm
    {
        public string SourceKey { get; set; }
        public string Name { get; set; }
        public string AdapterType { get; set; }
        public string SentText { get; set; }
        public string RecvText { get; set; }
        public string TotalText { get; set; }
        public string ShareText { get; set; }
        public string DurationText { get; set; }
        public long SentBytes { get; set; }
        public long RecvBytes { get; set; }
        public long TotalBytes { get; set; }
        public double SharePct { get; set; }
        public double DurationSec { get; set; }
    }

    public sealed class DailyRowVm
    {
        public string Date { get; set; }
        public string Day { get; set; }
        public string Origin { get; set; }
        public string Sources { get; set; }
        public string SentText { get; set; }
        public string RecvText { get; set; }
        public string TotalText { get; set; }
        public string Bar { get; set; }
        public long SentBytes { get; set; }
        public long RecvBytes { get; set; }
        public long TotalBytes { get; set; }
    }

    public sealed class AppRowVm
    {
        public string Application { get; set; }
        public string Sources { get; set; }
        public string SentText { get; set; }
        public string RecvText { get; set; }
        public string TotalText { get; set; }
        public string AttributionId { get; set; }
        public long SentBytes { get; set; }
        public long RecvBytes { get; set; }
        public long TotalBytes { get; set; }
        public bool IsUnattributedDelta { get; set; }
    }

    public sealed class MainWindow : Window
    {
        private readonly OsSupportInfo _osInfo;
        private readonly HistoryVault _vault;
        private HistoryVaultData _vaultData;
        private List<AdapterInfo> _adapters = new List<AdapterInfo>();
        private string _dusmStatus = "Unknown";
        private string _lastSyncStartIso = string.Empty;
        private string _lastSyncEndIso = string.Empty;

        private ThemePalette _palette = AppTheme.Dark;
        private string _unitMode = "both";
        private UsageReport _currentReport;
        private List<AppRecord> _currentApps = new List<AppRecord>();
        private readonly Dictionary<string, List<AppRecord>> _appsCache = new Dictionary<string, List<AppRecord>>();
        private bool _suppressDateEvents;

        private CancellationTokenSource _syncCts;
        private CancellationTokenSource _appsCts;
        private readonly DispatcherTimer _elapsedTimer;
        private DateTime _syncStartedUtc;
        private bool _hasDoneDeep60dSync;
        private bool _deepBackfillTriggered;
        private bool _isDeepSyncRunning;

        // UI Controls
        private TextBlock _lblAdapters;
        private Button _btnTheme;
        private CheckBox _chkAutoArchive;
        private DatePicker _dpFirst;
        private DatePicker _dpLast;
        private SourceFilterControl _sourceFilter;
        private Button _btnApply;
        private Button _btnRefresh;
        private Button _btnDeepSync;
        private ToggleButton _unitBoth;
        private ToggleButton _unitBinary;
        private ToggleButton _unitDecimal;

        private TextBlock _kpiTotalVal;
        private TextBlock _kpiTotalSub;
        private TextBlock _kpiSentVal;
        private TextBlock _kpiSentSub;
        private TextBlock _kpiRecvVal;
        private TextBlock _kpiRecvSub;
        private TextBlock _kpiScopeVal;
        private TextBlock _kpiScopeSub;

        private Grid _overviewChartsGrid;
        private Border _emptyOverlay;
        private DailyBarChart _dailyChart;
        private SourceDonutChart _donutChart;
        private RatioSplitBar _ratioBar;

        private DataGrid _gridSources;
        private DataGrid _gridDaily;
        private DataGrid _gridApps;
        private TextBox _txtAppSearch;
        private TextBlock _lblAppsNotice;

        private TextBlock _lblStatus;
        private TextBlock _lblVaultCoverage;
        private ProgressBar _progress;

        public MainWindow(OsSupportInfo osInfo, bool autoSyncOnLoad)
        {
            _osInfo = osInfo != null ? osInfo : OsGuard.Check();
            _vault = new HistoryVault(null);
            _vaultData = new HistoryVaultData();

            Title = "Internet Data Usage Viewer";
            Width = 1220;
            Height = 800;
            MinWidth = 800;
            MinHeight = 540;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily("Segoe UI");

            try
            {
                string exeDir = AppDomain.CurrentDomain.BaseDirectory;
                string icoPath = Path.Combine(exeDir, "app.ico");
                if (File.Exists(icoPath))
                {
                    Icon = new BitmapImage(new Uri(icoPath, UriKind.Absolute));
                }
            }
            catch {}

            AppTheme.ApplyToResources(Resources, _palette);
            SetResourceReference(BackgroundProperty, "BgAppBrush");
            SetResourceReference(ForegroundProperty, "TextPrimaryBrush");

            _elapsedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _elapsedTimer.Tick += delegate { UpdateSyncElapsed(); };

            BuildUi();
            ApplyTheme(_palette);

            if (autoSyncOnLoad)
            {
                Loaded += delegate { OnWindowLoaded(); };
            }
            Closing += delegate { CancelBackgroundWork(); };
        }

        private void BuildUi()
        {
            DockPanel root = new DockPanel { Margin = new Thickness(16, 12, 16, 10) };

            // 1. Header Bar (responsive WrapPanel prevents title clipping on narrow screens)
            WrapPanel header = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };

            StackPanel titleStack = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 4) };
            TextBlock lblTitle = new TextBlock { Text = "Internet Data Usage Viewer", FontSize = 19, FontWeight = FontWeights.ExtraBold, TextTrimming = TextTrimming.CharacterEllipsis };
            lblTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            TextBlock lblSub = new TextBlock { Text = "All Windows Internet Sources • Accurate DST-Safe Tracking & Persistent History Vault", FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
            lblSub.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            titleStack.Children.Add(lblTitle);
            titleStack.Children.Add(lblSub);
            header.Children.Add(titleStack);

            WrapPanel rightHdr = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            Border badgeBorder = MakeCardBorder(8, new Thickness(10, 5, 10, 5));
            badgeBorder.Margin = new Thickness(0, 2, 8, 2);
            _lblAdapters = new TextBlock
            {
                Text = _osInfo.OsName + " • Checking adapters...",
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            _lblAdapters.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            badgeBorder.Child = _lblAdapters;
            rightHdr.Children.Add(badgeBorder);

            _chkAutoArchive = new CheckBox
            {
                Content = "Auto-Archive Daily",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 2, 10, 2),
                Cursor = Cursors.Hand,
                IsChecked = AutoArchiveManager.IsEnabled(),
                ToolTip = "Run a silent 1-second daily sync at Windows sign-in so usage history is kept beyond Windows' 60-day limit."
            };
            _chkAutoArchive.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
            _chkAutoArchive.Click += delegate { OnAutoArchiveToggled(); };
            rightHdr.Children.Add(_chkAutoArchive);

            Style secBtnStyle = AppTheme.MakeRoundedButtonStyle("BgInputBrush", "TextPrimaryBrush", "BgHoverBrush", "BorderBrushKey", 8, new Thickness(11, 5, 11, 5));
            _btnTheme = new Button { Content = "☀ Light", Style = secBtnStyle, Margin = new Thickness(0, 2, 6, 2) };
            _btnTheme.Click += delegate { ToggleTheme(); };
            rightHdr.Children.Add(_btnTheme);

            Button btnAbout = new Button { Content = "?", Width = 32, Style = secBtnStyle, Margin = new Thickness(0, 2, 0, 2), ToolTip = "About units, Windows 8/10/11 support & History Vault" };
            btnAbout.Click += delegate { ShowAbout(); };
            rightHdr.Children.Add(btnAbout);

            header.Children.Add(rightHdr);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            // 2. Controls Card (responsive WrapPanels)
            Border ctrlCard = MakeCardBorder(12, new Thickness(12, 10, 12, 10));
            ctrlCard.Margin = new Thickness(0, 0, 0, 10);
            StackPanel ctrlStack = new StackPanel { Orientation = Orientation.Vertical };

            // Row A: Dates + Source dropdown + Actions
            WrapPanel rowA = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            DateTime today = DateTime.Today;
            _dpFirst = new DatePicker
            {
                SelectedDate = today.AddDays(-29),
                DisplayDateEnd = today,
                Width = 128,
                Margin = new Thickness(6, 2, 10, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            _dpLast = new DatePicker
            {
                SelectedDate = today,
                DisplayDateEnd = today,
                Width = 128,
                Margin = new Thickness(6, 2, 10, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            _dpFirst.SelectedDateChanged += delegate { if (!_suppressDateEvents) OnDateSelectionChanged(); };
            _dpLast.SelectedDateChanged += delegate { if (!_suppressDateEvents) OnDateSelectionChanged(); };

            rowA.Children.Add(MakeMutedLabel("First Day:"));
            rowA.Children.Add(_dpFirst);
            rowA.Children.Add(MakeMutedLabel("Last Day:"));
            rowA.Children.Add(_dpLast);

            _sourceFilter = new SourceFilterControl();
            _sourceFilter.SelectionChanged += delegate { RebuildCurrentReport(false); };
            _sourceFilter.DropdownButton.Margin = new Thickness(0, 2, 8, 2);
            rowA.Children.Add(_sourceFilter.DropdownButton);

            Style primBtnStyle = AppTheme.MakeRoundedButtonStyle("AccentBtnBrush", "WhiteBrush", "AccentBtnHoverBrush", "AccentBtnBrush", 8, new Thickness(14, 6, 14, 6));
            _btnApply = new Button { Content = "Check Usage", Style = primBtnStyle, Margin = new Thickness(0, 2, 6, 2) };
            _btnApply.Click += delegate { OnDateSelectionChanged(); };
            rowA.Children.Add(_btnApply);

            _btnRefresh = new Button { Content = "↻ Sync 30d", Style = secBtnStyle, Margin = new Thickness(0, 2, 6, 2), ToolTip = "Fast native WinRT scan of recent 30-day usage (~4s)" };
            _btnRefresh.Click += delegate { StartLiveSync(false); };
            rowA.Children.Add(_btnRefresh);

            _btnDeepSync = new Button { Content = "Deep Sync 60d", Style = secBtnStyle, Margin = new Thickness(0, 2, 8, 2), ToolTip = "Full 60-day scan across all saved Windows profiles" };
            _btnDeepSync.Click += delegate { _hasDoneDeep60dSync = false; StartLiveSync(true); };
            rowA.Children.Add(_btnDeepSync);

            Button btnCopy = new Button { Content = "Copy Summary", Style = secBtnStyle, Margin = new Thickness(0, 2, 6, 2) };
            btnCopy.Click += delegate { CopySummary(); };
            rowA.Children.Add(btnCopy);

            Button btnCsv = new Button { Content = "Export CSV", Style = secBtnStyle, Margin = new Thickness(0, 2, 0, 2) };
            btnCsv.Click += delegate { ExportCsv(); };
            rowA.Children.Add(btnCsv);

            ctrlStack.Children.Add(rowA);

            // Row B: Quick Ranges + Unit Toggle
            DockPanel rowB = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };

            WrapPanel unitPanel = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(unitPanel, Dock.Right);
            unitPanel.Children.Add(MakeMutedLabel("Units: "));

            Style unitStyle = AppTheme.MakeToggleChipStyle(7, new Thickness(10, 4, 10, 4));
            _unitBoth = new ToggleButton { Content = "Both", Style = unitStyle, IsChecked = true, Margin = new Thickness(2) };
            _unitBinary = new ToggleButton { Content = "Windows GiB", Style = unitStyle, Margin = new Thickness(2) };
            _unitDecimal = new ToggleButton { Content = "ISP GB", Style = unitStyle, Margin = new Thickness(2) };
            _unitBoth.Click += delegate { SetUnitMode("both"); };
            _unitBinary.Click += delegate { SetUnitMode("binary"); };
            _unitDecimal.Click += delegate { SetUnitMode("decimal"); };
            unitPanel.Children.Add(_unitBoth);
            unitPanel.Children.Add(_unitBinary);
            unitPanel.Children.Add(_unitDecimal);

            WrapPanel presetPanel = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            presetPanel.Children.Add(MakeMutedLabel("Quick Ranges: "));
            Style presetStyle = AppTheme.MakeRoundedButtonStyle("BgInputBrush", "AccentBlueBrush", "BgHoverBrush", "BorderBrushKey", 7, new Thickness(9, 4, 9, 4));
            string[,] presets = new string[,]
            {
                { "Today", "today" },
                { "7 Days", "7d" },
                { "14 Days", "14d" },
                { "30 Days", "30d" },
                { "60 Days", "60d" },
                { "This Month", "this_month" },
                { "Last Month", "last_month" },
                { "All History", "all_history" }
            };
            for (int i = 0; i < presets.GetLength(0); i++)
            {
                string label = presets[i, 0];
                string key = presets[i, 1];
                Button pb = new Button { Content = label, Style = presetStyle, Margin = new Thickness(3, 2, 3, 2) };
                AttachPresetClick(pb, key);
                presetPanel.Children.Add(pb);
            }

            rowB.Children.Add(unitPanel);
            rowB.Children.Add(presetPanel);
            ctrlStack.Children.Add(rowB);

            // Row C: Source chips wrap bar
            _sourceFilter.Margin = new Thickness(0, 6, 0, 0);
            ctrlStack.Children.Add(_sourceFilter);

            ctrlCard.Child = ctrlStack;
            DockPanel.SetDock(ctrlCard, Dock.Top);
            root.Children.Add(ctrlCard);

            // 3. KPI Cards
            Grid kpiGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            for (int c = 0; c < 4; c++)
            {
                kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }

            kpiGrid.Children.Add(MakeKpiCard("TOTAL DATA USED", "AccentBlueBrush", new Thickness(0, 0, 8, 0), 0, out _kpiTotalVal, out _kpiTotalSub));
            kpiGrid.Children.Add(MakeKpiCard("UPLOADED (SENT)", "AccentPurpleBrush", new Thickness(0, 0, 8, 0), 1, out _kpiSentVal, out _kpiSentSub));
            kpiGrid.Children.Add(MakeKpiCard("DOWNLOADED (RECEIVED)", "AccentGreenBrush", new Thickness(0, 0, 8, 0), 2, out _kpiRecvVal, out _kpiRecvSub));
            kpiGrid.Children.Add(MakeKpiCard("WINDOW & SOURCES", "AccentAmberBrush", new Thickness(0), 3, out _kpiScopeVal, out _kpiScopeSub));

            DockPanel.SetDock(kpiGrid, Dock.Top);
            root.Children.Add(kpiGrid);

            // 5. Status Bar (dock bottom before main tabs fill remaining space)
            DockPanel statusBar = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            _progress = new ProgressBar { IsIndeterminate = true, Width = 150, Height = 8, Visibility = Visibility.Collapsed, Margin = new Thickness(10, 0, 0, 0) };
            DockPanel.SetDock(_progress, Dock.Right);

            _lblVaultCoverage = new TextBlock { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            _lblVaultCoverage.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            DockPanel.SetDock(_lblVaultCoverage, Dock.Right);

            _lblStatus = new TextBlock { Text = "Ready.", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            _lblStatus.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

            statusBar.Children.Add(_progress);
            statusBar.Children.Add(_lblVaultCoverage);
            statusBar.Children.Add(_lblStatus);
            DockPanel.SetDock(statusBar, Dock.Bottom);
            root.Children.Add(statusBar);

            // 4. Tabs
            TabControl tabs = new TabControl();
            tabs.SetResourceReference(Control.BackgroundProperty, "BgCardBrush");
            tabs.SetResourceReference(Control.BorderBrushProperty, "BorderBrushKey");
            tabs.BorderThickness = new Thickness(1);

            // Tab 1: Overview & Charts
            Grid ovContainer = new Grid { Margin = new Thickness(10) };
            _overviewChartsGrid = new Grid();
            _overviewChartsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64, GridUnitType.Star) });
            _overviewChartsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            _overviewChartsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36, GridUnitType.Star) });

            Border barCard = MakeCardBorder(10, new Thickness(4));
            _dailyChart = new DailyBarChart();
            barCard.Child = _dailyChart;
            Grid.SetColumn(barCard, 0);
            _overviewChartsGrid.Children.Add(barCard);

            GridSplitter splitter = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch, Background = Brushes.Transparent };
            Grid.SetColumn(splitter, 1);
            _overviewChartsGrid.Children.Add(splitter);

            Grid rightCol = new Grid();
            rightCol.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rightCol.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            rightCol.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border donutCard = MakeCardBorder(10, new Thickness(4));
            _donutChart = new SourceDonutChart();
            donutCard.Child = _donutChart;
            Grid.SetRow(donutCard, 0);
            rightCol.Children.Add(donutCard);

            Border ratioCard = MakeCardBorder(10, new Thickness(4));
            _ratioBar = new RatioSplitBar();
            ratioCard.Child = _ratioBar;
            Grid.SetRow(ratioCard, 2);
            rightCol.Children.Add(ratioCard);

            Grid.SetColumn(rightCol, 2);
            _overviewChartsGrid.Children.Add(rightCol);

            // Empty selection overlay
            _emptyOverlay = new Border { Visibility = Visibility.Collapsed };
            _emptyOverlay.SetResourceReference(Border.BackgroundProperty, "BgCardBrush");
            StackPanel empStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            TextBlock empTitle = new TextBlock { Text = "No Internet Sources Selected", FontSize = 16, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
            empTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            TextBlock empSub = new TextBlock { Text = "Select one or more Wi-Fi / network sources above to view charts and usage totals.", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
            empSub.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            Button btnSelectAll = new Button { Content = "Select All Sources", Style = primBtnStyle, HorizontalAlignment = HorizontalAlignment.Center };
            btnSelectAll.Click += delegate { _sourceFilter.SelectAll(); };
            empStack.Children.Add(empTitle);
            empStack.Children.Add(empSub);
            empStack.Children.Add(btnSelectAll);
            _emptyOverlay.Child = empStack;

            ovContainer.Children.Add(_overviewChartsGrid);
            ovContainer.Children.Add(_emptyOverlay);
            ScrollViewer ovScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = ovContainer
            };
            tabs.Items.Add(MakeStyledTabItem("Overview & Charts", ovScroll));

            // Tab 2: By Internet Source
            DockPanel srcPanel = new DockPanel { Margin = new Thickness(10) };
            TextBlock srcTip = new TextBlock { Text = "Tip: Double-click any source row below to isolate only that Wi-Fi / network.", FontSize = 11.5, Margin = new Thickness(0, 0, 0, 6) };
            srcTip.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            DockPanel.SetDock(srcTip, Dock.Top);
            srcPanel.Children.Add(srcTip);

            _gridSources = MakeStyledDataGrid();
            _gridSources.Columns.Add(MakeTextCol("Internet Source (SSID / Interface)", "Name", 220, false));
            _gridSources.Columns.Add(MakeTextCol("Type", "AdapterType", 90, false));
            _gridSources.Columns.Add(MakeSortedNumCol("Sent (Upload)", "SentText", "SentBytes", 155));
            _gridSources.Columns.Add(MakeSortedNumCol("Received (Download)", "RecvText", "RecvBytes", 155));
            _gridSources.Columns.Add(MakeSortedNumCol("Total Used", "TotalText", "TotalBytes", 170));
            _gridSources.Columns.Add(MakeSortedNumCol("Share", "ShareText", "SharePct", 80));
            _gridSources.Columns.Add(MakeSortedNumCol("Connected Time", "DurationText", "DurationSec", 120));
            _gridSources.MouseDoubleClick += delegate { OnSourceGridDoubleClick(); };
            srcPanel.Children.Add(_gridSources);
            tabs.Items.Add(MakeStyledTabItem("By Internet Source", srcPanel));

            // Tab 3: Daily Breakdown
            DockPanel dayPanel = new DockPanel { Margin = new Thickness(10) };
            _gridDaily = MakeStyledDataGrid();
            _gridDaily.Columns.Add(MakeTextCol("Date", "Date", 105, false));
            _gridDaily.Columns.Add(MakeTextCol("Day", "Day", 65, false));
            _gridDaily.Columns.Add(MakeTextCol("Origin", "Origin", 80, false));
            _gridDaily.Columns.Add(MakeTextCol("Source(s) Used", "Sources", 190, false));
            _gridDaily.Columns.Add(MakeSortedNumCol("Sent (Upload)", "SentText", "SentBytes", 150));
            _gridDaily.Columns.Add(MakeSortedNumCol("Received (Download)", "RecvText", "RecvBytes", 150));
            _gridDaily.Columns.Add(MakeSortedNumCol("Total Used", "TotalText", "TotalBytes", 165));
            _gridDaily.Columns.Add(MakeSortedNumCol("Relative Usage", "Bar", "TotalBytes", 130));
            dayPanel.Children.Add(_gridDaily);
            tabs.Items.Add(MakeStyledTabItem("Daily Breakdown", dayPanel));

            // Tab 4: Top Apps
            DockPanel appPanel = new DockPanel { Margin = new Thickness(10) };
            DockPanel appTopBar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            _lblAppsNotice = new TextBlock { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            _lblAppsNotice.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            DockPanel.SetDock(_lblAppsNotice, Dock.Right);

            StackPanel appSearchWrap = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            appSearchWrap.Children.Add(MakeMutedLabel("Filter App: "));
            _txtAppSearch = new TextBox { Width = 300, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(4, 0, 8, 0) };
            _txtAppSearch.SetResourceReference(Control.BackgroundProperty, "BgInputBrush");
            _txtAppSearch.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
            _txtAppSearch.SetResourceReference(Control.BorderBrushProperty, "BorderBrushKey");
            _txtAppSearch.TextChanged += delegate { PopulateAppsGrid(); };
            appSearchWrap.Children.Add(_txtAppSearch);

            appTopBar.Children.Add(_lblAppsNotice);
            appTopBar.Children.Add(appSearchWrap);
            DockPanel.SetDock(appTopBar, Dock.Top);
            appPanel.Children.Add(appTopBar);

            _gridApps = MakeStyledDataGrid();
            _gridApps.Columns.Add(MakeTextCol("Application", "Application", 220, false));
            _gridApps.Columns.Add(MakeTextCol("Source(s)", "Sources", 140, false));
            _gridApps.Columns.Add(MakeSortedNumCol("Sent (Upload)", "SentText", "SentBytes", 145));
            _gridApps.Columns.Add(MakeSortedNumCol("Received (Download)", "RecvText", "RecvBytes", 145));
            _gridApps.Columns.Add(MakeSortedNumCol("Total Used", "TotalText", "TotalBytes", 160));
            _gridApps.Columns.Add(MakeTextCol("Process Path / Package ID", "AttributionId", 260, true));

            ContextMenu appMenu = new ContextMenu();
            MenuItem miRow = new MenuItem { Header = "Copy Row Summary" };
            MenuItem miPath = new MenuItem { Header = "Copy Process Path / ID" };
            miRow.Click += delegate { CopySelectedAppRow(false); };
            miPath.Click += delegate { CopySelectedAppRow(true); };
            appMenu.Items.Add(miRow);
            appMenu.Items.Add(miPath);
            _gridApps.ContextMenu = appMenu;

            appPanel.Children.Add(_gridApps);
            tabs.Items.Add(MakeStyledTabItem("Top Apps", appPanel));

            root.Children.Add(tabs);
            Content = root;
        }

        private void AttachPresetClick(Button btn, string key)
        {
            btn.Click += delegate { ApplyPreset(key); };
        }

        private Border MakeCardBorder(double radius, Thickness pad)
        {
            Border b = new Border
            {
                CornerRadius = new CornerRadius(radius),
                BorderThickness = new Thickness(1),
                Padding = pad
            };
            b.SetResourceReference(Border.BackgroundProperty, "BgCardBrush");
            b.SetResourceReference(Border.BorderBrushProperty, "BorderBrushKey");
            return b;
        }

        private TextBlock MakeMutedLabel(string text)
        {
            TextBlock tb = new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            return tb;
        }

        private Border MakeKpiCard(string title, string accentKey, Thickness margin, int col, out TextBlock valLbl, out TextBlock subLbl)
        {
            Border card = MakeCardBorder(12, new Thickness(14, 10, 14, 10));
            card.Margin = margin;
            StackPanel st = new StackPanel { Orientation = Orientation.Vertical };

            TextBlock t = new TextBlock { Text = title, FontSize = 10.5, FontWeight = FontWeights.Bold };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

            valLbl = new TextBlock { Text = "—", FontSize = 20, FontWeight = FontWeights.ExtraBold, Margin = new Thickness(0, 3, 0, 2) };
            valLbl.SetResourceReference(TextBlock.ForegroundProperty, accentKey);

            subLbl = new TextBlock { Text = string.Empty, FontSize = 11, TextWrapping = TextWrapping.Wrap };
            subLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

            st.Children.Add(t);
            st.Children.Add(valLbl);
            st.Children.Add(subLbl);
            card.Child = st;
            Grid.SetColumn(card, col);
            return card;
        }

        private TabItem MakeStyledTabItem(string headerText, UIElement content)
        {
            TabItem ti = new TabItem { Header = headerText, Content = content, Style = AppTheme.MakeTabItemStyle() };
            return ti;
        }

        private DataGrid MakeStyledDataGrid()
        {
            DataGrid dg = new DataGrid
            {
                AutoGenerateColumns = false,
                IsReadOnly = true,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                CanUserReorderColumns = false,
                SelectionMode = DataGridSelectionMode.Single,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                BorderThickness = new Thickness(0),
                RowHeight = 29,
                AlternationCount = 2
            };
            dg.SetResourceReference(Control.BackgroundProperty, "BgCardBrush");
            dg.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
            dg.SetResourceReference(DataGrid.RowBackgroundProperty, "BgCardBrush");
            dg.SetResourceReference(DataGrid.AlternatingRowBackgroundProperty, "BgCardAltBrush");
            dg.SetResourceReference(DataGrid.HorizontalGridLinesBrushProperty, "BorderBrushKey");

            Style hdrStyle = new Style(typeof(DataGridColumnHeader));
            hdrStyle.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("BgInputBrush")));
            hdrStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextMutedBrush")));
            hdrStyle.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.Bold));
            hdrStyle.Setters.Add(new Setter(Control.FontSizeProperty, 11.5));
            hdrStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 6, 8, 6)));
            hdrStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
            hdrStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("BorderBrushKey")));
            dg.ColumnHeaderStyle = hdrStyle;

            Style cellStyle = new Style(typeof(DataGridCell));
            cellStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            cellStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, 2, 6, 2)));
            Trigger cellSel = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
            cellSel.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("AccentBtnBrush")));
            cellSel.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            cellStyle.Triggers.Add(cellSel);
            dg.CellStyle = cellStyle;

            return dg;
        }

        private static DataGridTextColumn MakeTextCol(string header, string prop, double width, bool star)
        {
            DataGridTextColumn col = new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(prop),
                Width = star ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(width)
            };
            return col;
        }

        private static DataGridTextColumn MakeSortedNumCol(string header, string displayProp, string sortProp, double width)
        {
            DataGridTextColumn col = new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(displayProp),
                SortMemberPath = sortProp,
                Width = new DataGridLength(width)
            };
            Style st = new Style(typeof(TextBlock));
            st.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right));
            st.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
            st.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0)));
            col.ElementStyle = st;
            return col;
        }

        public void ApplyTheme(ThemePalette palette)
        {
            _palette = palette;
            AppTheme.ApplyToResources(Resources, palette);
            _btnTheme.Content = palette.Name == "dark" ? "☀ Light" : "🌙 Dark";
            _dailyChart.SetTheme(palette);
            _donutChart.SetTheme(palette);
            _ratioBar.SetTheme(palette);
        }

        private void ToggleTheme()
        {
            ApplyTheme(_palette.Name == "dark" ? AppTheme.Light : AppTheme.Dark);
        }

        public void SetUnitMode(string mode)
        {
            _unitMode = mode;
            _unitBoth.IsChecked = (mode == "both");
            _unitBinary.IsChecked = (mode == "binary");
            _unitDecimal.IsChecked = (mode == "decimal");

            _dailyChart.SetUnitMode(mode);
            _donutChart.SetUnitMode(mode);
            _sourceFilter.SetUnitMode(mode);
            if (_currentReport != null)
            {
                RenderReport(_currentReport);
            }
        }

        private void ApplyPreset(string key)
        {
            DateTime today = DateTime.Today;
            DateTime start = today.AddDays(-29);
            DateTime end = today;

            if (key == "today") { start = today; end = today; }
            else if (key == "7d") { start = today.AddDays(-6); end = today; }
            else if (key == "14d") { start = today.AddDays(-13); end = today; }
            else if (key == "30d") { start = today.AddDays(-29); end = today; }
            else if (key == "60d") { start = today.AddDays(-59); end = today; }
            else if (key == "this_month") { start = new DateTime(today.Year, today.Month, 1); end = today; }
            else if (key == "last_month")
            {
                DateTime fThis = new DateTime(today.Year, today.Month, 1);
                end = fThis.AddDays(-1);
                start = new DateTime(end.Year, end.Month, 1);
            }
            else if (key == "all_history")
            {
                string earliest, latest;
                int days;
                UsageAggregator.GetVaultCoverage(_vaultData, out earliest, out latest, out days);
                DateTime parsed;
                if (!string.IsNullOrEmpty(earliest) && DateTime.TryParseExact(earliest, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
                {
                    start = parsed;
                }
                else
                {
                    start = today.AddDays(-60);
                }
                end = today;
            }

            _suppressDateEvents = true;
            _dpFirst.SelectedDate = start;
            _dpLast.SelectedDate = end;
            _suppressDateEvents = false;
            OnDateSelectionChanged();
        }

        private void OnWindowLoaded()
        {
            _vaultData = _vault.Load();
            string earliest, latest;
            int days;
            UsageAggregator.GetVaultCoverage(_vaultData, out earliest, out latest, out days);
            if (days > 0)
            {
                RebuildCurrentReport(false);
                _lblStatus.Text = string.Format("Loaded {0} days from Local History Vault. Fast-syncing 30d...", days);
            }
            StartLiveSync(false);
        }

        private void StartLiveSync(bool deep60d)
        {
            CancelBackgroundWork();
            _syncCts = new CancellationTokenSource();
            CancellationToken ct = _syncCts.Token;

            _isDeepSyncRunning = deep60d;
            _btnRefresh.IsEnabled = false;
            if (_btnDeepSync != null) _btnDeepSync.IsEnabled = false;
            _progress.Visibility = Visibility.Visible;
            _syncStartedUtc = DateTime.UtcNow;
            UpdateSyncElapsed();
            _elapsedTimer.Start();

            HashSet<string> prio = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_vaultData != null && _vaultData.Profiles != null)
            {
                foreach (ProfileMeta pm in _vaultData.Profiles.Values)
                {
                    if (pm != null && !string.IsNullOrEmpty(pm.Name)) prio.Add(pm.Name);
                }
            }

            int daysBack = deep60d ? 61 : 30;
            WinRtUsageClient.SyncHistoryAsync(daysBack, prio, deep60d, _osInfo.SupportsPerDayAsync, ct)
                .ContinueWith(delegate(System.Threading.Tasks.Task<LiveSyncResult> t1)
                {
                    Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (ct.IsCancellationRequested) return;
                        StopSyncUi();
                        if (t1.IsFaulted)
                        {
                            string msg = t1.Exception != null && t1.Exception.InnerException != null ? t1.Exception.InnerException.Message : "Sync failed.";
                            _lblStatus.Text = "Sync error: " + msg;
                            return;
                        }

                        if (deep60d) _hasDoneDeep60dSync = true;
                        ApplySyncPayload(t1.Result, deep60d);

                        double elapsedSec = Math.Max(0.1, (DateTime.UtcNow - _syncStartedUtc).TotalSeconds);
                        _lblStatus.Text = deep60d
                            ? string.Format(CultureInfo.InvariantCulture,
                                "Deep 60d sync in {0:F1}s • {1}/{2} profiles • Live up to {3:HH:mm}",
                                elapsedSec,
                                t1.Result.ActiveProfiles.Count,
                                t1.Result.ProfilesTotal,
                                DateTime.Now)
                            : string.Format(CultureInfo.InvariantCulture,
                                "Fast 30d sync in {0:F1}s • {1} active sources • Live up to {2:HH:mm}",
                                elapsedSec,
                                t1.Result.ActiveProfiles.Count,
                                DateTime.Now);
                    });
                });
        }

        private void ApplySyncPayload(LiveSyncResult sync, bool isFullSweep)
        {
            _adapters = sync.Adapters;
            _dusmStatus = sync.DusmStatus;
            _lastSyncStartIso = sync.QueryStartIso;
            _lastSyncEndIso = sync.QueryEndIso;

            HistoryVault.MergeLiveSync(_vaultData, sync, isFullSweep);
            try { _vault.Save(_vaultData); } catch {}
            _appsCache.Clear();

            RebuildCurrentReport(true);
        }

        private void OnDateSelectionChanged()
        {
            DateTime first = _dpFirst.SelectedDate ?? DateTime.Today.AddDays(-29);
            DateTime last = _dpLast.SelectedDate ?? DateTime.Today;
            if (first > last)
            {
                MessageBox.Show(this, string.Format("First Day ({0:yyyy-MM-dd}) cannot be after Last Day ({1:yyyy-MM-dd}).", first, last), "Invalid Date Range", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            RebuildCurrentReport(true);
            if (first.Date < DateTime.Today.AddDays(-29) && !_hasDoneDeep60dSync && !_deepBackfillTriggered)
            {
                _deepBackfillTriggered = true;
                StartLiveSync(true);
            }
        }

        private void RebuildCurrentReport(bool refreshAppsIfNeeded)
        {
            DateTime first = (_dpFirst.SelectedDate ?? DateTime.Today.AddDays(-29)).Date;
            DateTime last = (_dpLast.SelectedDate ?? DateTime.Today).Date;
            if (first > last) return;

            UsageReport preReport = UsageAggregator.BuildReportFromVault(
                _vaultData, first, last, null, null, _osInfo.SupportsAppAttribution, _adapters, _dusmStatus, _lastSyncStartIso, _lastSyncEndIso);

            _sourceFilter.SetSources(preReport.AllAvailableProfiles, _unitMode, true);
            HashSet<string> selectedKeys = _sourceFilter.GetSelectedKeys();

            string cacheKey = string.Format("{0:yyyy-MM-dd}..{1:yyyy-MM-dd}", first, last);
            List<AppRecord> cachedApps;
            if (_appsCache.TryGetValue(cacheKey, out cachedApps))
            {
                _currentApps = cachedApps;
            }
            else if (refreshAppsIfNeeded)
            {
                _currentApps = new List<AppRecord>();
                TriggerTopAppsQuery(first, last, preReport.AllAvailableProfiles, cacheKey);
            }

            _currentReport = UsageAggregator.BuildReportFromVault(
                _vaultData, first, last, selectedKeys, _currentApps, _osInfo.SupportsAppAttribution, _adapters, _dusmStatus, _lastSyncStartIso, _lastSyncEndIso);

            RenderReport(_currentReport);
        }

        private void TriggerTopAppsQuery(DateTime first, DateTime last, List<ProfileReport> activeProfiles, string cacheKey)
        {
            if (_appsCts != null)
            {
                _appsCts.Cancel();
                _appsCts.Dispose();
                _appsCts = null;
            }
            if (!_osInfo.SupportsAppAttribution)
            {
                _lblAppsNotice.Text = string.Format("Per-app breakdown requires Windows 10/11 (current OS: {0}).", _osInfo.OsName);
                return;
            }
            if (activeProfiles == null || activeProfiles.Count == 0)
            {
                _lblAppsNotice.Text = "No active sources in this date range.";
                return;
            }

            List<string> names = new List<string>();
            for (int i = 0; i < activeProfiles.Count; i++)
            {
                if (!names.Contains(activeProfiles[i].Meta.Name)) names.Add(activeProfiles[i].Meta.Name);
            }

            _appsCts = new CancellationTokenSource();
            CancellationToken ct = _appsCts.Token;
            _lblAppsNotice.Text = "Loading per-app breakdown...";

            WinRtUsageClient.QueryTopAppsForRangeAsync(first, last, names, ct)
                .ContinueWith(delegate(System.Threading.Tasks.Task<List<AppRecord>> t)
                {
                    Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (ct.IsCancellationRequested || t.IsFaulted)
                        {
                            _lblAppsNotice.Text = "Per-app breakdown unavailable for this range.";
                            return;
                        }
                        _currentApps = t.Result;
                        _appsCache[cacheKey] = _currentApps;
                        _currentReport = UsageAggregator.BuildReportFromVault(
                            _vaultData, first, last, _sourceFilter.GetSelectedKeys(), _currentApps, _osInfo.SupportsAppAttribution, _adapters, _dusmStatus, _lastSyncStartIso, _lastSyncEndIso);
                        RenderReport(_currentReport);
                    });
                });
        }

        private void RenderReport(UsageReport res)
        {
            long totB = res.TotalBytes;
            long sentB = res.TotalSentBytes;
            long recvB = res.TotalRecvBytes;

            if (_unitMode == "decimal")
            {
                _kpiTotalVal.Text = UsageFormatter.FormatDecimal(totB);
                _kpiTotalSub.Text = string.Format(CultureInfo.InvariantCulture, "{0} • {1:N0} B", UsageFormatter.FormatBinary(totB), totB);
                _kpiSentVal.Text = UsageFormatter.FormatDecimal(sentB);
                _kpiRecvVal.Text = UsageFormatter.FormatDecimal(recvB);
            }
            else
            {
                _kpiTotalVal.Text = UsageFormatter.FormatBinary(totB);
                _kpiTotalSub.Text = string.Format(CultureInfo.InvariantCulture, "{0} • {1:N0} B", UsageFormatter.FormatDecimal(totB), totB);
                _kpiSentVal.Text = UsageFormatter.FormatBinary(sentB);
                _kpiRecvVal.Text = UsageFormatter.FormatBinary(recvB);
            }

            double sentPct = totB > 0 ? (double)sentB / totB * 100.0 : 0.0;
            double recvPct = totB > 0 ? (double)recvB / totB * 100.0 : 0.0;
            _kpiSentSub.Text = string.Format(CultureInfo.InvariantCulture, "{0:F1}% of total • {1}", sentPct, _unitMode == "decimal" ? UsageFormatter.FormatBinary(sentB) : UsageFormatter.FormatDecimal(sentB));
            _kpiRecvSub.Text = string.Format(CultureInfo.InvariantCulture, "{0:F1}% of total • {1}", recvPct, _unitMode == "decimal" ? UsageFormatter.FormatBinary(recvB) : UsageFormatter.FormatDecimal(recvB));

            int daySpan = (res.LastDay - res.FirstDay).Days + 1;
            _kpiScopeVal.Text = string.Format("{0} day{1}", daySpan, daySpan == 1 ? "" : "s");
            _kpiScopeSub.Text = string.Format("Sources: {0} • {1} active day{2}", res.SourceFilterLabel(), res.DailyTotals.Count, res.DailyTotals.Count == 1 ? "" : "s");

            // Adapter badge
            List<string> adParts = new List<string> { _osInfo.OsName };
            for (int i = 0; i < res.Adapters.Count; i++)
            {
                AdapterInfo a = res.Adapters[i];
                if (a.Name == "Wi-Fi" || a.Name == "Ethernet" || a.Status == "Up")
                {
                    adParts.Add(string.Format("{0}: {1}", a.Name, a.Status));
                }
            }
            _lblAdapters.Text = string.Join("  •  ", adParts.ToArray());

            if (!string.IsNullOrEmpty(res.VaultEarliestDate))
            {
                _lblVaultCoverage.Text = string.Format("Vault: {0} → {1} ({2}d)", res.VaultEarliestDate, res.VaultLatestDate, res.VaultTotalDays);
            }
            else
            {
                _lblVaultCoverage.Text = "Vault: empty";
            }

            bool showEmpty = res.IsFiltered && res.Profiles.Count == 0 && res.AllAvailableProfiles.Count > 0;
            _overviewChartsGrid.Visibility = showEmpty ? Visibility.Collapsed : Visibility.Visible;
            _emptyOverlay.Visibility = showEmpty ? Visibility.Visible : Visibility.Collapsed;

            _dailyChart.SetData(res.DailyTotals);
            _donutChart.SetData(res.Profiles);
            _ratioBar.SetData(sentB, recvB);

            PopulateSourcesGrid(res);
            PopulateDailyGrid(res);
            PopulateAppsGrid();
        }

        private void PopulateSourcesGrid(UsageReport res)
        {
            List<SourceRowVm> rows = new List<SourceRowVm>();
            long totalAll = res.TotalBytes;
            for (int i = 0; i < res.Profiles.Count; i++)
            {
                ProfileReport p = res.Profiles[i];
                double share = totalAll > 0 ? (double)p.TotalBytes / totalAll * 100.0 : 0.0;
                rows.Add(new SourceRowVm
                {
                    SourceKey = p.Meta.SourceKey,
                    Name = p.Meta.Name,
                    AdapterType = p.Meta.AdapterType,
                    SentText = UsageFormatter.FormatByMode(p.SentBytes, _unitMode),
                    RecvText = UsageFormatter.FormatByMode(p.RecvBytes, _unitMode),
                    TotalText = UsageFormatter.FormatByMode(p.TotalBytes, _unitMode),
                    ShareText = string.Format(CultureInfo.InvariantCulture, "{0:F1}%", share),
                    DurationText = UsageFormatter.FormatDuration(p.DurationSec),
                    SentBytes = p.SentBytes,
                    RecvBytes = p.RecvBytes,
                    TotalBytes = p.TotalBytes,
                    SharePct = share,
                    DurationSec = p.DurationSec
                });
            }
            _gridSources.ItemsSource = rows;
        }

        private void PopulateDailyGrid(UsageReport res)
        {
            long maxDay = 0;
            for (int i = 0; i < res.DailyTotals.Count; i++)
            {
                if (res.DailyTotals[i].TotalBytes > maxDay) maxDay = res.DailyTotals[i].TotalBytes;
            }
            List<DailyRowVm> rows = new List<DailyRowVm>();
            for (int i = 0; i < res.DailyTotals.Count; i++)
            {
                DailyRecord d = res.DailyTotals[i];
                DateTime parsed;
                string wd = DateTime.TryParseExact(d.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)
                    ? parsed.ToString("ddd", CultureInfo.InvariantCulture)
                    : "—";
                double ratio = maxDay > 0 ? (double)d.TotalBytes / maxDay : 0.0;
                int blocks = d.TotalBytes > 0 ? Math.Max(1, (int)Math.Round(ratio * 12.0)) : 0;
                string bar = new string('█', blocks) + new string('░', 12 - blocks);
                rows.Add(new DailyRowVm
                {
                    Date = d.Date,
                    Day = wd,
                    Origin = d.Origin == "archived" ? "Archived" : "Live",
                    Sources = string.Join(", ", d.Sources.ToArray()),
                    SentText = UsageFormatter.FormatByMode(d.SentBytes, _unitMode),
                    RecvText = UsageFormatter.FormatByMode(d.RecvBytes, _unitMode),
                    TotalText = UsageFormatter.FormatByMode(d.TotalBytes, _unitMode),
                    Bar = bar,
                    SentBytes = d.SentBytes,
                    RecvBytes = d.RecvBytes,
                    TotalBytes = d.TotalBytes
                });
            }
            _gridDaily.ItemsSource = rows;
        }

        private void PopulateAppsGrid()
        {
            if (_currentReport == null) return;
            if (!_osInfo.SupportsAppAttribution)
            {
                _lblAppsNotice.Text = string.Format("Per-app breakdown requires Windows 10/11 ({0}).", _osInfo.OsName);
            }
            else if (_currentReport.AppTotals.Count > 0)
            {
                _lblAppsNotice.Text = "Right-click any row to copy details";
            }

            string needle = (_txtAppSearch.Text ?? string.Empty).Trim().ToLowerInvariant();
            List<AppRowVm> rows = new List<AppRowVm>();
            for (int i = 0; i < _currentReport.AppTotals.Count; i++)
            {
                AppRecord a = _currentReport.AppTotals[i];
                if (!string.IsNullOrEmpty(needle))
                {
                    bool hit = a.DisplayName.ToLowerInvariant().IndexOf(needle, StringComparison.Ordinal) >= 0 ||
                               a.AttributionId.ToLowerInvariant().IndexOf(needle, StringComparison.Ordinal) >= 0;
                    if (!hit) continue;
                }
                rows.Add(new AppRowVm
                {
                    Application = a.DisplayName,
                    Sources = string.Join(", ", a.Sources.ToArray()),
                    SentText = UsageFormatter.FormatByMode(a.SentBytes, _unitMode),
                    RecvText = UsageFormatter.FormatByMode(a.RecvBytes, _unitMode),
                    TotalText = UsageFormatter.FormatByMode(a.TotalBytes, _unitMode),
                    AttributionId = a.AttributionId,
                    SentBytes = a.SentBytes,
                    RecvBytes = a.RecvBytes,
                    TotalBytes = a.TotalBytes,
                    IsUnattributedDelta = a.IsUnattributedDelta
                });
            }
            _gridApps.ItemsSource = rows;
        }

        private void OnSourceGridDoubleClick()
        {
            SourceRowVm row = _gridSources.SelectedItem as SourceRowVm;
            if (row != null && !string.IsNullOrEmpty(row.SourceKey))
            {
                _sourceFilter.SelectOnly(row.SourceKey);
            }
        }

        private void CopySelectedAppRow(bool pathOnly)
        {
            AppRowVm row = _gridApps.SelectedItem as AppRowVm;
            if (row == null) return;
            if (pathOnly)
            {
                Clipboard.SetText(row.AttributionId ?? string.Empty);
                _lblStatus.Text = "Copied process path / ID to clipboard.";
                return;
            }
            Clipboard.SetText(string.Format("{0} | {1} | Sent: {2} | Recv: {3} | Total: {4} | {5}",
                row.Application, row.Sources, row.SentText, row.RecvText, row.TotalText, row.AttributionId));
            _lblStatus.Text = "Copied app usage row to clipboard.";
        }

        private void CopySummary()
        {
            if (_currentReport == null)
            {
                MessageBox.Show(this, "No usage data loaded yet.", "Copy Summary", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            Clipboard.SetText(UsageFormatter.FormatSummaryText(_currentReport, _unitMode));
            _lblStatus.Text = "Copied formatted usage summary to clipboard.";
        }

        private void ExportCsv()
        {
            if (_currentReport == null)
            {
                MessageBox.Show(this, "No usage data loaded yet.", "Export CSV", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SaveFileDialog dlg = new SaveFileDialog
            {
                Title = "Export Usage Report to CSV",
                FileName = string.Format("internet_usage_{0:yyyy-MM-dd}_to_{1:yyyy-MM-dd}.csv", _currentReport.FirstDay, _currentReport.LastDay),
                DefaultExt = ".csv",
                Filter = "CSV Files (*.csv)|*.csv|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) == true)
            {
                try
                {
                    UsageFormatter.ExportCsv(_currentReport, dlg.FileName);
                    _lblStatus.Text = "Exported CSV report to " + dlg.FileName;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void OnAutoArchiveToggled()
        {
            bool enable = _chkAutoArchive.IsChecked == true;
            try
            {
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                AutoArchiveManager.SetEnabled(enable, exePath);
                _lblStatus.Text = enable
                    ? "Auto-Archive Daily enabled (silent background sync on Windows sign-in)."
                    : "Auto-Archive Daily disabled.";
            }
            catch (Exception ex)
            {
                _chkAutoArchive.IsChecked = !enable;
                MessageBox.Show(this, "Could not update Auto-Archive setting:\n" + ex.Message, "Auto-Archive", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ShowAbout()
        {
            MessageBox.Show(
                this,
                "Internet Data Usage Viewer v3.0 (Native Windows 8 / 8.1 / 10 / 11)\n\n" +
                "• Fast Native WinRT Engine: Queries Windows NetworkInformation directly in-process (default Fast 30d sync takes ~4s). Click 'Deep Sync 60d' (or pick a date older than 30 days) to scan all profiles across Windows' full 60-day SRUM window.\n\n" +
                "• Units: Windows shows binary GiB (1,073,741,824 B) as 'GB', while ISPs bill in decimal GB (1,000,000,000 B).\n\n" +
                "• History Beyond 60 Days: Windows SRUM only retains ~60 days of history. Every time you open this app (or enable 'Auto-Archive Daily'), it archives your daily breakdown into your Local History Vault (%LOCALAPPDATA%\\InternetUsageViewer) so older months and years stay queryable forever.\n\n" +
                "• OS Differences: Windows 10 & 11 support full per-app attribution; Windows 8.1 supports daily totals; Windows 8.0 uses GetLocalUsage fallback.",
                "About Internet Data Usage Viewer",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private void UpdateSyncElapsed()
        {
            int sec = (int)Math.Max(0, (DateTime.UtcNow - _syncStartedUtc).TotalSeconds);
            _lblStatus.Text = _isDeepSyncRunning
                ? string.Format("Deep-syncing full 60 days across all profiles... ({0}s)", sec)
                : string.Format("Fast-syncing last 30 days via native WinRT... ({0}s)", sec);
        }

        private void StopSyncUi()
        {
            _elapsedTimer.Stop();
            _progress.Visibility = Visibility.Collapsed;
            _btnRefresh.IsEnabled = true;
            if (_btnDeepSync != null) _btnDeepSync.IsEnabled = true;
        }

        private void CancelBackgroundWork()
        {
            if (_syncCts != null) { _syncCts.Cancel(); _syncCts.Dispose(); _syncCts = null; }
            if (_appsCts != null) { _appsCts.Cancel(); _appsCts.Dispose(); _appsCts = null; }
        }

        public void LoadTestState(
            HistoryVaultData vault,
            List<AppRecord> apps,
            List<AdapterInfo> adapters,
            DateTime firstDay,
            DateTime lastDay)
        {
            _vaultData = vault;
            _adapters = adapters ?? new List<AdapterInfo>();
            _dusmStatus = "Running";
            _currentApps = apps ?? new List<AppRecord>();
            string key = string.Format("{0:yyyy-MM-dd}..{1:yyyy-MM-dd}", firstDay.Date, lastDay.Date);
            _appsCache[key] = _currentApps;

            _suppressDateEvents = true;
            _dpFirst.SelectedDate = firstDay.Date;
            _dpLast.SelectedDate = lastDay.Date;
            _suppressDateEvents = false;
            RebuildCurrentReport(false);
            _lblStatus.Text = "Ready (Preview Mode).";
        }

        public UsageReport CurrentReport { get { return _currentReport; } }
        public SourceFilterControl SourceFilter { get { return _sourceFilter; } }
        public DataGrid SourcesGrid { get { return _gridSources; } }
        public DataGrid DailyGrid { get { return _gridDaily; } }
        public DataGrid AppsGrid { get { return _gridApps; } }
        public string KpiTotalText { get { return _kpiTotalVal.Text; } }
        public bool IsEmptyOverlayVisible { get { return _emptyOverlay.Visibility == Visibility.Visible; } }
        public void SetAppFilterText(string text) { _txtAppSearch.Text = text; }
    }
}
