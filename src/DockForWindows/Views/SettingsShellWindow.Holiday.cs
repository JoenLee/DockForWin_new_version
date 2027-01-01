using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DockForWindows.Services;

namespace DockForWindows.Views;

internal partial class SettingsShellWindow
{
    private TextBlock? _appTitle;
    private Grid? _holidayTopHost;
    private Image? _holidayTitle;
    private Image? _holidayTopLeftIcon, _holidayTopRightIcon;
    private string? _headerArtworkId;
    private ImageSource? _headerLeftArtwork, _headerRightArtwork;

    private Viewbox? _holidayRail;
    private Action? _fitHolidayRail;
    private Image? _railGreeting, _railLeft, _railRight;
    private System.Windows.Shapes.Rectangle? _railSeal;
    private BitmapSource? _sealArtwork, _paintedGreeting, _yearDigits;
    private System.Windows.Shapes.Path? _yearSparks;

    private static string? WesternGreeting(string id) => id switch
    {
        "valentines" => "Happy Valentine’s Day!",
        "st-patrick" => "Lá Fhéile Pádraig sona duit!",
        "april-fools" => "Happy April Fools’ Day!",
        "easter" => "Happy Easter!",
        "mothers-day" => "Happy Mother’s Day!",
        "fathers-day" => "Happy Father’s Day!",
        "halloween" => "Happy Halloween!",
        "dia-de-muertos" => "¡Feliz Día de Muertos!",
        "thanksgiving" => "Happy Thanksgiving!",
        "christmas" => "Merry Christmas!",
        _ => null
    };

