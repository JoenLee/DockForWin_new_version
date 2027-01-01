using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using DockForWindows.Services;

namespace DockForWindows.Views;

internal partial class SettingsShellWindow
{
    private static readonly BitmapCache StaticInkCache = CreateStaticInkCache();
    private static BitmapCache CreateStaticInkCache()
    {
        var cache = new BitmapCache { EnableClearType = false, RenderAtScale = 1, SnapsToDevicePixels = false };
        cache.Freeze();
        return cache;
    }
    private readonly Grid _holidayInk = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Image _paperFiber = new() { Stretch = Stretch.Fill, Opacity = .42 };
    private readonly Border _washTexture = new();
    private readonly Border _paperWash = new();
    private readonly Border _veinTexture = new();
    private ImageBrush? _lightVeins, _darkVeins, _lightWash;
    private readonly Border _inkReveal = new();
    private string? _inkSeason;
    private int _activeSweeps;

    private void AttachHolidayInk(Grid shell)
    {
        Grid.SetColumnSpan(_holidayInk, 2);
        Grid.SetRowSpan(_holidayInk, 2);
        _washTexture.Child = _paperWash;
        _veinTexture.Child = _inkReveal;
        _holidayInk.Children.Add(_paperFiber);
        _holidayInk.Children.Add(_washTexture);
        _holidayInk.Children.Add(_veinTexture);
        shell.Children.Add(_holidayInk);
        _holidayInk.Unloaded += (_, _) => FinishPaperSweep();
    }

    private static BitmapSource? ReadPaperTexture(string name)
    {
        string? local = AppPaths.FindContentFile("Assets", name.Replace('/', System.IO.Path.DirectorySeparatorChar) + ".png");
        if (local is null) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 960;
            image.UriSource = new Uri(local, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    private void ApplyHolidayInk(ActiveHolidayEasterEgg? active)
    {
        if (active is null || SystemParameters.HighContrast)
        {
            _holidayInk.Visibility = Visibility.Collapsed;
            FinishPaperSweep();
            _inkSeason = null;
            return;
        }

        bool dark = Design.Dark;
        if (dark)
        {
            if (_darkVeins is null && ReadPaperTexture("HolidayInk/veins") is { } dv) { _darkVeins = new ImageBrush(dv); _darkVeins.Freeze(); }
            _veinTexture.OpacityMask = _darkVeins;
        }
        else
        {
            _paperFiber.Source ??= ReadPaperTexture("HolidayPaper/fiber");
            if (_lightWash is null && ReadPaperTexture("HolidayPaper/wash") is { } lw) { _lightWash = new ImageBrush(lw); _lightWash.Freeze(); }
            _washTexture.OpacityMask = _lightWash;
            if (_lightVeins is null && ReadPaperTexture("HolidayPaper/veins") is { } lv) { _lightVeins = new ImageBrush(lv); _lightVeins.Freeze(); }
            _veinTexture.OpacityMask = _lightVeins;
        }
        bool hasAnyTexture = dark ? _darkVeins is not null : (_paperFiber.Source is not null || _lightWash is not null || _lightVeins is not null);
        if (!hasAnyTexture)
        {
            _holidayInk.Visibility = Visibility.Collapsed;
            FinishPaperSweep();
            _inkSeason = null;
            return;
        }
        _paperFiber.Visibility = _washTexture.Visibility = dark ? Visibility.Collapsed : Visibility.Visible;
        var accent = active.AccentColor;
        double gray = accent.R * .299 + accent.G * .587 + accent.B * .114;
        byte Tone(byte channel) => (byte)Math.Round((channel * .64 + gray * .36) * .8 + (dark ? 44 : 6));
        var ink = Color.FromRgb(Tone(accent.R), Tone(accent.G), Tone(accent.B));
        _paperWash.Background = DesignSystem.Brush(DesignSystem.WithAlpha(ink, .29));
        _inkReveal.Background = DesignSystem.Brush(DesignSystem.WithAlpha(ink, dark ? .37 : .49));
        _holidayInk.Visibility = Visibility.Visible;

        if (!_draft.Animations || !SystemParameters.ClientAreaAnimation)
        {
            FinishPaperSweep();
        }
        else if (_inkSeason != active.SeasonKey)
        {
            _holidayInk.CacheMode = null;
            _activeSweeps = 0;
            if (!dark) SweepPaper(_paperWash, .22, 1.55, 0);
            SweepPaper(_inkReveal, dark ? .16 : .12, dark ? 1.6 : 1.62, dark ? 0 : .13);
        }
        else if (_activeSweeps == 0 && _holidayInk.CacheMode is null)
        {
            _holidayInk.CacheMode = StaticInkCache;
        }
        _inkSeason = active.SeasonKey;
    }

    private void SweepPaper(Border layer, double feather, double seconds, double delay)
    {
        _activeSweeps++;
        var motion = new TranslateTransform(0, -feather);
        var edge = new LinearGradientBrush(Colors.White, Colors.Transparent, new Point(0, 0), new Point(0, feather))
        {
            RelativeTransform = motion
        };
        layer.OpacityMask = edge;
        var animation = new DoubleAnimation(-feather, 1, TimeSpan.FromSeconds(seconds))
        {
            BeginTime = TimeSpan.FromSeconds(delay),
            FillBehavior = FillBehavior.Stop
        };
        if (ControlMotion.RefreshRate > 1)
            Timeline.SetDesiredFrameRate(animation, (int)Math.Ceiling(ControlMotion.RefreshRate));
        animation.Completed += (_, _) =>
        {
            if (ReferenceEquals(layer.OpacityMask, edge)) layer.OpacityMask = null;
            if (_activeSweeps > 0 && --_activeSweeps == 0 && _holidayInk.Visibility == Visibility.Visible)
                _holidayInk.CacheMode = StaticInkCache;
        };
        motion.BeginAnimation(TranslateTransform.YProperty, animation);
    }

    private void FinishPaperSweep()
    {
        _activeSweeps = 0;
        _paperWash.OpacityMask = null;
        _inkReveal.OpacityMask = null;
        _holidayInk.CacheMode = _holidayInk.Visibility == Visibility.Visible ? StaticInkCache : null;
    }
}