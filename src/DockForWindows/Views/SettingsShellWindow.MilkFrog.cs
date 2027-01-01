using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DockForWindows.Views;

internal partial class SettingsShellWindow
{
    protected const string MilkFrogYellow = "#FDC344";
    protected bool ShowMilkFrog => _draft.UseMilkFrogTheme && !SystemParameters.HighContrast;
    private readonly Dictionary<string, BitmapSource> _frogArtwork = new();
    private readonly Image _frogTitle = FrogImage("settings-frog-title", 156, 36);
    private readonly Image _frogPeek = FrogImage("settings-frog-peek", 60, 44);
    private readonly Image _frogRail = FrogImage("settings-frog-rail", 110, 104);
    private readonly List<(Image Image, string Pose)> _frogPanels = new();

    private static Image FrogImage(string id, double width, double height)
    {
        var image = new Image
        {
            Width = width, Height = height, Stretch = Stretch.Uniform,
            IsHitTestVisible = false, Visibility = Visibility.Collapsed
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        AutomationProperties.SetAutomationId(image, id);
        return image;
    }

    private BitmapSource? FrogArtwork(string pose)
    {
        if (_frogArtwork.TryGetValue(pose, out var cached)) return cached;
        string? local = DockForWindows.Services.AppPaths.FindContentFile("Assets", "MilkFrog", pose + ".png");
        if (local is null) return null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = pose == "title" ? 624 : 288;
            bitmap.UriSource = new Uri(local, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return _frogArtwork[pose] = bitmap;
        }
        catch
        {
            return null;
        }
    }

    protected FrameworkElement FrogPanelHeading(string heading, string pose)
    {
        var row = new Grid();
        row.Children.Add(GroupTitle(heading));
        var sticker = FrogImage("settings-frog-" + pose, 48, 34);
        sticker.HorizontalAlignment = HorizontalAlignment.Right;
        sticker.VerticalAlignment = VerticalAlignment.Bottom;
        sticker.Margin = new Thickness(0, 0, 20, 0);
        _frogPanels.Add((sticker, pose));
        row.Children.Add(sticker);
        return row;
    }

    private void UpdateFrogPose()
    {
        if (!ShowMilkFrog) return;
        string pose = _pages.CurrentKey switch
        {
            "motion" => "run",
            "apps" or "about" => "wave",
            "performance" => "run",
            "developer" => "music",
            _ => "stand"
        };
        _frogRail.Source = FrogArtwork(pose);
        _fitHolidayRail?.Invoke();
    }

    private void ApplyMilkFrogTheme()
    {
        void SetArtwork(Image image, string pose)
        {
            var art = ShowMilkFrog ? FrogArtwork(pose) : null;
            image.Source = art;
            image.Visibility = art is not null ? Visibility.Visible : Visibility.Collapsed;
        }
        SetArtwork(_frogTitle, "title");
        SetArtwork(_frogPeek, "peek");
        foreach (var (image, pose) in _frogPanels) SetArtwork(image, pose);
        if (ShowMilkFrog) UpdateFrogPose();
        else
        {
            _frogRail.Source = null;
            _frogRail.Visibility = Visibility.Collapsed;
        }
    }
}
