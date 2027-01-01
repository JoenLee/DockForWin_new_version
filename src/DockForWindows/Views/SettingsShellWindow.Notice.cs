using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace DockForWindows.Views;

internal partial class SettingsShellWindow
{
    private Grid? _usageNoticeOverlay;
    private Border? _usageNoticeScrim;
    private Border? _usageNoticeCard;
    private ScaleTransform? _usageNoticeScale;
    private CheckBox? _usageNoticeDontShow;
    private bool _usageNoticeVisible;
    protected Action<bool>? OnUsageNoticeAcknowledged;

    private void AttachUsageNotice(Grid shell)
    {
        var overlay = new Grid
        {
            Visibility = Visibility.Collapsed,
            Opacity = 0,
            IsHitTestVisible = false
        };
        Grid.SetColumnSpan(overlay, 2);
        Grid.SetRowSpan(overlay, 2);
        Panel.SetZIndex(overlay, 90);
        AutomationProperties.SetAutomationId(overlay, "settings-usage-notice-overlay");

        var scrim = new Border
        {
            Background = DesignSystem.Brush(Color.FromArgb(118, 12, 14, 20)),
            IsHitTestVisible = true
        };
        overlay.Children.Add(scrim);

        var scale = new ScaleTransform(.95, .95);
        var cardShadowCache = new BitmapCache { EnableClearType = false, RenderAtScale = 1, SnapsToDevicePixels = false };
        cardShadowCache.Freeze();

        var cardHost = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(28, 36, 28, 28),
            RenderTransformOrigin = new Point(.5, .5),
            RenderTransform = scale
        };

