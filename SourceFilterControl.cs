using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace InternetUsageViewer
{
    public sealed class SourceFilterControl : StackPanel
    {
        private readonly Button _dropdownBtn;
        private readonly Popup _popup;
        private readonly TextBox _searchBox;
        private readonly StackPanel _popupRowsPanel;
        private readonly WrapPanel _chipsWrap;

        private List<ProfileReport> _profiles = new List<ProfileReport>();
        private HashSet<string> _selectedKeys = null; // null == All
        private string _unitMode = "both";

        private ToggleButton _chipAll;
        private readonly Dictionary<string, ToggleButton> _chipButtons = new Dictionary<string, ToggleButton>();
        private readonly List<PopupRowInfo> _popupRows = new List<PopupRowInfo>();

        private sealed class PopupRowInfo
        {
            public string SourceKey;
            public string NameLower;
            public Grid RowGrid;
            public CheckBox Box;
        }

        public event EventHandler<HashSet<string>> SelectionChanged;

        public SourceFilterControl()
        {
            Orientation = Orientation.Vertical;

            _dropdownBtn = new Button
            {
                Content = "Sources: All",
                MinWidth = 165,
                Style = AppTheme.MakeRoundedButtonStyle("BgInputBrush", "TextPrimaryBrush", "BgHoverBrush", "BorderBrushKey", 8, new Thickness(12, 6, 12, 6))
            };
            _dropdownBtn.Click += delegate { TogglePopup(); };

            // Popup content
            Border popBorder = new Border
            {
                MinWidth = 370,
                MaxHeight = 420,
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10)
            };
            popBorder.SetResourceReference(Border.BackgroundProperty, "BgCardBrush");
            popBorder.SetResourceReference(Border.BorderBrushProperty, "BorderBrushKey");

            DockPanel popRoot = new DockPanel();

            // Header row
            DockPanel hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            TextBlock hdrLbl = new TextBlock
            {
                Text = "Select Internet Sources (Wi-Fi / Adapters)",
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            hdrLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

            StackPanel hdrBtns = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(hdrBtns, Dock.Right);

            Style presetStyle = AppTheme.MakeRoundedButtonStyle("BgInputBrush", "AccentBlueBrush", "BgHoverBrush", "BorderBrushKey", 7, new Thickness(10, 4, 10, 4));
            Button btnAll = new Button { Content = "Select All", Style = presetStyle, Margin = new Thickness(0, 0, 6, 0) };
            btnAll.Click += delegate { SelectAll(); };
            Button btnClear = new Button { Content = "Clear", Style = presetStyle };
            btnClear.Click += delegate { ClearSelection(); };
            hdrBtns.Children.Add(btnAll);
            hdrBtns.Children.Add(btnClear);

            hdr.Children.Add(hdrBtns);
            hdr.Children.Add(hdrLbl);
            DockPanel.SetDock(hdr, Dock.Top);
            popRoot.Children.Add(hdr);

            _searchBox = new TextBox
            {
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 8),
                Visibility = Visibility.Collapsed
            };
            _searchBox.SetResourceReference(Control.BackgroundProperty, "BgInputBrush");
            _searchBox.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
            _searchBox.SetResourceReference(Control.BorderBrushProperty, "BorderBrushKey");
            _searchBox.TextChanged += delegate { ApplyPopupSearch(); };
            DockPanel.SetDock(_searchBox, Dock.Top);
            popRoot.Children.Add(_searchBox);

            ScrollViewer scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            _popupRowsPanel = new StackPanel { Orientation = Orientation.Vertical };
            scroller.Content = _popupRowsPanel;
            popRoot.Children.Add(scroller);
            popBorder.Child = popRoot;

            _popup = new Popup
            {
                Child = popBorder,
                PlacementTarget = _dropdownBtn,
                Placement = PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true
            };

            _chipsWrap = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 4, 0, 0),
                Visibility = Visibility.Collapsed
            };
            Children.Add(_chipsWrap);
        }

        public Button DropdownButton
        {
            get { return _dropdownBtn; }
        }

        public HashSet<string> GetSelectedKeys()
        {
            return _selectedKeys == null ? null : new HashSet<string>(_selectedKeys);
        }

        public bool SetSources(IEnumerable<ProfileReport> profiles, string unitMode, bool preserveSelection)
        {
            _profiles = profiles != null ? new List<ProfileReport>(profiles) : new List<ProfileReport>();
            _unitMode = unitMode;
            HashSet<string> valid = new HashSet<string>();
            for (int i = 0; i < _profiles.Count; i++)
            {
                valid.Add(_profiles[i].Meta.SourceKey);
            }

            bool fellBack = false;
            if (!preserveSelection || _selectedKeys == null)
            {
                _selectedKeys = null;
            }
            else
            {
                HashSet<string> kept = new HashSet<string>();
                foreach (string k in _selectedKeys)
                {
                    if (valid.Contains(k)) kept.Add(k);
                }
                if (kept.Count > 0)
                {
                    _selectedKeys = kept;
                }
                else
                {
                    _selectedKeys = null;
                    fellBack = true;
                }
            }

            RebuildUi();
            return fellBack;
        }

        public void SetUnitMode(string unitMode)
        {
            _unitMode = unitMode;
            RebuildUi();
        }

        public void SelectAll()
        {
            if (_selectedKeys == null) return;
            _selectedKeys = null;
            SyncControls(false);
            RaiseChanged();
        }

        public void ClearSelection()
        {
            if (_selectedKeys != null && _selectedKeys.Count == 0) return;
            _selectedKeys = new HashSet<string>();
            SyncControls(false);
            RaiseChanged();
        }

        public void SelectOnly(string sourceKey)
        {
            bool exists = false;
            for (int i = 0; i < _profiles.Count; i++)
            {
                if (_profiles[i].Meta.SourceKey == sourceKey) { exists = true; break; }
            }
            if (!exists) return;
            _selectedKeys = new HashSet<string> { sourceKey };
            SyncControls(false);
            RaiseChanged();
        }

        public void ToggleKey(string sourceKey)
        {
            HashSet<string> allKeys = new HashSet<string>();
            for (int i = 0; i < _profiles.Count; i++) allKeys.Add(_profiles[i].Meta.SourceKey);
            if (!allKeys.Contains(sourceKey)) return;

            HashSet<string> next = _selectedKeys == null ? new HashSet<string>(allKeys) : new HashSet<string>(_selectedKeys);
            if (next.Contains(sourceKey)) next.Remove(sourceKey);
            else next.Add(sourceKey);

            if (next.Count == allKeys.Count && allKeys.Count > 0)
            {
                _selectedKeys = null;
            }
            else
            {
                _selectedKeys = next;
            }
            SyncControls(false);
            RaiseChanged();
        }

        private void RaiseChanged()
        {
            EventHandler<HashSet<string>> handler = SelectionChanged;
            if (handler != null)
            {
                handler(this, GetSelectedKeys());
            }
        }

        private void TogglePopup()
        {
            if (_popup.IsOpen)
            {
                _popup.IsOpen = false;
                return;
            }
            RebuildPopupRows();
            _popup.IsOpen = true;
        }

        private void UpdateDropdownLabel()
        {
            int total = _profiles.Count;
            if (total == 0)
            {
                _dropdownBtn.Content = "Sources: None (0)";
                return;
            }
            if (_selectedKeys == null || _selectedKeys.Count == total)
            {
                _dropdownBtn.Content = string.Format("Sources: All ({0}) ▾", total);
                return;
            }
            List<string> chosen = new List<string>();
            for (int i = 0; i < _profiles.Count; i++)
            {
                if (_selectedKeys.Contains(_profiles[i].Meta.SourceKey))
                {
                    chosen.Add(_profiles[i].Meta.Name);
                }
            }
            if (chosen.Count == 0)
            {
                _dropdownBtn.Content = string.Format("Sources: None (0/{0}) ▾", total);
            }
            else if (chosen.Count == 1)
            {
                _dropdownBtn.Content = string.Format("Source: {0} ▾", chosen[0]);
            }
            else if (chosen.Count == 2)
            {
                _dropdownBtn.Content = string.Format("Sources: {0} + {1} ▾", chosen[0], chosen[1]);
            }
            else
            {
                _dropdownBtn.Content = string.Format("Sources: {0} of {1} ▾", chosen.Count, total);
            }
        }

        private void RebuildUi()
        {
            UpdateDropdownLabel();
            RebuildPopupRows();

            _chipsWrap.Children.Clear();
            _chipButtons.Clear();
            _chipAll = null;

            if (_profiles.Count < 2)
            {
                _chipsWrap.Visibility = Visibility.Collapsed;
                return;
            }

            _chipsWrap.Visibility = Visibility.Visible;
            TextBlock lbl = new TextBlock
            {
                Text = "Internet Sources:",
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 2, 8, 2)
            };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            _chipsWrap.Children.Add(lbl);

            Style chipStyle = AppTheme.MakeToggleChipStyle(13, new Thickness(11, 4, 11, 4));

            _chipAll = new ToggleButton
            {
                Content = string.Format("All ({0})", _profiles.Count),
                Style = chipStyle,
                IsChecked = (_selectedKeys == null),
                Margin = new Thickness(0, 2, 6, 2)
            };
            _chipAll.Click += delegate { SelectAll(); };
            _chipsWrap.Children.Add(_chipAll);

            int maxChips = Math.Min(5, _profiles.Count);
            for (int i = 0; i < maxChips; i++)
            {
                ProfileReport pr = _profiles[i];
                string key = pr.Meta.SourceKey;
                string sizeStr = _unitMode == "decimal" ? UsageFormatter.FormatDecimal(pr.TotalBytes) : UsageFormatter.FormatBinary(pr.TotalBytes);

                ToggleButton chip = new ToggleButton
                {
                    Content = string.Format("{0} • {1}", pr.Meta.Name, sizeStr),
                    Style = chipStyle,
                    IsChecked = (_selectedKeys == null || _selectedKeys.Contains(key)),
                    Margin = new Thickness(0, 2, 6, 2),
                    ToolTip = string.Format("{0} ({1})\nClick to toggle • Double-click to isolate only {0}", pr.Meta.Name, pr.Meta.AdapterType)
                };
                AttachChipHandlers(chip, key);
                _chipsWrap.Children.Add(chip);
                _chipButtons[key] = chip;
            }

            if (_profiles.Count > 5)
            {
                Style moreStyle = AppTheme.MakeRoundedButtonStyle("BgInputBrush", "AccentBlueBrush", "BgHoverBrush", "BorderBrushKey", 12, new Thickness(10, 4, 10, 4));
                Button btnMore = new Button
                {
                    Content = string.Format("+{0} more…", _profiles.Count - 5),
                    Style = moreStyle,
                    Margin = new Thickness(0, 2, 6, 2)
                };
                btnMore.Click += delegate { TogglePopup(); };
                _chipsWrap.Children.Add(btnMore);
            }

            TextBlock hint = new TextBlock
            {
                Text = "Double-click chip to isolate one",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 2, 0, 2)
            };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            _chipsWrap.Children.Add(hint);
        }

        private void RebuildPopupRows()
        {
            _popupRowsPanel.Children.Clear();
            _popupRows.Clear();
            _searchBox.Visibility = _profiles.Count > 5 ? Visibility.Visible : Visibility.Collapsed;
            _searchBox.Text = string.Empty;

            if (_profiles.Count == 0)
            {
                TextBlock empty = new TextBlock
                {
                    Text = "No active internet sources in this date range.",
                    Margin = new Thickness(8, 12, 8, 12),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                empty.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                _popupRowsPanel.Children.Add(empty);
                return;
            }

            Style onlyStyle = AppTheme.MakeRoundedButtonStyle("TransparentBrush", "AccentBlueBrush", "AccentBtnBrush", "BorderBrushKey", 6, new Thickness(8, 2, 8, 2));

            for (int i = 0; i < _profiles.Count; i++)
            {
                ProfileReport pr = _profiles[i];
                string key = pr.Meta.SourceKey;

                Grid rowGrid = new Grid { Margin = new Thickness(2, 3, 2, 3) };
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                CheckBox cb = new CheckBox
                {
                    Content = pr.Meta.Name,
                    IsChecked = (_selectedKeys == null || _selectedKeys.Contains(key)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Cursor = Cursors.Hand
                };
                cb.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
                Grid.SetColumn(cb, 0);

                string sizeStr = _unitMode == "decimal" ? UsageFormatter.FormatDecimal(pr.TotalBytes) : UsageFormatter.FormatBinary(pr.TotalBytes);
                TextBlock meta = new TextBlock
                {
                    Text = string.Format("{0} • {1}", pr.Meta.AdapterType, sizeStr),
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 8, 0)
                };
                meta.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                Grid.SetColumn(meta, 1);

                Button btnOnly = new Button
                {
                    Content = "Only",
                    Style = onlyStyle,
                    ToolTip = string.Format("Show only {0}", pr.Meta.Name)
                };
                AttachPopupHandlers(cb, btnOnly, key);
                Grid.SetColumn(btnOnly, 2);

                rowGrid.Children.Add(cb);
                rowGrid.Children.Add(meta);
                rowGrid.Children.Add(btnOnly);
                _popupRowsPanel.Children.Add(rowGrid);

                _popupRows.Add(new PopupRowInfo
                {
                    SourceKey = key,
                    NameLower = pr.Meta.Name.ToLowerInvariant(),
                    RowGrid = rowGrid,
                    Box = cb
                });
            }
        }

        private void OnPopupCheckChanged(string key, bool isChecked)
        {
            HashSet<string> allKeys = new HashSet<string>();
            for (int i = 0; i < _profiles.Count; i++) allKeys.Add(_profiles[i].Meta.SourceKey);

            HashSet<string> cur = _selectedKeys == null ? new HashSet<string>(allKeys) : new HashSet<string>(_selectedKeys);
            if (isChecked) cur.Add(key);
            else cur.Remove(key);

            _selectedKeys = (cur.Count == allKeys.Count && allKeys.Count > 0) ? null : cur;
            SyncControls(true);
            RaiseChanged();
        }

        private void SyncControls(bool fromPopup)
        {
            UpdateDropdownLabel();
            if (_chipAll != null)
            {
                _chipAll.IsChecked = (_selectedKeys == null);
            }
            foreach (KeyValuePair<string, ToggleButton> kv in _chipButtons)
            {
                kv.Value.IsChecked = (_selectedKeys == null || _selectedKeys.Contains(kv.Key));
            }
            if (!fromPopup)
            {
                for (int i = 0; i < _popupRows.Count; i++)
                {
                    PopupRowInfo row = _popupRows[i];
                    bool shouldCheck = _selectedKeys == null || _selectedKeys.Contains(row.SourceKey);
                    if (row.Box.IsChecked != shouldCheck)
                    {
                        row.Box.IsChecked = shouldCheck;
                    }
                }
            }
        }

        private void AttachChipHandlers(ToggleButton chip, string key)
        {
            chip.Click += delegate { ToggleKey(key); };
            chip.MouseDoubleClick += delegate(object s, MouseButtonEventArgs ev)
            {
                ev.Handled = true;
                SelectOnly(key);
            };
        }

        private void AttachPopupHandlers(CheckBox cb, Button btnOnly, string key)
        {
            cb.Checked += delegate { OnPopupCheckChanged(key, true); };
            cb.Unchecked += delegate { OnPopupCheckChanged(key, false); };
            btnOnly.Click += delegate
            {
                SelectOnly(key);
                _popup.IsOpen = false;
            };
        }

        private void ApplyPopupSearch()
        {
            string needle = (_searchBox.Text ?? string.Empty).Trim().ToLowerInvariant();
            for (int i = 0; i < _popupRows.Count; i++)
            {
                PopupRowInfo row = _popupRows[i];
                row.RowGrid.Visibility = (string.IsNullOrEmpty(needle) || row.NameLower.IndexOf(needle, StringComparison.Ordinal) >= 0)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
        }
    }
}
