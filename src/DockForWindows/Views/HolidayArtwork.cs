using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DockForWindows.Views;

internal static class HolidayArtwork
{
    internal static ImageSource CreatePreset(string? preset, bool launchpadVariant, Color accent, Color secondary)
    {
        string key = (preset ?? "").Trim().ToLowerInvariant();
        var drawing = key switch
        {
            "christmas" => launchpadVariant ? BuildChristmasTree(accent, secondary) : BuildSantaHat(accent, secondary),
            "spring" or "lantern" => launchpadVariant ? BuildSparkle(accent, secondary) : BuildLantern(accent),
            "firecracker" => launchpadVariant ? BuildLantern(accent) : BuildFirecracker(accent, secondary),
            "newyear" or "sparkle" => BuildSparkle(accent, secondary),
            "national" => launchpadVariant ? BuildLantern(accent) : BuildStarRibbon(accent, secondary),
            "moon" or "mooncake" => launchpadVariant ? BuildLantern(accent) : BuildFullMoon(accent, secondary),
            "zongzi" => BuildZongzi(accent, secondary),
            "willow" or "qingming" => BuildWillow(accent, secondary),
            "labor" => BuildSunBadge(accent, secondary),
            "laba" => BuildPorridgeBowl(accent, secondary),
            "dragon" => BuildAuspiciousCloud(accent, secondary),
            "blossom" => BuildBlossom(accent, secondary),
            "qixi" => BuildTwinStars(accent, secondary),
            "lotuslantern" or "zhongyuan" => BuildLotusLantern(accent, secondary),
            "chongyang" => BuildChrysanthemum(accent, secondary),
            "dongzhi" => BuildDumpling(accent, secondary),
            "heart" => BuildHeart(accent, secondary),
            "clover" => BuildClover(accent, secondary),
            "jester" => BuildPlayfulMask(accent, secondary),
            "easter" => BuildEasterEgg(accent, secondary),
            "carnation" => BuildBlossom(accent, secondary),
            "tie" => BuildBowTie(accent, secondary),
            "halloween" => BuildPumpkin(accent, secondary),
            "muertos" => launchpadVariant ? BuildChrysanthemum(accent, secondary) : BuildMarigoldSkull(accent, secondary),
            "thanksgiving" or "autumnleaf" => BuildMapleLeaf(accent, secondary),
            "sprout" => BuildSprout(accent, secondary),
            "raindrop" or "dew" => BuildRaindrop(accent, secondary),
            "wheat" => BuildWheat(accent, secondary),
            "summersun" => BuildSunBadge(accent, secondary),
            "summerlotus" => BuildLotusLantern(accent, secondary),
            "snowflake" or "frost" => BuildSnowflake(accent, secondary),
            _ => launchpadVariant ? BuildChristmasTree(accent, secondary) : BuildSantaHat(accent, secondary)
        };
        if (drawing.CanFreeze) drawing.Freeze();
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    internal static byte[] RenderPng(Drawing drawing, int pixelSize = 128)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawDrawing(drawing);
        var rtb = new RenderTargetBitmap(pixelSize, pixelSize, 96, 96, PixelFormats.Pbgra32);
        var scaled = new DrawingVisual();
        using (var dc = scaled.RenderOpen())
            dc.DrawRectangle(new VisualBrush(visual) { Stretch = Stretch.Uniform }, null, new Rect(0, 0, pixelSize, pixelSize));
        rtb.Render(scaled);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    internal static DrawingGroup BuildSantaHat(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));

        var shadowBrush = new RadialGradientBrush(Color.FromArgb(72, 0, 0, 0), Colors.Transparent)
        {
            Center = new Point(.46, .78), GradientOrigin = new Point(.46, .78), RadiusX = .42, RadiusY = .16
        };
        dc.DrawEllipse(shadowBrush, null, new Point(29, 50), 23, 7);