        var shadowRect = new Border
        {
            CornerRadius = new CornerRadius(18),
            Background = Brushes.Black,
            Opacity = .24,
            IsHitTestVisible = false,
            CacheMode = cardShadowCache,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 32, ShadowDepth = 10, Direction = 270, Opacity = .75, RenderingBias = RenderingBias.Performance }
        };
        cardHost.Children.Add(shadowRect);

        var card = new Border
        {
            Width = 500,
            MaxWidth = 520,
            CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(24, 20, 24, 20)
        };
        card.SetResourceReference(Border.BackgroundProperty, "SettingsCard");
        card.SetResourceReference(Border.BorderBrushProperty, "SettingsGroupEdge");
        AutomationProperties.SetAutomationId(card, "settings-usage-notice-card");

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Header: ! 告示 / ! Notice
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 12)
        };
        var badge = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(14),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        badge.SetResourceReference(Border.BackgroundProperty, "SettingsPrimaryTint");
        var bang = new TextBlock
        {
            Text = "!",
            FontFamily = DesignSystem.DisplayFont,
            FontSize = 16.5,
            FontWeight = FontWeights.ExtraBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -.5, 0, 0)
        };
        bang.SetResourceReference(TextBlock.ForegroundProperty, "SettingsAccentInk");
        badge.Child = bang;
        header.Children.Add(badge);

        var title = new TextBlock
        {
            Text = LocalizedText.Get("告示"),
            FontFamily = DesignSystem.DisplayFont,
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "SettingsInk");
        header.Children.Add(title);
        layout.Children.Add(header);

        // Body: unfinished features & tactful compatibility disclaimer
        var bodyScroll = new ScrollViewer
        {
            MaxHeight = 320,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false
        };
        var bodyStack = new StackPanel();

        var intro = new TextBlock
        {
            Text = LocalizedText.Get("感谢您体验 DockForWin！在开始使用前，有几项功能现状与兼容说明希望提前告知您："),
            FontSize = 13,
            LineHeight = 20,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        intro.SetResourceReference(TextBlock.ForegroundProperty, "SettingsMuted");
        bodyStack.Children.Add(intro);

        Border MakeBlock(string heading, params string[] paragraphs)
        {
            var inner = new StackPanel();
            var h = new TextBlock
            {
                Text = heading,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 6)
            };
            h.SetResourceReference(TextBlock.ForegroundProperty, "SettingsInk");
            inner.Children.Add(h);
            for (int i = 0; i < paragraphs.Length; i++)
            {
                var p = new TextBlock
                {
                    Text = paragraphs[i],
                    FontSize = 12.5,
                    LineHeight = 19.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, i == 0 ? 0 : 6, 0, 0)
                };
                p.SetResourceReference(TextBlock.ForegroundProperty, "SettingsMuted");
                inner.Children.Add(p);
            }
            var box = new Border
            {
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(13, 10, 13, 11),
                Child = inner
            };
            box.SetResourceReference(Border.BackgroundProperty, "SettingsQuiet");
            box.SetResourceReference(Border.BorderBrushProperty, "SettingsLine");
            return box;
        }

        var featuresBlock = MakeBlock(
            LocalizedText.Get("部分功能仍在完善中"),
            LocalizedText.Get("• 音乐播放与实时歌词目前已针对常见支持系统媒体控制的播放器（如网易云音乐、QQ 音乐、酷狗音乐、Apple Music 等）进行适配；部分其他音乐软件暂未接入，受限于各客户端自身接口机制，后续也可能无法完整实现歌词或进度同步，敬请见谅。"),
            LocalizedText.Get("• 系统通知接管、桌面抽屉收纳与任务栏隐藏等功能依赖 Windows 系统权限及运行环境，在不同系统版本上的表现可能略有差异。"));
        bodyStack.Children.Add(featuresBlock);

        var disclaimerBlock = MakeBlock(
            LocalizedText.Get("兼容性与使用说明"),
            LocalizedText.Get("本软件目前主要在开发者本机环境中完成开发与测试，尚未能覆盖全部电脑硬件、显卡驱动、高分屏缩放与系统环境。如在您的设备上偶发动画卡顿、画面异常、短暂黑屏或意外闪退等情况，还望您多多包涵；您可随时在设置中调低玻璃效果、切换材质，或通过系统托盘退出程序。"),
            LocalizedText.Get("本软件为个人免费作品并按现状提供，因设备环境差异造成的使用异常及相关问题，恳请理解开发者暂无法承担相应责任。"));
        disclaimerBlock.Margin = new Thickness(0, 10, 0, 0);
        bodyStack.Children.Add(disclaimerBlock);

        bodyScroll.Content = bodyStack;
        Grid.SetRow(bodyScroll, 1);
        layout.Children.Add(bodyScroll);

        // Footer: bottom-left "下次不再提示" square checkbox + bottom-center "我已知晓" button
        var footer = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };

        var dontShow = new CheckBox
        {
            Content = LocalizedText.Get("下次不再提示"),
            IsChecked = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(2, 0, 0, 12),
            Cursor = Cursors.Hand,
            Template = BuildSquareCheckBoxTemplate()
        };
        dontShow.SetResourceReference(Control.ForegroundProperty, "SettingsMuted");
        AutomationProperties.SetAutomationId(dontShow, "usage-notice-dont-show");
        AutomationProperties.SetName(dontShow, LocalizedText.Get("下次不再提示"));
        footer.Children.Add(dontShow);

        var ackBtn = new Button
        {
            Content = LocalizedText.Get("我已知晓"),
            MinWidth = 136,
            Height = 36,
            Padding = new Thickness(22, 0, 22, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Cursor = Cursors.Hand,
            Template = BuildAcknowledgeButtonTemplate()
        };
        ackBtn.SetResourceReference(Control.BackgroundProperty, "SettingsAccent");
        ackBtn.Foreground = Brushes.White;
        AutomationProperties.SetAutomationId(ackBtn, "usage-notice-acknowledge");
        AutomationProperties.SetName(ackBtn, LocalizedText.Get("我已知晓"));
        ackBtn.Click += (_, _) => AcknowledgeUsageNotice();
        footer.Children.Add(ackBtn);

        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);

        card.Child = layout;
        cardHost.Children.Add(card);
        overlay.Children.Add(cardHost);

        _usageNoticeOverlay = overlay;
        _usageNoticeScrim = scrim;
        _usageNoticeCard = card;
        _usageNoticeScale = scale;
        _usageNoticeDontShow = dontShow;
        shell.Children.Add(overlay);
    }

    private static ControlTemplate BuildSquareCheckBoxTemplate()
    {
        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        row.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

        var box = new FrameworkElementFactory(typeof(Border)) { Name = "CheckBoxFrame" };
        box.SetValue(FrameworkElement.WidthProperty, 16.0);
        box.SetValue(FrameworkElement.HeightProperty, 16.0);
        box.SetValue(Border.CornerRadiusProperty, new CornerRadius(4.5));
        box.SetValue(Border.BorderThicknessProperty, new Thickness(1.4));
        box.SetResourceReference(Border.BorderBrushProperty, "SettingsControlStroke");
        box.SetResourceReference(Border.BackgroundProperty, "SettingsField");
        box.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        box.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));

        var mark = new FrameworkElementFactory(typeof(Path)) { Name = "CheckMark" };
        mark.SetValue(Path.DataProperty, Geometry.Parse("M 2.5,6.2 L 5.6,9.3 L 11.2,3.2"));
        mark.SetValue(Shape.StrokeProperty, Brushes.White);
        mark.SetValue(Shape.StrokeThicknessProperty, 1.9);
        mark.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
        mark.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
        mark.SetValue(Shape.StrokeLineJoinProperty, PenLineJoin.Round);
        mark.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        mark.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        mark.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
        box.AppendChild(mark);
        row.AppendChild(box);

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(TextBlock.FontSizeProperty, 12.5);
        row.AppendChild(presenter);

        var template = new ControlTemplate(typeof(CheckBox)) { VisualTree = row };
        var isChecked = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
        isChecked.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("SettingsAccent"), "CheckBoxFrame"));
        isChecked.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("SettingsAccent"), "CheckBoxFrame"));
        isChecked.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "CheckMark"));
        template.Triggers.Add(isChecked);
        return template;
    }

    private static ControlTemplate BuildAcknowledgeButtonTemplate()
    {
        var root = new FrameworkElementFactory(typeof(Grid));
        var body = new FrameworkElementFactory(typeof(Border)) { Name = "AckBody" };
        body.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        body.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        root.AppendChild(body);

        var veil = new FrameworkElementFactory(typeof(Border)) { Name = "AckVeil" };
        veil.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        veil.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        veil.SetValue(UIElement.IsHitTestVisibleProperty, false);
        root.AppendChild(veil);

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetBinding(FrameworkElement.MarginProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        root.AppendChild(presenter);

        var template = new ControlTemplate(typeof(Button)) { VisualTree = root };
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, DesignSystem.Brush(Color.FromArgb(26, 255, 255, 255)), "AckVeil"));
        template.Triggers.Add(hover);
        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Border.BackgroundProperty, DesignSystem.Brush(Color.FromArgb(46, 0, 0, 0)), "AckVeil"));
        template.Triggers.Add(pressed);
        return template;
    }

    protected void ShowUsageNotice(bool force = false)
    {
        if (_usageNoticeOverlay is null || _usageNoticeScale is null) return;
        if (!force && _draft.DismissedUsageNotice) return;
        if (_usageNoticeDontShow is not null)
            _usageNoticeDontShow.IsChecked = _draft.DismissedUsageNotice;
        if (_usageNoticeScrim is not null)
            _usageNoticeScrim.Background = DesignSystem.Brush(Design.Dark ? Color.FromArgb(148, 8, 10, 14) : Color.FromArgb(104, 16, 18, 24));
        _usageNoticeVisible = true;
        _usageNoticeOverlay.Visibility = Visibility.Visible;
        _usageNoticeOverlay.IsHitTestVisible = true;

        bool animate = IsLoaded && _draft.Animations && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
        if (animate)
        {
            ControlMotion.Stop(_usageNoticeOverlay, UIElement.OpacityProperty, 0);
            ControlMotion.To(_usageNoticeOverlay, UIElement.OpacityProperty, 1, speed: 1.5, damping: .96);
            ControlMotion.To(_usageNoticeScale, ScaleTransform.ScaleXProperty, 1, from: .94, speed: 1.6, damping: .86);
            ControlMotion.To(_usageNoticeScale, ScaleTransform.ScaleYProperty, 1, from: .94, speed: 1.6, damping: .86);
        }
        else
        {
            ControlMotion.Stop(_usageNoticeOverlay, UIElement.OpacityProperty, 1);
            ControlMotion.Stop(_usageNoticeScale, ScaleTransform.ScaleXProperty, 1);
            ControlMotion.Stop(_usageNoticeScale, ScaleTransform.ScaleYProperty, 1);
        }
    }

    private void AcknowledgeUsageNotice()
    {
        if (_usageNoticeOverlay is null || _usageNoticeScale is null || !_usageNoticeVisible) return;
        _usageNoticeVisible = false;
        bool dontShow = _usageNoticeDontShow?.IsChecked == true;
        if (dontShow) _draft.DismissedUsageNotice = true;
        OnUsageNoticeAcknowledged?.Invoke(dontShow);
        _usageNoticeOverlay.IsHitTestVisible = false;

        bool animate = IsLoaded && _draft.Animations && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
        if (animate)
        {
            ControlMotion.To(_usageNoticeScale, ScaleTransform.ScaleXProperty, .96, speed: 1.8, damping: .94);
            ControlMotion.To(_usageNoticeScale, ScaleTransform.ScaleYProperty, .96, speed: 1.8, damping: .94);
            ControlMotion.To(_usageNoticeOverlay, UIElement.OpacityProperty, 0, speed: 1.8, damping: .96, completed: () =>
            {
                if (!_usageNoticeVisible && _usageNoticeOverlay is not null)
                    _usageNoticeOverlay.Visibility = Visibility.Collapsed;
            });
        }
        else
        {
            ControlMotion.Stop(_usageNoticeOverlay, UIElement.OpacityProperty, 0);
            ControlMotion.Stop(_usageNoticeScale, ScaleTransform.ScaleXProperty, 1);
            ControlMotion.Stop(_usageNoticeScale, ScaleTransform.ScaleYProperty, 1);
            _usageNoticeOverlay.Visibility = Visibility.Collapsed;
        }
    }
}
