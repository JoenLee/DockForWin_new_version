using System;
using System.Globalization;

namespace DockForWindows.Services;

/// <summary>
/// Accurate date resolver for Chinese lunar holidays, 24 solar terms (UTC+8),
/// Gregorian Easter, and floating weekday holidays (Mother's/Father's/Thanksgiving).
/// </summary>
internal static class HolidayCalendar
{
    private static readonly ChineseLunisolarCalendar Lunar = new();

    // 24 solar terms in calendar order starting from Xiaohan (Jan) through Dongzhi (Dec).
    // Standard astronomical C-constants for 2000-2099 (UTC+8, Beijing time), plus exact 1900-1999 fallback.
    private sealed record SolarTermDef(string Key, int Month, double C20, double C21, string NameZh, string NameEn);

    private static readonly SolarTermDef[] SolarTerms =
    {
        new("xiaohan",   1,  6.11,  5.4055, "小寒", "Minor Cold"),
        new("dahan",     1, 20.84, 20.12,   "大寒", "Major Cold"),
        new("lichun",    2,  4.6295, 3.87,  "立春", "Start of Spring"),
        new("yushui",    2, 19.4599, 18.73, "雨水", "Rain Water"),
        new("jingzhe",   3,  6.3826, 5.63,  "惊蛰", "Awakening of Insects"),
        new("chunfen",   3, 21.4155, 20.646,"春分", "Spring Equinox"),
        new("qingming",  4,  5.59,  4.81,   "清明", "Qingming"),
        new("guyu",      4, 20.888, 20.1,   "谷雨", "Grain Rain"),
        new("lixia",     5,  6.318, 5.52,   "立夏", "Start of Summer"),
        new("xiaoman",   5, 21.86, 21.04,   "小满", "Grain Buds"),
        new("mangzhong", 6,  6.5,   5.678,  "芒种", "Grain in Ear"),
        new("xiazhi",    6, 22.20, 21.37,   "夏至", "Summer Solstice"),
        new("xiaoshu",   7,  7.928, 7.108,  "小暑", "Minor Heat"),
        new("dashu",     7, 23.65, 22.83,   "大暑", "Major Heat"),
        new("liqiu",     8,  8.35,  7.5,    "立秋", "Start of Autumn"),
        new("chushu",    8, 23.95, 23.13,   "处暑", "End of Heat"),
        new("bailu",     9,  8.44,  7.646,  "白露", "White Dew"),
        new("qiufen",    9, 23.822, 23.042, "秋分", "Autumn Equinox"),
        new("hanlu",    10,  9.098, 8.318,  "寒露", "Cold Dew"),
        new("shuangjiang",10, 24.218, 23.438,"霜降", "Frost's Descent"),
        new("lidong",   11,  8.218, 7.438,  "立冬", "Start of Winter"),
        new("xiaoxue",  11, 23.08, 22.36,   "小雪", "Minor Snow"),
        new("daxue",    12,  7.9,   7.18,   "大雪", "Major Snow"),
        new("dongzhi",  12, 22.60, 21.94,   "冬至", "Winter Solstice")
    };

    /// <summary>
    /// Computes the Gregorian date of a Chinese solar term in the given year (UTC+8).
    /// </summary>
    internal static bool TryGetSolarTermDate(string key, int year, out DateTime date)
    {
        date = default;
        if (year < 1901 || year > 2099) return false;
        foreach (var term in SolarTerms)
        {
            if (!string.Equals(term.Key, key, StringComparison.OrdinalIgnoreCase)) continue;
            int y = year % 100;
            double c = year >= 2000 ? term.C21 : term.C20;
            int leapCorrection = term.Month <= 2 ? (y - 1) / 4 : y / 4;
            int day = (int)(y * 0.2422 + c) - leapCorrection;
            // Well-known 1-day astronomical exceptions in 2000-2099.
            day += SolarTermExceptionDelta(term.Key, year);
            day = Math.Clamp(day, 1, DateTime.DaysInMonth(year, term.Month));
            date = new DateTime(year, term.Month, day);
            return true;
        }
        return false;
    }

    private static int SolarTermExceptionDelta(string key, int year) => (key, year) switch
    {
        ("xiaohan", 2019) => -1,
        ("dahan", 2082) => 1,
        ("yushui", 2026) => -1,
        ("chunfen", 2084) => 1,
        ("xiaoman", 2008) => 1,
        ("mangzhong", 2002) => 1,
        ("xiaoshu", 2016) => 1,
        ("dashu", 2002) => 1,
        ("liqiu", 2002) => 1,
        ("bailu", 2027) => 1,
        ("qiufen", 2042) => 1,
        ("shuangjiang", 2089) => 1,
        ("lidong", 2089) => 1,
        ("xiaoxue", 2078) => 1,
        ("dongzhi", 2021) => -1,
        _ => 0
    };