        var capGeometry = Geometry.Parse("M 10,43 C 11,22 23,9 38,10 C 50,11 56,21 55,32 C 51,27 45,25 40,27 C 37,33 38,39 44,43 Z");
        var capHi = Lighten(accent, .22);
        var capDark = Darken(accent, .30);
        var capBrush = new LinearGradientBrush
        {
            StartPoint = new Point(.15, .1), EndPoint = new Point(.85, .9),
            GradientStops = new GradientStopCollection { new(capHi, 0), new(accent, .48), new(capDark, 1) }
        };
        dc.DrawGeometry(capBrush, new Pen(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), .9), capGeometry);

        var sheen = Geometry.Parse("M 15,37 C 17,23 26,14 38,14 C 42,14 45,15 47,17 C 37,16 25,23 20,37 Z");
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(58, 255, 255, 255)), null, sheen);

        var pomBrush = new RadialGradientBrush
        {
            Center = new Point(.38, .35), GradientOrigin = new Point(.35, .32), RadiusX = .58, RadiusY = .58,
            GradientStops = new GradientStopCollection { new(Colors.White, 0), new(Color.FromRgb(242, 246, 252), .68), new(Color.FromRgb(206, 216, 230), 1) }
        };
        dc.DrawEllipse(pomBrush, new Pen(new SolidColorBrush(Color.FromArgb(45, 120, 140, 165)), .8), new Point(54, 34), 7.2, 7.2);

        var brimBrush = new LinearGradientBrush
        {
            StartPoint = new Point(.5, 0), EndPoint = new Point(.5, 1),
            GradientStops = new GradientStopCollection { new(Colors.White, 0), new(Color.FromRgb(245, 248, 252), .58), new(Color.FromRgb(212, 221, 234), 1) }
        };
        var brimGeometry = Geometry.Parse("M 7,44 C 5,39 9,35 15,36 C 19,34 26,34 30,36 C 35,34 41,35 45,38 C 49,41 48,48 42,49 C 35,51 18,51 10,49 C 7,48 6,46 7,44 Z");
        dc.DrawGeometry(brimBrush, new Pen(new SolidColorBrush(Color.FromArgb(55, 130, 145, 168)), .9), brimGeometry);

        var leafBrush = new LinearGradientBrush(Lighten(secondary, .20), Darken(secondary, .28), new Point(0, 0), new Point(1, 1));
        dc.DrawGeometry(leafBrush, null, Geometry.Parse("M 15,39 C 9,34 7,28 11,26 C 15,27 18,32 17,38 Z"));
        dc.DrawGeometry(leafBrush, null, Geometry.Parse("M 17,39 C 20,33 25,30 28,33 C 27,37 22,40 17,39 Z"));
        var goldBrush = new RadialGradientBrush(Color.FromRgb(255, 243, 176), Color.FromRgb(235, 158, 24));
        dc.DrawEllipse(goldBrush, null, new Point(16.8, 39.2), 2.8, 2.8);
        dc.DrawEllipse(new SolidColorBrush(capHi), null, new Point(13.8, 40.6), 2.2, 2.2);
        return group;
    }

    internal static DrawingGroup BuildChristmasTree(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));

        var trunkBrush = new LinearGradientBrush(Color.FromRgb(156, 98, 52), Color.FromRgb(107, 62, 28), new Point(0, 0), new Point(1, 1));
        dc.DrawRoundedRectangle(trunkBrush, null, new Rect(27.5, 48, 9, 9.5), 2.5, 2.5);

        var pineBrush = new LinearGradientBrush
        {
            StartPoint = new Point(.3, 0), EndPoint = new Point(.7, 1),
            GradientStops = new GradientStopCollection { new(Lighten(secondary, .24), 0), new(secondary, .55), new(Darken(secondary, .28), 1) }
        };
        var edgePen = new Pen(new SolidColorBrush(Color.FromArgb(64, 255, 255, 255)), .8);
        dc.DrawGeometry(pineBrush, edgePen, Geometry.Parse("M 32,27 L 52,50 C 42,52 22,52 12,50 Z"));
        dc.DrawGeometry(pineBrush, edgePen, Geometry.Parse("M 32,18 L 48,39 C 39,41 25,41 16,39 Z"));
        dc.DrawGeometry(pineBrush, edgePen, Geometry.Parse("M 32,10 L 44,28 C 37,30 27,30 20,28 Z"));

        var garlandPen = new Pen(new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)), 1.7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, garlandPen, Geometry.Parse("M 22,27 Q 32,32 42,26"));
        dc.DrawGeometry(null, garlandPen, Geometry.Parse("M 18,38 Q 32,44 46,37"));

        var redBall = new RadialGradientBrush(Lighten(accent, .35), Darken(accent, .2));
        var goldBall = new RadialGradientBrush(Color.FromRgb(255, 245, 190), Color.FromRgb(240, 165, 20));
        dc.DrawEllipse(redBall, null, new Point(25, 31), 2.8, 2.8);
        dc.DrawEllipse(goldBall, null, new Point(38, 34), 2.6, 2.6);
        dc.DrawEllipse(redBall, null, new Point(35, 45), 3.0, 3.0);
        dc.DrawEllipse(goldBall, null, new Point(23, 44), 2.6, 2.6);

        var starGlow = new RadialGradientBrush(Color.FromArgb(130, 255, 224, 102), Colors.Transparent);
        dc.DrawEllipse(starGlow, null, new Point(32, 10), 9, 9);
        dc.DrawGeometry(goldBall, new Pen(Brushes.White, .6),
            Geometry.Parse("M 32,3 L 34.4,7.8 L 39.6,8.5 L 35.8,12.1 L 36.7,17.2 L 32,14.7 L 27.3,17.2 L 28.2,12.1 L 24.4,8.5 L 29.6,7.8 Z"));
        return group;
    }

    private static DrawingGroup BuildLantern(Color accent)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var gold = new LinearGradientBrush(Color.FromRgb(255, 232, 140), Color.FromRgb(217, 142, 16), new Point(0, 0), new Point(1, 1));
        var body = new RadialGradientBrush(Lighten(accent, .28), Darken(accent, .28)) { Center = new Point(.4, .4), GradientOrigin = new Point(.38, .35) };
        dc.DrawLine(new Pen(gold, 2.2), new Point(32, 5), new Point(32, 13));
        dc.DrawEllipse(body, new Pen(gold, 1.4), new Point(32, 31), 19, 16);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(115, 255, 218, 120)), 1.1), Geometry.Parse("M 32,15 C 23,21 23,41 32,47 M 32,15 C 41,21 41,41 32,47"));
        dc.DrawRoundedRectangle(gold, null, new Rect(24, 12, 16, 4.2), 2, 2);
        dc.DrawRoundedRectangle(gold, null, new Rect(25, 45.5, 14, 4), 2, 2);
        dc.DrawLine(new Pen(gold, 2.2) { EndLineCap = PenLineCap.Round }, new Point(32, 49.5), new Point(32, 58));
        dc.DrawLine(new Pen(gold, 1.5) { EndLineCap = PenLineCap.Round }, new Point(29, 49.5), new Point(27.5, 56.5));
        dc.DrawLine(new Pen(gold, 1.5) { EndLineCap = PenLineCap.Round }, new Point(35, 49.5), new Point(36.5, 56.5));
        return group;
    }

    private static DrawingGroup BuildFirecracker(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var red = new LinearGradientBrush(Lighten(accent, .22), Darken(accent, .28), new Point(0, 0), new Point(1, 1));
        var gold = new LinearGradientBrush(Color.FromRgb(255, 236, 148), secondary, new Point(0, 0), new Point(1, 1));
        dc.DrawLine(new Pen(gold, 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(32, 9), new Point(32, 53));
        double[] ys = { 18, 28, 38, 48 };
        for (int i = 0; i < ys.Length; i++)
        {
            double y = ys[i];
            dc.PushTransform(new RotateTransform(-22, 23, y));
            dc.DrawRoundedRectangle(red, new Pen(gold, .9), new Rect(13, y - 3.5, 16, 7), 2.5, 2.5);
            dc.Pop();
            dc.PushTransform(new RotateTransform(22, 41, y));
            dc.DrawRoundedRectangle(red, new Pen(gold, .9), new Rect(35, y - 3.5, 16, 7), 2.5, 2.5);
            dc.Pop();
        }
        // Festive golden spark burst at bottom
        var spark = new RadialGradientBrush(Colors.White, Color.FromArgb(0, 255, 200, 60));
        dc.DrawEllipse(spark, null, new Point(32, 55), 8, 8);
        dc.DrawEllipse(gold, null, new Point(32, 9), 3.6, 3.6);
        return group;
    }

    private static DrawingGroup BuildSparkle(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var main = new LinearGradientBrush(Lighten(accent, .32), secondary, new Point(0, 0), new Point(1, 1));
        var gold = new RadialGradientBrush(Colors.White, Color.FromRgb(255, 210, 96));
        dc.DrawGeometry(main, new Pen(Brushes.White, .8), Geometry.Parse("M 28,8 Q 28,28 48,28 Q 28,28 28,48 Q 28,28 8,28 Q 28,28 28,8 Z"));
        dc.DrawGeometry(gold, null, Geometry.Parse("M 48,36 Q 48,46 58,46 Q 48,46 48,56 Q 48,46 38,46 Q 48,46 48,36 Z"));
        dc.DrawEllipse(Brushes.White, null, new Point(16, 15), 2.2, 2.2);
        return group;
    }

    private static DrawingGroup BuildStarRibbon(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var badge = new RadialGradientBrush(Lighten(accent, .22), Darken(accent, .28)) { Center = new Point(.38, .35), GradientOrigin = new Point(.35, .30) };
        var gold = new LinearGradientBrush(Color.FromRgb(255, 240, 155), secondary, new Point(0, 0), new Point(1, 1));
        dc.DrawGeometry(new SolidColorBrush(Darken(accent, .12)), null, Geometry.Parse("M 20,42 L 15,58 L 26,53 L 30,58 L 32,44 Z"));
        dc.DrawGeometry(new SolidColorBrush(Darken(accent, .12)), null, Geometry.Parse("M 44,42 L 49,58 L 38,53 L 34,58 L 32,44 Z"));
        dc.DrawEllipse(badge, new Pen(gold, 2.2), new Point(32, 27), 18, 18);
        dc.DrawGeometry(gold, null, Geometry.Parse("M 32,14 L 35.6,22.2 L 44.5,23.2 L 37.8,29.1 L 39.7,37.8 L 32,33.3 L 24.3,37.8 L 26.2,29.1 L 19.5,23.2 L 28.4,22.2 Z"));
        return group;
    }

    private static DrawingGroup BuildFullMoon(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var halo = new RadialGradientBrush(Color.FromArgb(110, 255, 222, 130), Colors.Transparent);
        dc.DrawEllipse(halo, null, new Point(33, 29), 26, 26);
        var moon = new RadialGradientBrush(Color.FromRgb(255, 246, 198), accent) { Center = new Point(.38, .34), GradientOrigin = new Point(.35, .30) };
        dc.DrawEllipse(moon, new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1), new Point(33, 29), 17, 17);
        var cloud = new LinearGradientBrush(Color.FromArgb(220, 255, 250, 240), Color.FromArgb(190, secondary.R, secondary.G, secondary.B), new Point(0, 0), new Point(1, 1));
        dc.DrawGeometry(cloud, null, Geometry.Parse("M 11,48 C 8,48 7,44 10,42 C 11,38 17,37 21,39 C 24,35 33,35 36,40 C 40,39 45,42 44,46 C 43,49 38,49 34,49 L 13,49 Z"));
        dc.DrawEllipse(Brushes.White, null, new Point(51, 16), 2, 2);
        return group;
    }

    private static DrawingGroup BuildZongzi(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var leaf = new LinearGradientBrush(Lighten(accent, .22), Darken(accent, .26), new Point(.2, 0), new Point(.8, 1));
        var darkLeaf = new LinearGradientBrush(accent, Darken(accent, .38), new Point(0, 0), new Point(1, 1));
        dc.DrawGeometry(leaf, new Pen(new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)), .9), Geometry.Parse("M 32,10 C 37,10 52,37 52,44 C 52,50 43,53 32,53 C 21,53 12,50 12,44 C 12,37 27,10 32,10 Z"));
        dc.DrawGeometry(darkLeaf, null, Geometry.Parse("M 32,11 C 35,24 38,39 39,52 C 46,51 52,48 52,44 C 52,37 37,11 32,11 Z"));
        var ribbon = new Pen(new SolidColorBrush(secondary), 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, ribbon, Geometry.Parse("M 18,35 Q 32,42 46,35"));
        dc.DrawGeometry(null, ribbon, Geometry.Parse("M 23,25 Q 32,31 41,25"));
        return group;
    }

    private static DrawingGroup BuildWillow(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var stem = new Pen(new SolidColorBrush(Darken(accent, .18)), 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, stem, Geometry.Parse("M 16,12 Q 36,18 44,52"));
        var leaf = new LinearGradientBrush(Lighten(secondary, .15), accent, new Point(0, 0), new Point(1, 1));
        dc.DrawGeometry(leaf, null, Geometry.Parse("M 25,18 C 16,22 12,32 16,38 C 22,34 26,26 25,18 Z"));
        dc.DrawGeometry(leaf, null, Geometry.Parse("M 34,26 C 44,24 52,30 50,38 C 42,37 36,32 34,26 Z"));
        dc.DrawGeometry(leaf, null, Geometry.Parse("M 37,37 C 27,40 23,48 27,54 C 33,50 37,44 37,37 Z"));
        var drop = new RadialGradientBrush(Colors.White, Color.FromRgb(95, 195, 240));
        dc.DrawGeometry(drop, null, Geometry.Parse("M 49,12 C 49,12 54,19 54,22 A 5,5 0 1 1 44,22 C 44,19 49,12 49,12 Z"));
        return group;
    }

    private static DrawingGroup BuildSunBadge(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var rayPen = new Pen(new SolidColorBrush(secondary), 3.0) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        for (int i = 0; i < 8; i++)
        {
            double ang = i * Math.PI / 4.0;
            dc.DrawLine(rayPen, new Point(32 + Math.Cos(ang) * 18, 32 + Math.Sin(ang) * 18), new Point(32 + Math.Cos(ang) * 25, 32 + Math.Sin(ang) * 25));
        }
        var sun = new RadialGradientBrush(Color.FromRgb(255, 245, 190), accent) { Center = new Point(.38, .34), GradientOrigin = new Point(.35, .30) };
        dc.DrawEllipse(sun, new Pen(new SolidColorBrush(Color.FromArgb(100, 255, 255, 255)), 1), new Point(32, 32), 14, 14);
        return group;
    }

    private static DrawingGroup BuildPorridgeBowl(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var steam = new Pen(new SolidColorBrush(Color.FromArgb(150, 255, 240, 220)), 2.0) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, steam, Geometry.Parse("M 24,22 Q 21,16 25,11"));
        dc.DrawGeometry(null, steam, Geometry.Parse("M 33,20 Q 30,14 34,9"));
        dc.DrawGeometry(null, steam, Geometry.Parse("M 42,22 Q 39,16 43,11"));
        var bowl = new LinearGradientBrush(Lighten(accent, .18), Darken(accent, .30), new Point(0, 0), new Point(1, 1));
        dc.DrawGeometry(bowl, new Pen(new SolidColorBrush(secondary), 1.3), Geometry.Parse("M 10,30 L 54,30 C 53,46 44,54 32,54 C 20,54 11,46 10,30 Z"));
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(245, 228, 195)), null, new Point(32, 30), 21, 5.5);
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(205, 55, 55)), null, new Point(26, 29.5), 3, 2.2);
        dc.DrawEllipse(new SolidColorBrush(secondary), null, new Point(37, 30.5), 2.8, 2);
        return group;
    }

    private static DrawingGroup BuildAuspiciousCloud(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var cloud = new LinearGradientBrush(Lighten(accent, .28), Darken(accent, .18), new Point(0, 0), new Point(1, 1));
        dc.DrawGeometry(cloud, new Pen(new SolidColorBrush(secondary), 1.5),
            Geometry.Parse("M 14,44 C 8,44 7,35 13,33 C 14,24 24,20 31,25 C 36,18 48,21 49,30 C 56,31 57,41 50,44 Z"));
        var pearl = new RadialGradientBrush(Colors.White, secondary);
        dc.DrawEllipse(pearl, null, new Point(32, 16), 5.5, 5.5);
        return group;
    }

    private static DrawingGroup BuildBlossom(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var petal = new RadialGradientBrush(Lighten(accent, .38), accent) { Center = new Point(.5, .3), GradientOrigin = new Point(.5, .3) };
        var edge = new Pen(new SolidColorBrush(Color.FromArgb(85, 255, 255, 255)), .8);
        for (int i = 0; i < 5; i++)
        {
            dc.PushTransform(new RotateTransform(i * 72, 32, 32));
            dc.DrawGeometry(petal, edge, Geometry.Parse("M 32,32 C 23,22 25,10 32,10 C 39,10 41,22 32,32 Z"));
            dc.Pop();
        }
        var center = new RadialGradientBrush(Color.FromRgb(255, 245, 180), secondary);
        dc.DrawEllipse(center, null, new Point(32, 32), 6, 6);
        return group;
    }

    private static DrawingGroup BuildTwinStars(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var arc = new Pen(new LinearGradientBrush(accent, secondary, new Point(0, 1), new Point(1, 0)), 3.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, arc, Geometry.Parse("M 10,46 Q 32,20 54,40"));
        var star1 = new RadialGradientBrush(Colors.White, accent);
        var star2 = new RadialGradientBrush(Colors.White, secondary);
        dc.DrawGeometry(star1, null, Geometry.Parse("M 22,12 Q 22,22 32,22 Q 22,22 22,32 Q 22,22 12,22 Q 22,22 22,12 Z"));
        dc.DrawGeometry(star2, null, Geometry.Parse("M 44,18 Q 44,27 53,27 Q 44,27 44,36 Q 44,27 35,27 Q 44,27 44,18 Z"));
        return group;
    }

    private static DrawingGroup BuildLotusLantern(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var glow = new RadialGradientBrush(Color.FromArgb(145, 255, 224, 150), Colors.Transparent);
        dc.DrawEllipse(glow, null, new Point(32, 32), 20, 16);
        var petal = new LinearGradientBrush(Lighten(accent, .32), accent, new Point(0, 0), new Point(0, 1));
        dc.DrawGeometry(petal, null, Geometry.Parse("M 32,46 C 14,44 10,30 16,24 C 24,28 28,36 32,46 Z"));
        dc.DrawGeometry(petal, null, Geometry.Parse("M 32,46 C 50,44 54,30 48,24 C 40,28 36,36 32,46 Z"));
        dc.DrawGeometry(new LinearGradientBrush(Colors.White, Lighten(accent, .15), new Point(0, 0), new Point(0, 1)), null, Geometry.Parse("M 32,46 C 22,36 24,20 32,14 C 40,20 42,36 32,46 Z"));
        dc.DrawEllipse(new RadialGradientBrush(Colors.White, secondary), null, new Point(32, 34), 4.5, 4.5);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(120, 160, 210, 255)), 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Geometry.Parse("M 14,50 Q 32,55 50,50"));
        return group;
    }

    private static DrawingGroup BuildChrysanthemum(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var outer = new LinearGradientBrush(Lighten(accent, .28), secondary, new Point(0, 0), new Point(1, 1));
        for (int i = 0; i < 12; i++)
        {
            dc.PushTransform(new RotateTransform(i * 30, 32, 32));
            dc.DrawGeometry(outer, null, Geometry.Parse("M 32,32 C 28,22 29,11 32,10 C 35,11 36,22 32,32 Z"));
            dc.Pop();
        }
        dc.DrawEllipse(new RadialGradientBrush(Color.FromRgb(255, 248, 200), Darken(accent, .15)), null, new Point(32, 32), 7, 7);
        return group;
    }

    private static DrawingGroup BuildDumpling(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var steam = new Pen(new SolidColorBrush(Color.FromArgb(150, 230, 242, 255)), 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, steam, Geometry.Parse("M 26,22 Q 24,15 28,11"));
        dc.DrawGeometry(null, steam, Geometry.Parse("M 38,22 Q 36,15 40,11"));
        var dough = new LinearGradientBrush(Colors.White, Color.FromRgb(226, 232, 242), new Point(.5, 0), new Point(.5, 1));
        dc.DrawGeometry(dough, new Pen(new SolidColorBrush(accent), 1.4), Geometry.Parse("M 10,41 C 10,27 21,23 32,23 C 43,23 54,27 54,41 C 54,48 44,50 32,50 C 20,50 10,48 10,41 Z"));
        var pleat = new Pen(new SolidColorBrush(Color.FromArgb(110, accent.R, accent.G, accent.B)), 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawLine(pleat, new Point(22, 26), new Point(25, 33));
        dc.DrawLine(pleat, new Point(32, 24), new Point(32, 32));
        dc.DrawLine(pleat, new Point(42, 26), new Point(39, 33));
        dc.DrawEllipse(new SolidColorBrush(secondary), null, new Point(48, 16), 3, 3);
        return group;
    }

    private static DrawingGroup BuildHeart(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var heart = new LinearGradientBrush(Lighten(accent, .26), Darken(accent, .22), new Point(.2, .1), new Point(.8, .9));
        dc.DrawGeometry(heart, new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1),
            Geometry.Parse("M 32,53 C 14,41 8,30 10,20 C 12,12 22,10 29,16 L 32,19 L 35,16 C 42,10 52,12 54,20 C 56,30 50,41 32,53 Z"));
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), null, new Point(21, 21), 5, 3.2);
        return group;
    }

    private static DrawingGroup BuildClover(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var stem = new Pen(new SolidColorBrush(Darken(accent, .22)), 2.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, stem, Geometry.Parse("M 32,34 Q 30,48 22,56"));
        var leaf = new RadialGradientBrush(Lighten(accent, .30), Darken(accent, .20));
        for (int i = 0; i < 4; i++)
        {
            dc.PushTransform(new RotateTransform(i * 90 + 45, 32, 30));
            dc.DrawEllipse(leaf, new Pen(new SolidColorBrush(Color.FromArgb(75, 255, 255, 255)), .8), new Point(32, 18), 8.5, 11);
            dc.Pop();
        }
        dc.DrawEllipse(new SolidColorBrush(secondary), null, new Point(32, 30), 3.2, 3.2);
        return group;
    }

    private static DrawingGroup BuildPlayfulMask(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var face = new LinearGradientBrush(Lighten(accent, .24), Darken(accent, .20), new Point(0, 0), new Point(1, 1));
        dc.DrawEllipse(face, new Pen(new SolidColorBrush(secondary), 1.6), new Point(32, 32), 20, 20);
        dc.DrawEllipse(Brushes.White, null, new Point(25, 27), 3.2, 3.2);
        dc.DrawGeometry(null, new Pen(Brushes.White, 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Geometry.Parse("M 36,27 Q 40,23 44,27"));
        dc.DrawGeometry(null, new Pen(Brushes.White, 2.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Geometry.Parse("M 22,38 Q 32,47 42,38"));
        dc.DrawEllipse(new SolidColorBrush(secondary), null, new Point(49, 14), 3.2, 3.2);
        return group;
    }

    private static DrawingGroup BuildEasterEgg(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var egg = new LinearGradientBrush(Lighten(accent, .28), accent, new Point(.2, 0), new Point(.8, 1));
        var shape = Geometry.Parse("M 32,9 C 44,9 51,26 51,39 C 51,50 43,56 32,56 C 21,56 13,50 13,39 C 13,26 20,9 32,9 Z");
        dc.DrawGeometry(egg, new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1), shape);
        var zig = new Pen(new SolidColorBrush(secondary), 3.0) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, zig, Geometry.Parse("M 15,35 L 22,29 L 28,36 L 34,29 L 40,36 L 49,33"));
        dc.DrawEllipse(Brushes.White, null, new Point(25, 21), 2.5, 2.5);
        dc.DrawEllipse(Brushes.White, null, new Point(39, 21), 2.5, 2.5);
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(255, 232, 128)), null, new Point(32, 46), 3.2, 3.2);
        return group;
    }

    private static DrawingGroup BuildBowTie(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var bow = new LinearGradientBrush(Lighten(accent, .22), Darken(accent, .24), new Point(0, 0), new Point(1, 1));
        dc.DrawGeometry(bow, new Pen(new SolidColorBrush(secondary), 1.2), Geometry.Parse("M 10,18 L 30,29 L 30,35 L 10,46 C 8,40 8,24 10,18 Z"));
        dc.DrawGeometry(bow, new Pen(new SolidColorBrush(secondary), 1.2), Geometry.Parse("M 54,18 L 34,29 L 34,35 L 54,46 C 56,40 56,24 54,18 Z"));
        dc.DrawRoundedRectangle(new SolidColorBrush(secondary), null, new Rect(27.5, 25.5, 9, 13), 4, 4);
        return group;
    }

    private static DrawingGroup BuildPumpkin(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(70, 135, 65)), null, Geometry.Parse("M 30,19 C 30,12 34,9 38,11 C 36,14 35,17 35,20 Z"));
        var body = new LinearGradientBrush(Lighten(accent, .22), Darken(accent, .26), new Point(.2, 0), new Point(.8, 1));
        dc.DrawEllipse(body, new Pen(new SolidColorBrush(Darken(accent, .32)), 1.1), new Point(22, 37), 13, 16);
        dc.DrawEllipse(body, new Pen(new SolidColorBrush(Darken(accent, .32)), 1.1), new Point(42, 37), 13, 16);
        dc.DrawEllipse(body, new Pen(new SolidColorBrush(Darken(accent, .32)), 1.1), new Point(32, 37), 12, 17);
        var glow = new SolidColorBrush(Color.FromRgb(255, 236, 130));
        dc.DrawGeometry(glow, null, Geometry.Parse("M 21,34 L 28,31 L 26,37 Z"));
        dc.DrawGeometry(glow, null, Geometry.Parse("M 43,34 L 36,31 L 38,37 Z"));
        dc.DrawGeometry(glow, null, Geometry.Parse("M 22,43 Q 32,49 42,43 Q 37,45 32,45 Q 27,45 22,43 Z"));
        return group;
    }

    private static DrawingGroup BuildMarigoldSkull(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        // Vibrant marigold halo behind sleek decorative skull
        var petal = new SolidColorBrush(accent);
        for (int i = 0; i < 10; i++)
        {
            dc.PushTransform(new RotateTransform(i * 36, 32, 32));
            dc.DrawEllipse(petal, null, new Point(32, 12), 5.5, 8);
            dc.Pop();
        }
        var skull = new LinearGradientBrush(Colors.White, Color.FromRgb(240, 234, 245), new Point(0, 0), new Point(0, 1));
        dc.DrawGeometry(skull, new Pen(new SolidColorBrush(secondary), 1.4),
            Geometry.Parse("M 18,30 C 18,20 24,16 32,16 C 40,16 46,20 46,30 C 46,36 42,39 40,42 L 40,47 C 40,49 38,50 35,50 L 29,50 C 26,50 24,49 24,47 L 24,42 C 22,39 18,36 18,30 Z"));
        dc.DrawEllipse(new SolidColorBrush(secondary), null, new Point(26, 31), 4, 4);
        dc.DrawEllipse(new SolidColorBrush(secondary), null, new Point(38, 31), 4, 4);
        dc.DrawEllipse(new SolidColorBrush(accent), null, new Point(26, 31), 1.8, 1.8);
        dc.DrawEllipse(new SolidColorBrush(accent), null, new Point(38, 31), 1.8, 1.8);
        dc.DrawEllipse(new SolidColorBrush(accent), null, new Point(32, 22), 2.5, 2.5);
        return group;
    }

    private static DrawingGroup BuildMapleLeaf(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var leaf = new LinearGradientBrush(Lighten(accent, .24), secondary, new Point(0, 0), new Point(1, 1));
        dc.DrawGeometry(leaf, new Pen(new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)), .9),
            Geometry.Parse("M 32,8 L 36,21 L 47,16 L 43,27 L 54,31 L 44,39 L 47,46 L 35,43 L 34,54 L 30,54 L 29,43 L 17,46 L 20,39 L 10,31 L 21,27 L 17,16 L 28,21 Z"));
        return group;
    }

    private static DrawingGroup BuildSprout(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var stem = new Pen(new SolidColorBrush(Darken(accent, .18)), 3.0) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, stem, Geometry.Parse("M 32,54 Q 32,36 32,26"));
        var leafL = new LinearGradientBrush(secondary, accent, new Point(0, 0), new Point(1, 1));
        dc.DrawGeometry(leafL, null, Geometry.Parse("M 32,32 C 16,32 10,20 14,13 C 24,13 32,21 32,32 Z"));
        dc.DrawGeometry(leafL, null, Geometry.Parse("M 32,29 C 46,29 52,18 49,12 C 40,12 32,19 32,29 Z"));
        return group;
    }

    private static DrawingGroup BuildRaindrop(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var drop = new RadialGradientBrush(Lighten(secondary, .35), accent) { Center = new Point(.36, .34), GradientOrigin = new Point(.34, .30) };
        dc.DrawGeometry(drop, new Pen(new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), 1),
            Geometry.Parse("M 32,9 C 32,9 49,29 49,40 A 17,17 0 1 1 15,40 C 15,29 32,9 32,9 Z"));
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(145, 255, 255, 255)), null, new Point(25, 36), 3.6, 5.5);
        return group;
    }

    private static DrawingGroup BuildWheat(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var stalk = new Pen(new SolidColorBrush(Darken(accent, .2)), 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, stalk, Geometry.Parse("M 22,55 Q 34,36 42,12"));
        var grain = new LinearGradientBrush(Color.FromRgb(255, 238, 150), accent, new Point(0, 0), new Point(1, 1));
        for (int i = 0; i < 4; i++)
        {
            double x = 28 + i * 3.5, y = 42 - i * 7.5;
            dc.PushTransform(new RotateTransform(-32, x, y));
            dc.DrawEllipse(grain, null, new Point(x - 5, y), 6, 3);
            dc.Pop();
            dc.PushTransform(new RotateTransform(28, x, y));
            dc.DrawEllipse(grain, null, new Point(x + 5, y - 2), 6, 3);
            dc.Pop();
        }
        return group;
    }

    private static DrawingGroup BuildSnowflake(Color accent, Color secondary)
    {
        var group = new DrawingGroup();
        using var dc = group.Open();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 64, 64));
        var pen = new Pen(new LinearGradientBrush(Colors.White, accent, new Point(0, 0), new Point(1, 1)), 2.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var branchPen = new Pen(new SolidColorBrush(Lighten(secondary, .25)), 2.0) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        for (int i = 0; i < 6; i++)
        {
            dc.PushTransform(new RotateTransform(i * 60, 32, 32));
            dc.DrawLine(pen, new Point(32, 32), new Point(32, 10));
            dc.DrawLine(branchPen, new Point(32, 19), new Point(26, 14));
            dc.DrawLine(branchPen, new Point(32, 19), new Point(38, 14));
            dc.Pop();
        }
        dc.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(accent), 1.2), new Point(32, 32), 4.2, 4.2);
        return group;
    }

    private static Color Lighten(Color c, double amount) => Color.FromRgb(
        (byte)Math.Clamp(Math.Round(c.R + (255 - c.R) * amount), 0, 255),
        (byte)Math.Clamp(Math.Round(c.G + (255 - c.G) * amount), 0, 255),
        (byte)Math.Clamp(Math.Round(c.B + (255 - c.B) * amount), 0, 255));

    private static Color Darken(Color c, double amount) => Color.FromRgb(
        (byte)Math.Clamp(Math.Round(c.R * (1 - amount)), 0, 255),
        (byte)Math.Clamp(Math.Round(c.G * (1 - amount)), 0, 255),
        (byte)Math.Clamp(Math.Round(c.B * (1 - amount)), 0, 255));
}
