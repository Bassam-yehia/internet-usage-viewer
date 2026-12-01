using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace InternetUsageViewer
{
    public sealed class ThemePalette
    {
        public string Name { get; set; }
        public Color BgApp { get; set; }
        public Color BgCard { get; set; }
        public Color BgCardAlt { get; set; }
        public Color BgInput { get; set; }
        public Color BgHover { get; set; }
        public Color Border { get; set; }
        public Color TextPrimary { get; set; }
        public Color TextMuted { get; set; }
        public Color AccentBlue { get; set; }
        public Color AccentBtn { get; set; }
        public Color AccentBtnHover { get; set; }
        public Color AccentPurple { get; set; }
        public Color AccentGreen { get; set; }
        public Color AccentAmber { get; set; }
        public Color ChartGrid { get; set; }
        public Color[] SeriesPalette { get; set; }

        public SolidColorBrush Brush(Color c)
        {
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
    }

    public static class AppTheme
    {
        public static readonly ThemePalette Dark = new ThemePalette
        {
            Name = "dark",
            BgApp = Color.FromRgb(15, 23, 42),
            BgCard = Color.FromRgb(30, 41, 59),
            BgCardAlt = Color.FromRgb(23, 32, 51),
            BgInput = Color.FromRgb(11, 18, 32),
            BgHover = Color.FromRgb(51, 65, 85),
            Border = Color.FromRgb(51, 65, 85),
            TextPrimary = Color.FromRgb(248, 250, 252),
            TextMuted = Color.FromRgb(148, 163, 184),
            AccentBlue = Color.FromRgb(56, 189, 248),
            AccentBtn = Color.FromRgb(37, 99, 235),
            AccentBtnHover = Color.FromRgb(29, 78, 216),
            AccentPurple = Color.FromRgb(167, 139, 250),
            AccentGreen = Color.FromRgb(52, 211, 153),
            AccentAmber = Color.FromRgb(251, 191, 36),
            ChartGrid = Color.FromRgb(41, 53, 72),
            SeriesPalette = new Color[]
            {
                Color.FromRgb(56, 189, 248),
                Color.FromRgb(167, 139, 250),
                Color.FromRgb(52, 211, 153),
                Color.FromRgb(251, 191, 36),
                Color.FromRgb(251, 113, 133),
                Color.FromRgb(45, 212, 191),
                Color.FromRgb(129, 140, 248)
            }
        };

        public static readonly ThemePalette Light = new ThemePalette
        {
            Name = "light",
            BgApp = Color.FromRgb(241, 245, 249),
            BgCard = Color.FromRgb(255, 255, 255),
            BgCardAlt = Color.FromRgb(248, 250, 252),
            BgInput = Color.FromRgb(248, 250, 252),
            BgHover = Color.FromRgb(226, 232, 240),
            Border = Color.FromRgb(203, 213, 225),
            TextPrimary = Color.FromRgb(15, 23, 42),
            TextMuted = Color.FromRgb(100, 116, 139),
            AccentBlue = Color.FromRgb(2, 132, 199),
            AccentBtn = Color.FromRgb(37, 99, 235),
            AccentBtnHover = Color.FromRgb(29, 78, 216),
            AccentPurple = Color.FromRgb(124, 58, 237),
            AccentGreen = Color.FromRgb(5, 150, 105),
            AccentAmber = Color.FromRgb(217, 119, 6),
            ChartGrid = Color.FromRgb(226, 232, 240),
            SeriesPalette = new Color[]
            {
                Color.FromRgb(2, 132, 199),
                Color.FromRgb(124, 58, 237),
                Color.FromRgb(5, 150, 105),
                Color.FromRgb(217, 119, 6),
                Color.FromRgb(225, 29, 72),
                Color.FromRgb(13, 148, 136),
                Color.FromRgb(79, 70, 229)
            }
        };

        public static void ApplyToResources(ResourceDictionary res, ThemePalette p)
        {
            res["BgAppBrush"] = p.Brush(p.BgApp);
            res["BgCardBrush"] = p.Brush(p.BgCard);
            res["BgCardAltBrush"] = p.Brush(p.BgCardAlt);
            res["BgInputBrush"] = p.Brush(p.BgInput);
            res["BgHoverBrush"] = p.Brush(p.BgHover);
            res["BorderBrushKey"] = p.Brush(p.Border);
            res["TextPrimaryBrush"] = p.Brush(p.TextPrimary);
            res["TextMutedBrush"] = p.Brush(p.TextMuted);
            res["AccentBlueBrush"] = p.Brush(p.AccentBlue);
            res["AccentBtnBrush"] = p.Brush(p.AccentBtn);
            res["AccentBtnHoverBrush"] = p.Brush(p.AccentBtnHover);
            res["AccentPurpleBrush"] = p.Brush(p.AccentPurple);
            res["AccentGreenBrush"] = p.Brush(p.AccentGreen);
            res["AccentAmberBrush"] = p.Brush(p.AccentAmber);
            res["WhiteBrush"] = Brushes.White;
            res["TransparentBrush"] = Brushes.Transparent;
        }

        public static Style MakeRoundedButtonStyle(string bgKey, string fgKey, string hoverBgKey, string borderKey, double radius, Thickness padding)
        {
            Style st = new Style(typeof(Button));
            st.Setters.Add(new Setter(Control.FontFamilyProperty, new FontFamily("Segoe UI")));
            st.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            st.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
            st.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            st.Setters.Add(new Setter(Control.PaddingProperty, padding));
            st.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension(bgKey)));
            st.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension(fgKey)));
            st.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension(borderKey)));

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension(hoverBgKey), "bd"));
            tpl.Triggers.Add(hover);

            Trigger pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AccentBtnHoverBrush"), "bd"));
            pressed.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBlueBrush"), "bd"));
            tpl.Triggers.Add(pressed);

            Trigger disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.5));
            tpl.Triggers.Add(disabled);

            st.Setters.Add(new Setter(Control.TemplateProperty, tpl));

            Trigger stPressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            stPressed.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            st.Triggers.Add(stPressed);

            return st;
        }

        public static Style MakeToggleChipStyle(double radius, Thickness padding)
        {
            Style st = new Style(typeof(ToggleButton));
            st.Setters.Add(new Setter(Control.FontFamilyProperty, new FontFamily("Segoe UI")));
            st.Setters.Add(new Setter(Control.FontSizeProperty, 11.5));
            st.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            st.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
            st.Setters.Add(new Setter(Control.PaddingProperty, padding));
            st.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            st.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("BgInputBrush")));
            st.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextMutedBrush")));
            st.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("BorderBrushKey")));

            ControlTemplate tpl = new ControlTemplate(typeof(ToggleButton));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;

            Trigger checkedTrig = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            checkedTrig.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AccentBtnBrush"), "bd"));
            checkedTrig.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBlueBrush"), "bd"));
            tpl.Triggers.Add(checkedTrig);

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBlueBrush"), "bd"));
            tpl.Triggers.Add(hover);

            Trigger pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AccentBtnHoverBrush"), "bd"));
            tpl.Triggers.Add(pressed);

            st.Setters.Add(new Setter(Control.TemplateProperty, tpl));

            Trigger stChecked = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            stChecked.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            st.Triggers.Add(stChecked);

            Trigger stPressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            stPressed.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            st.Triggers.Add(stPressed);

            return st;
        }

        public static Style MakeTabItemStyle()
        {
            Style st = new Style(typeof(TabItem));
            st.Setters.Add(new Setter(Control.FontFamilyProperty, new FontFamily("Segoe UI")));
            st.Setters.Add(new Setter(Control.FontSizeProperty, 12.5));
            st.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            st.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
            st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(16, 8, 16, 8)));
            st.Setters.Add(new Setter(Control.MarginProperty, new Thickness(0, 0, 4, 0)));
            st.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("BgCardAltBrush")));
            st.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextMutedBrush")));
            st.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("BorderBrushKey")));
            st.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1, 1, 1, 0)));

            ControlTemplate tpl = new ControlTemplate(typeof(TabItem));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "tabBd";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8, 8, 0, 0));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;

            Trigger sel = new Trigger { Property = TabItem.IsSelectedProperty, Value = true };
            sel.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AccentBtnBrush"), "tabBd"));
            sel.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBtnBrush"), "tabBd"));
            tpl.Triggers.Add(sel);

            MultiTrigger hov = new MultiTrigger();
            hov.Conditions.Add(new Condition(UIElement.IsMouseOverProperty, true));
            hov.Conditions.Add(new Condition(TabItem.IsSelectedProperty, false));
            hov.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BgHoverBrush"), "tabBd"));
            tpl.Triggers.Add(hov);

            st.Setters.Add(new Setter(Control.TemplateProperty, tpl));

            Trigger stSel = new Trigger { Property = TabItem.IsSelectedProperty, Value = true };
            stSel.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            st.Triggers.Add(stSel);

            MultiTrigger stHov = new MultiTrigger();
            stHov.Conditions.Add(new Condition(UIElement.IsMouseOverProperty, true));
            stHov.Conditions.Add(new Condition(TabItem.IsSelectedProperty, false));
            stHov.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextPrimaryBrush")));
            st.Triggers.Add(stHov);

            return st;
        }
    }
}