    private static string NewYearLabel(string seasonKey)
    {
        // A cross-year season is keyed by its December, including Jan 2.
        if (seasonKey.StartsWith("new-year:", StringComparison.Ordinal) &&
            int.TryParse(seasonKey.AsSpan("new-year:".Length), out int year))
            return (year + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return (DateTime.Today.AddDays(-2).Year + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private DrawingImage? PaintYear(string year)
    {
        if (_yearDigits is null) return null;
        var digits = new DrawingGroup();
        int width = _yearDigits.PixelWidth / 10;
        for (int i = 0; i < year.Length; i++)
        {
            var crop = new Int32Rect((year[i] - '0') * width, 0, width, _yearDigits.PixelHeight);
            var digit = new CroppedBitmap(_yearDigits, crop);
            var rect = new Rect(i * 20, i % 2, 20, 27);
            digits.Children.Add(new ImageDrawing(digit, rect));
        }
        var art = new DrawingImage(digits);
        art.Freeze();
        return art;
    }

    private Viewbox BuildHolidayRail(ScrollViewer scroll, StackPanel rows)
    {
        var canvas = new Grid { Width = 132, Height = 74 };
        _railLeft = new Image { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        _railRight = new Image { HorizontalAlignment = HorizontalAlignment.Right };
        _yearSparks = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M46 16 Q47 20 51 21 Q47 22 46 26 Q45 22 41 21 Q45 20 46 16Z M82 8 Q83 12 87 13 Q83 14 82 18 Q81 14 77 13 Q81 12 82 8Z M112 47 Q113 50 116 51 Q113 52 112 55 Q111 52 108 51 Q111 50 112 47Z"),
            Fill = DesignSystem.Brush(Color.FromRgb(210, 141, 36))
        };
        _railSeal = new System.Windows.Shapes.Rectangle
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _railGreeting = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        canvas.Children.Add(_railLeft);
        canvas.Children.Add(_railRight);
        canvas.Children.Add(_yearSparks);
        canvas.Children.Add(_railSeal);
        canvas.Children.Add(_railGreeting);

        _holidayRail = new Viewbox
        {
            Child = canvas,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 10),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetAutomationId(_holidayRail, "settings-holiday-rail");
        void Fit()
        {
            double available = scroll.ActualHeight - rows.ActualHeight - rows.Margin.Top - rows.Margin.Bottom - 16;
            _frogRail.MaxHeight = Math.Max(0, available);
            _frogRail.Visibility = _frogRail.Source is not null && available >= 48
                ? Visibility.Visible : Visibility.Collapsed;
            _holidayRail.MaxHeight = Math.Clamp(available, 0, canvas.Height);
            _holidayRail.Visibility = (_railGreeting.Source is not null || _sealArtwork is not null) && available >= 48
                ? Visibility.Visible : Visibility.Collapsed;
        }
        rows.SizeChanged += (_, _) => Fit();
        scroll.SizeChanged += (_, _) => Fit();
        _fitHolidayRail = Fit;
        return _holidayRail;
    }

    private void ApplyHolidayRail(ActiveHolidayEasterEgg? active)
    {
        if (_holidayRail is null || _railGreeting is null || _railSeal is null ||
            _railLeft is null || _railRight is null || _yearSparks is null) return;
        bool year = _headerArtworkId == "new-year";
        bool seal = _sealArtwork is not null;
        string? label = year && active is not null ? NewYearLabel(active.SeasonKey) : WesternGreeting(_headerArtworkId ?? "");
        _yearSparks.Visibility = year ? Visibility.Visible : Visibility.Collapsed;
        _railGreeting.Source = year && label is not null ? PaintYear(label) : _paintedGreeting;
        _railGreeting.Visibility = _railGreeting.Source is null ? Visibility.Collapsed : Visibility.Visible;
        _railSeal.Visibility = seal ? Visibility.Visible : Visibility.Collapsed;
        _railLeft.Source = _headerLeftArtwork;
        _railRight.Source = _headerRightArtwork;
        if (active is null || (!seal && _railGreeting.Source is null))
        {
            _holidayRail.Visibility = Visibility.Collapsed;
            _railSeal.OpacityMask = null;
            return;
        }

        if (_sealArtwork is not null)
        {
            var accent = active.AccentColor;
            double adjustment = Design.Dark ? .48 : .43;
            double target = Design.Dark ? 255 : 0;
            byte Shade(byte value) => (byte)Math.Round(value * (1 - adjustment) + target * adjustment);
            _railSeal.Fill = DesignSystem.Brush(Color.FromRgb(Shade(accent.R), Shade(accent.G), Shade(accent.B)));
            _railSeal.OpacityMask = new ImageBrush(_sealArtwork);
            _railSeal.Height = _sealArtwork.PixelHeight > 300 ? 65 : 55;
            _railSeal.Width = _railSeal.Height * _sealArtwork.PixelWidth / _sealArtwork.PixelHeight;
        }
        _railGreeting.Width = year ? 80 : 104;
        _railGreeting.Height = year ? 28 : 30;
        _railGreeting.Margin = year ? new Thickness(0, 15, 0, 0) : new Thickness();
        _railLeft.Width = _railLeft.Height = year ? 19 : seal ? 23 : 17;
        _railRight.Width = _railRight.Height = year ? 28 : seal ? 22 : 17;
        _railRight.VerticalAlignment = year ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        if (year)
        {
            _railLeft.Margin = new Thickness(20, 10, 0, 0);
            _railRight.Margin = new Thickness(0, 3, 16, 0);
        }
        else
        {
            bool singleLine = _headerArtworkId == "easter";
            double inset = seal ? 30 : singleLine ? 19 : 23;
            double vertical = seal ? 15 : singleLine ? 12 : 7;
            _railLeft.Margin = new Thickness(inset, vertical, 0, 0);
            _railRight.Margin = new Thickness(0, 0, inset, vertical);
        }
        AutomationProperties.SetName(_holidayRail, label ?? active.Config.TitleZh.Split('·')[0].Trim());
        _fitHolidayRail?.Invoke();
    }


    protected string? HolidayAccentOverride { get; set; }

    private Grid BuildHolidayTopDecorations()
    {
        var host = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetAutomationId(host, "settings-holiday-top-decor");
        host.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        host.ColumnDefinitions.Add(new() { Width = new GridLength(108) });
        host.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        Image AddImage(int column, double width, double height, Thickness margin)
        {
            var image = new Image
            {
                Width = width,
                Height = height,
                Margin = margin,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            Grid.SetColumn(image, column);
            host.Children.Add(image);
            return image;
        }

        _holidayTopLeftIcon = AddImage(0, 22, 22, new Thickness(0, 0, 6, 0));
        _holidayTitle = AddImage(1, 108, 40, new Thickness());
        _holidayTopRightIcon = AddImage(2, 22, 22, new Thickness(6, 0, 0, 0));
        AutomationProperties.SetAutomationId(_holidayTitle, "settings-holiday-title");
        AutomationProperties.SetName(_holidayTitle, "DockForWin");
        _holidayTopHost = host;
        return host;
    }

    internal static BitmapSource? LoadHolidayArtwork(string id, string part)
    {
        int decodeWidth = part switch
        {
            "title" => 432,
            "seal" => 112,
            "greeting" => 448,
            "digits" => 960,
            _ => 96
        };
        string diskPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Holidays", id, part + ".png");
        if (System.IO.File.Exists(diskPath))
        {
            using var fs = System.IO.File.OpenRead(diskPath);
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.DecodePixelWidth = decodeWidth;
            img.StreamSource = fs;
            img.EndInit();
            img.Freeze();
            return img;
        }
        // Fallback if built with embedded holiday resources.
        string resourceId = id.Replace('-', '_');
        using var stream = typeof(SettingsShellWindow).Assembly.GetManifestResourceStream(
            $"DockForWindows.Assets.Holidays.{resourceId}.{part}.png");
        if (stream is null) return null;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = decodeWidth;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void ApplyHeaderArtwork(ActiveHolidayEasterEgg? active)
    {
        if (_holidayTitle is null || _appTitle is null) return;
        var id = active?.Config.Id.Trim().ToLowerInvariant();
        if (_headerArtworkId != id)
        {
            _headerArtworkId = id;
            _sealArtwork = id is null ? null : LoadHolidayArtwork(id, "seal");
            _paintedGreeting = id is null || _sealArtwork is not null ? null : LoadHolidayArtwork(id, "greeting");
            _yearDigits = id == "new-year" ? LoadHolidayArtwork(id, "digits") : null;
            _holidayTitle.Source = id is null ? null : LoadHolidayArtwork(id, "title");
            _headerLeftArtwork = id is null ? null : LoadHolidayArtwork(id, "left");
            _headerRightArtwork = id is null ? null : LoadHolidayArtwork(id, "right");
        }
        bool showTitle = _holidayTitle.Source is not null;
        _appTitle.Visibility = showTitle || ShowMilkFrog ? Visibility.Collapsed : Visibility.Visible;
        _holidayTitle.Visibility = showTitle ? Visibility.Visible : Visibility.Collapsed;
        if (active is null) return;
        _holidayTopLeftIcon!.Source = _headerLeftArtwork ?? active.DockImage;
        _holidayTopRightIcon!.Source = _headerRightArtwork ?? active.LaunchpadImage;
    }

    internal void ApplyHolidayTheme(ActiveHolidayEasterEgg? active, Palette uiPalette)
    {
        if (ShowMilkFrog) active = null;
        string? nextAccent = active is null
            ? null
            : $"#{active.AccentColor.R:X2}{active.AccentColor.G:X2}{active.AccentColor.B:X2}";
        bool accentChanged = !string.Equals(HolidayAccentOverride, nextAccent, StringComparison.OrdinalIgnoreCase);
        HolidayAccentOverride = nextAccent;
        if (accentChanged)
            ApplySettingsPalette(uiPalette);

        ApplyMilkFrogTheme();
        ApplyHolidayInk(active);
        ApplyHeaderArtwork(active);
        ApplyHolidayRail(active);
        if (_holidayTopHost is not null)
            _holidayTopHost.Visibility = active is null ? Visibility.Collapsed : Visibility.Visible;
    }
}

