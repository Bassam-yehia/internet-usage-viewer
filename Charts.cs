using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace InternetUsageViewer
{
    public sealed class DailyBarChart : FrameworkElement
    {
        private ThemePalette _palette = AppTheme.Dark;
        private string _unitMode = "both";
        private List<DailyRecord> _daily = new List<DailyRecord>();
        private readonly List<KeyValuePair<Rect, DailyRecord>> _hitRects = new List<KeyValuePair<Rect, DailyRecord>>();
        private int _hoverIdx = -1;
        private readonly ToolTip _toolTip = new ToolTip();

        public DailyBarChart()
        {
            MinHeight = 230;
            ToolTipService.SetInitialShowDelay(this, 60);
            ToolTipService.SetBetweenShowDelay(this, 20);
        }

        public void SetTheme(ThemePalette palette)
        {
            _palette = palette;
            InvalidateVisual();
        }

        public void SetUnitMode(string mode)
        {
            _unitMode = mode;
            InvalidateVisual();
        }

        public void SetData(IEnumerable<DailyRecord> daily)
        {
            _daily = daily != null ? new List<DailyRecord>(daily) : new List<DailyRecord>();
            _daily.Sort(delegate(DailyRecord a, DailyRecord b)
            {
                return string.CompareOrdinal(a.Date, b.Date);
            });
            _hoverIdx = -1;
            InvalidateVisual();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point pos = e.GetPosition(this);
            int idx = -1;
            for (int i = 0; i < _hitRects.Count; i++)
            {
                if (_hitRects[i].Key.Contains(pos))
                {
                    idx = i;
                    break;
                }
            }

            if (idx != _hoverIdx)
            {
                _hoverIdx = idx;
                InvalidateVisual();
            }

            if (idx >= 0)
            {
                DailyRecord d = _hitRects[idx].Value;
                DateTime parsed;
                string dayText = DateTime.TryParseExact(d.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)
                    ? parsed.ToString("ddd, MMM dd, yyyy", CultureInfo.InvariantCulture)
                    : d.Date;
                string originBadge = d.Origin == "archived" ? " [Archived]" : string.Empty;
                string srcs = d.Sources.Count > 0 ? string.Join(", ", d.Sources.ToArray()) : "—";

                _toolTip.Content = string.Format(
                    "{0}{1}\nTotal: {2} ({3})\nDownload: {4}\nUpload: {5}\nSources: {6}",
                    dayText,
                    originBadge,
                    UsageFormatter.FormatBinary(d.TotalBytes),
                    UsageFormatter.FormatDecimal(d.TotalBytes),
                    UsageFormatter.FormatByMode(d.RecvBytes, _unitMode),
                    UsageFormatter.FormatByMode(d.SentBytes, _unitMode),
                    srcs);
                _toolTip.PlacementTarget = this;
                _toolTip.IsOpen = true;
                ToolTip = _toolTip;
            }
            else
            {
                _toolTip.IsOpen = false;
                ToolTip = null;
            }
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverIdx != -1)
            {
                _hoverIdx = -1;
                InvalidateVisual();
            }
            _toolTip.IsOpen = false;
        }

        private string FormatAxis(double valBytes)
        {
            if (_unitMode == "decimal")
            {
                if (valBytes >= UsageFormatter.GB_DEC)
                {
                    return string.Format(CultureInfo.InvariantCulture, "{0:F1} GB", valBytes / UsageFormatter.GB_DEC);
                }
                return string.Format(CultureInfo.InvariantCulture, "{0:F0} MB", valBytes / UsageFormatter.MB_DEC);
            }
            if (valBytes >= UsageFormatter.GIB)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:F1} GiB", valBytes / UsageFormatter.GIB);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:F0} MB", valBytes / UsageFormatter.MIB);
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double w = ActualWidth;
            double h = ActualHeight;
            if (w < 60 || h < 60) return;

            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            Typeface tfBold = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            Typeface tfNorm = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            Brush textPrim = _palette.Brush(_palette.TextPrimary);
            Brush textMute = _palette.Brush(_palette.TextMuted);
            Brush dlBrush = _palette.Brush(_palette.AccentGreen);
            Brush ulBrush = _palette.Brush(_palette.AccentPurple);

            FormattedText titleFt = new FormattedText("Daily Data Usage", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tfBold, 13.0, textPrim, dpi);
            dc.DrawText(titleFt, new Point(14, 10));

            // Legend
            double dlX = Math.Max(180, w - 165);
            double ulX = Math.Max(260, w - 82);
            dc.DrawRoundedRectangle(dlBrush, null, new Rect(dlX, 15, 10, 10), 2, 2);
            dc.DrawText(new FormattedText("Download", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tfNorm, 11.0, textMute, dpi), new Point(dlX + 14, 12));
            dc.DrawRoundedRectangle(ulBrush, null, new Rect(ulX, 15, 10, 10), 2, 2);
            dc.DrawText(new FormattedText("Upload", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tfNorm, 11.0, textMute, dpi), new Point(ulX + 14, 12));

            _hitRects.Clear();
            long maxBytes = 0;
            for (int i = 0; i < _daily.Count; i++)
            {
                if (_daily[i].TotalBytes > maxBytes) maxBytes = _daily[i].TotalBytes;
            }

            if (_daily.Count == 0 || maxBytes == 0)
            {
                FormattedText emp = new FormattedText("No data recorded for the selected dates and internet sources.", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tfNorm, 12.5, textMute, dpi);
                dc.DrawText(emp, new Point(Math.Max(16, (w - emp.Width) / 2.0), h / 2.0 - 10));
                return;
            }

            double leftPad = 66;
            double rightPad = 16;
            double topPad = 42;
            double bottomPad = 32;
            double plotW = Math.Max(40, w - leftPad - rightPad);
            double plotH = Math.Max(40, h - topPad - bottomPad);
            double niceMax = maxBytes * 1.12;

            Pen gridPen = new Pen(_palette.Brush(_palette.ChartGrid), 1.0);
            gridPen.Freeze();

            for (int step = 0; step <= 4; step++)
            {
                double frac = step / 4.0;
                double y = topPad + plotH * (1.0 - frac);
                dc.DrawLine(gridPen, new Point(leftPad, y), new Point(leftPad + plotW, y));
                string lbl = step == 0 ? "0" : FormatAxis(niceMax * frac);
                FormattedText ft = new FormattedText(lbl, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tfNorm, 10.5, textMute, dpi);
                dc.DrawText(ft, new Point(leftPad - ft.Width - 8, y - ft.Height / 2.0));
            }

            int count = _daily.Count;
            double slotW = plotW / count;
            double barW = Math.Max(4.0, Math.Min(32.0, slotW * 0.64));
            int stride = Math.Max(1, (int)Math.Ceiling(count / Math.Max(1.0, plotW / 54.0)));

            Color hovCol = Color.FromArgb(36, _palette.AccentBlue.R, _palette.AccentBlue.G, _palette.AccentBlue.B);
            Brush hovBrush = _palette.Brush(hovCol);

            for (int i = 0; i < count; i++)
            {
                DailyRecord d = _daily[i];
                double cx = leftPad + slotW * (i + 0.5);
                double bx = cx - barW / 2.0;
                Rect hit = new Rect(leftPad + slotW * i, topPad, slotW, plotH);
                _hitRects.Add(new KeyValuePair<Rect, DailyRecord>(hit, d));

                if (i == _hoverIdx)
                {
                    dc.DrawRoundedRectangle(hovBrush, null, hit, 4, 4);
                }

                double totH = (d.TotalBytes / niceMax) * plotH;
                if (totH > 0)
                {
                    totH = Math.Max(3.0, totH);
                    double recvH = d.TotalBytes > 0 ? totH * ((double)d.RecvBytes / d.TotalBytes) : 0.0;
                    double sentH = totH - recvH;
                    double baseY = topPad + plotH;

                    RectangleGeometry clip = new RectangleGeometry(new Rect(bx, baseY - totH, barW, totH), 4, 4);
                    dc.PushClip(clip);
                    if (recvH > 0)
                    {
                        dc.DrawRectangle(dlBrush, null, new Rect(bx, baseY - recvH, barW, recvH));
                    }
                    if (sentH > 0)
                    {
                        dc.DrawRectangle(ulBrush, null, new Rect(bx, baseY - totH, barW, sentH));
                    }
                    dc.Pop();
                }

                if (i % stride == 0 || i == count - 1)
                {
                    string shortDt = d.Date.Length >= 10 ? d.Date.Substring(5) : d.Date;
                    FormattedText dtFt = new FormattedText(shortDt, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tfNorm, 10.5, i == _hoverIdx ? textPrim : textMute, dpi);
                    dc.DrawText(dtFt, new Point(cx - dtFt.Width / 2.0, topPad + plotH + 6));
                }
            }
        }
    }

    public sealed class SourceDonutChart : FrameworkElement
    {
        private ThemePalette _palette = AppTheme.Dark;
        private string _unitMode = "both";
        private List<ProfileReport> _profiles = new List<ProfileReport>();

        public SourceDonutChart()
        {
            MinHeight = 200;
        }

        public void SetTheme(ThemePalette palette)
        {
            _palette = palette;
            InvalidateVisual();
        }

        public void SetUnitMode(string mode)
        {
            _unitMode = mode;
            InvalidateVisual();
        }

        public void SetData(IEnumerable<ProfileReport> profiles)
        {
            _profiles = profiles != null ? new List<ProfileReport>(profiles) : new List<ProfileReport>();
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double w = ActualWidth;
            double h = ActualHeight;
            if (w < 80 || h < 80) return;

            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            Typeface tfBold = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            Typeface tfNorm = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            Brush textPrim = _palette.Brush(_palette.TextPrimary);
            Brush textMute = _palette.Brush(_palette.TextMuted);

            dc.DrawText(new FormattedText("Share by Internet Source", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tfBold, 13.0, textPrim, dpi), new Point(14, 10));

            long total = 0;
            for (int i = 0; i < _profiles.Count; i++) total += _profiles[i].TotalBytes;

            if (total <= 0 || _profiles.Count == 0)
            {
                FormattedText emp = new FormattedText("No source breakdown available.", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tfNorm, 12.0, textMute, dpi);
                dc.DrawText(emp, new Point(Math.Max(16, (w - emp.Width) / 2.0), h / 2.0 - 8));
                return;
            }

            List<KeyValuePair<string, KeyValuePair<long, Color>>> slices = new List<KeyValuePair<string, KeyValuePair<long, Color>>>();
            Color[] pal = _palette.SeriesPalette;
            if (_profiles.Count <= 6)
            {
                for (int i = 0; i < _profiles.Count; i++)
                {
                    slices.Add(new KeyValuePair<string, KeyValuePair<long, Color>>(
                        _profiles[i].Meta.Name,
                        new KeyValuePair<long, Color>(_profiles[i].TotalBytes, pal[i % pal.Length])));
                }
            }
            else
            {
                for (int i = 0; i < 5; i++)
                {
                    slices.Add(new KeyValuePair<string, KeyValuePair<long, Color>>(
                        _profiles[i].Meta.Name,
                        new KeyValuePair<long, Color>(_profiles[i].TotalBytes, pal[i % pal.Length])));
                }
                long other = 0;
                for (int i = 5; i < _profiles.Count; i++) other += _profiles[i].TotalBytes;
                slices.Add(new KeyValuePair<string, KeyValuePair<long, Color>>(
                    string.Format("Other ({0})", _profiles.Count - 5),
                    new KeyValuePair<long, Color>(other, _palette.TextMuted)));
            }

            double donutAreaH = Math.Max(80, h - 46);
            double diameter = Math.Max(78, Math.Min(138, Math.Min(donutAreaH - 12, w * 0.40)));
            double radius = diameter / 2.0;
            double cx = 20 + radius;
            double cy = 40 + donutAreaH / 2.0;
            double ringW = Math.Max(15, diameter * 0.22);

            double angleDeg = -90.0;
            for (int i = 0; i < slices.Count; i++)
            {
                long val = slices[i].Value.Key;
                if (val <= 0) continue;
                double sweep = (double)val / total * 360.0;
                if (sweep >= 359.99) sweep = 359.99;

                double startRad = angleDeg * Math.PI / 180.0;
                double endRad = (angleDeg + sweep) * Math.PI / 180.0;
                Point p1 = new Point(cx + radius * Math.Cos(startRad), cy + radius * Math.Sin(startRad));
                Point p2 = new Point(cx + radius * Math.Cos(endRad), cy + radius * Math.Sin(endRad));

                StreamGeometry geom = new StreamGeometry();
                using (StreamGeometryContext ctx = geom.Open())
                {
                    ctx.BeginFigure(p1, false, false);
                    ctx.ArcTo(p2, new Size(radius, radius), 0, sweep > 180.0, SweepDirection.Clockwise, true, false);
                }
                geom.Freeze();
                Pen arcPen = new Pen(_palette.Brush(slices[i].Value.Value), ringW);
                arcPen.Freeze();
                dc.DrawGeometry(null, arcPen, geom);
                angleDeg += sweep;
            }

            FormattedText lblTot = new FormattedText("TOTAL", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tfBold, 9.5, textMute, dpi);
            dc.DrawText(lblTot, new Point(cx - lblTot.Width / 2.0, cy - 16));
            string cVal = _unitMode == "decimal" ? UsageFormatter.FormatDecimal(total) : UsageFormatter.FormatBinary(total);
            FormattedText valFt = new FormattedText(cVal, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tfBold, 12.0, textPrim, dpi);
            dc.DrawText(valFt, new Point(cx - valFt.Width / 2.0, cy - 2));

            // Legend on right
            double legX = cx + radius + ringW / 2.0 + 14;
            double legW = Math.Max(80, w - legX - 12);
            double rowH = 22.0;
            double legY = Math.Max(42, cy - (slices.Count * rowH) / 2.0);

            for (int i = 0; i < slices.Count; i++)
            {
                string name = slices[i].Key;
                long val = slices[i].Value.Key;
                Color col = slices[i].Value.Value;
                double pct = (double)val / total * 100.0;

                dc.DrawEllipse(_palette.Brush(col), null, new Point(legX + 5, legY + 10), 4.5, 4.5);
                string valStr = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0:F1}% • {1}",
                    pct,
                    _unitMode == "decimal" ? UsageFormatter.FormatDecimal(val) : UsageFormatter.FormatBinary(val));
                FormattedText vFt = new FormattedText(valStr, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tfNorm, 10.5, textMute, dpi);
                dc.DrawText(vFt, new Point(legX + legW - vFt.Width, legY + 2));

                FormattedText nFt = new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tfBold, 11.0, textPrim, dpi);
                nFt.MaxTextWidth = Math.Max(20, legW - vFt.Width - 22);
                nFt.MaxLineCount = 1;
                nFt.Trimming = TextTrimming.CharacterEllipsis;
                dc.DrawText(nFt, new Point(legX + 15, legY + 2));
                legY += rowH;
            }
        }
    }

    public sealed class RatioSplitBar : FrameworkElement
    {
        private ThemePalette _palette = AppTheme.Dark;
        private long _sent;
        private long _recv;

        public RatioSplitBar()
        {
            MinHeight = 68;
            MaxHeight = 76;
        }

        public void SetTheme(ThemePalette palette)
        {
            _palette = palette;
            InvalidateVisual();
        }

        public void SetData(long sentBytes, long recvBytes)
        {
            _sent = sentBytes;
            _recv = recvBytes;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double w = ActualWidth;
            if (w < 60) return;

            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            Typeface tfBold = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            long total = _sent + _recv;
            double dlPct = total > 0 ? (double)_recv / total * 100.0 : 0.0;
            double ulPct = total > 0 ? (double)_sent / total * 100.0 : 0.0;

            FormattedText dlFt = new FormattedText(string.Format(CultureInfo.InvariantCulture, "Download: {0:F1}%", dlPct), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tfBold, 11.5, _palette.Brush(_palette.AccentGreen), dpi);
            FormattedText ulFt = new FormattedText(string.Format(CultureInfo.InvariantCulture, "Upload: {0:F1}%", ulPct), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tfBold, 11.5, _palette.Brush(_palette.AccentPurple), dpi);
            dc.DrawText(dlFt, new Point(14, 10));
            dc.DrawText(ulFt, new Point(Math.Max(14, w - 14 - ulFt.Width), 10));

            Rect barRect = new Rect(14, 34, Math.Max(40, w - 28), 16);
            dc.PushClip(new RectangleGeometry(barRect, 8, 8));
            if (total <= 0)
            {
                dc.DrawRectangle(_palette.Brush(_palette.ChartGrid), null, barRect);
            }
            else
            {
                double dlW = barRect.Width * ((double)_recv / total);
                dc.DrawRectangle(_palette.Brush(_palette.AccentGreen), null, new Rect(barRect.X, barRect.Y, dlW, barRect.Height));
                dc.DrawRectangle(_palette.Brush(_palette.AccentPurple), null, new Rect(barRect.X + dlW, barRect.Y, barRect.Width - dlW, barRect.Height));
            }
            dc.Pop();
        }
    }
}