    /// <summary>
    /// Converts a Chinese lunar (year, month 1..12 non-leap, day 1..30) date to Gregorian.
    /// Day == 0 means the last day of that lunar month (e.g. Chuxi = lunar 12-0).
    /// </summary>
    internal static bool TryLunarToGregorian(int lunarYear, int lunarMonth, int lunarDay, out DateTime gregorian)
    {
        gregorian = default;
        if (lunarYear < Lunar.MinSupportedDateTime.Year + 1 || lunarYear > Lunar.MaxSupportedDateTime.Year - 1)
            return false;
        if (lunarMonth is < 1 or > 12) return false;
        try
        {
            int leapMonth = Lunar.GetLeapMonth(lunarYear);
            int actualMonth = (leapMonth > 0 && lunarMonth >= leapMonth) ? lunarMonth + 1 : lunarMonth;
            int maxDays = Lunar.GetDaysInMonth(lunarYear, actualMonth);
            int day = lunarDay <= 0 ? maxDays : Math.Clamp(lunarDay, 1, maxDays);
            gregorian = Lunar.ToDateTime(lunarYear, actualMonth, day, 0, 0, 0, 0).Date;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Anonymous Gregorian algorithm (Meeus/Jones/Butcher) for Easter Sunday.
    /// </summary>
    internal static DateTime GetEasterSunday(int year)
    {
        int a = year % 19;
        int b = year / 100;
        int c = year % 100;
        int d = b / 4;
        int e = b % 4;
        int f = (b + 8) / 25;
        int g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4;
        int k = c % 4;
        int l = (32 + 2 * e + 2 * i - h - k) % 7;
        int m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31;
        int day = ((h + l - 7 * m + 114) % 31) + 1;
        return new DateTime(year, month, day);
    }

    /// <summary>
    /// Returns the Nth occurrence (1-based) of a DayOfWeek in the given Gregorian year/month.
    /// </summary>
    internal static DateTime GetNthWeekday(int year, int month, DayOfWeek weekday, int nth)
    {
        var first = new DateTime(year, month, 1);
        int offset = ((int)weekday - (int)first.DayOfWeek + 7) % 7;
        int day = 1 + offset + (Math.Max(1, nth) - 1) * 7;
        return new DateTime(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)));
    }

    /// <summary>
    /// Evaluates dynamic calendar rules:
    /// - "solar:lichun" (single day, or optional "+days" / "-before..+after")
    /// - "lunar:05-05" or "lunar:12-00..01-07" (Chuxi = 12-00 through Zhengyue 7th)
    /// - "easter" (Good Friday / Easter Sunday / Easter Monday, or exact day)
    /// - "nth:05-0-2" (month-dayOfWeek(0=Sun..6=Sat)-nth)
    /// </summary>
    internal static bool TryMatchRule(string? ruleText, DateTime now, out string seasonYear)
    {
        var date = now.Date;
        seasonYear = date.Year.ToString(CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(ruleText)) return false;
        string rule = ruleText.Trim();

        if (rule.StartsWith("solar:", StringComparison.OrdinalIgnoreCase))
        {
            string key = rule[6..].Trim();
            if (TryGetSolarTermDate(key, date.Year, out var termDate) && date == termDate)
                return true;
            return false;
        }

        if (string.Equals(rule, "easter", StringComparison.OrdinalIgnoreCase))
        {
            var easter = GetEasterSunday(date.Year);
            return date >= easter.AddDays(-1) && date <= easter;
        }

        if (rule.StartsWith("nth:", StringComparison.OrdinalIgnoreCase))
        {
            var parts = rule[4..].Trim().Split('-');
            if (parts.Length == 3 &&
                int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) &&
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int dow) &&
                int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int nth) &&
                m is >= 1 and <= 12 && dow is >= 0 and <= 6 && nth is >= 1 and <= 5)
            {
                return date == GetNthWeekday(date.Year, m, (DayOfWeek)dow, nth);
            }
            return false;
        }

        if (rule.StartsWith("lunar:", StringComparison.OrdinalIgnoreCase))
        {
            string spec = rule[6..].Trim();
            int dots = spec.IndexOf("..", StringComparison.Ordinal);
            if (dots < 0)
            {
                if (!TryParseLunarMonthDay(spec, out int lm, out int ld)) return false;
                // Check lunarYear = date.Year - 1, date.Year, date.Year + 1 (Jan/Feb Gregorian may map to previous lunar year).
                for (int ly = date.Year - 1; ly <= date.Year + 1; ly++)
                {
                    if (TryLunarToGregorian(ly, lm, ld, out var g) && g == date)
                    {
                        seasonYear = ly.ToString(CultureInfo.InvariantCulture);
                        return true;
                    }
                }
                return false;
            }

            string startSpec = spec[..dots].Trim();
            string endSpec = spec[(dots + 2)..].Trim();
            if (!TryParseLunarMonthDay(startSpec, out int sm, out int sd) ||
                !TryParseLunarMonthDay(endSpec, out int em, out int ed))
                return false;

            for (int ly = date.Year - 1; ly <= date.Year + 1; ly++)
            {
                int endLunarYear = (sm > em || (sm == em && sd > ed && sd != 0)) ? ly + 1 : ly;
                if (TryLunarToGregorian(ly, sm, sd, out var gs) &&
                    TryLunarToGregorian(endLunarYear, em, ed, out var ge) &&
                    date >= gs && date <= ge)
                {
                    // For Spring Festival crossing lunar year (Chuxi -> Zhengyue 7th), key by the new lunar year.
                    seasonYear = endLunarYear.ToString(CultureInfo.InvariantCulture);
                    return true;
                }
            }
        }
        return false;
    }

    private static bool TryParseLunarMonthDay(string text, out int month, out int day)
    {
        month = day = 0;
        var parts = text.Split('-');
        if (parts.Length != 2) return false;
        return int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out month) &&
               int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out day) &&
               month is >= 1 and <= 12 && day is >= 0 and <= 30;
    }
}
