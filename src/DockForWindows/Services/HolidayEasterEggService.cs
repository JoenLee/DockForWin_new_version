using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DockForWindows.Models;
using DockForWindows.Views;

namespace DockForWindows.Services;

public sealed class HolidayManifest
{
    [JsonPropertyName("version")] public long Version { get; set; }
    [JsonPropertyName("events")] public List<HolidayEventConfig> Events { get; set; } = new();
}

public sealed class HolidayEventConfig
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("start")] public string Start { get; set; } = "";
    [JsonPropertyName("end")] public string End { get; set; } = "";
    [JsonPropertyName("rule")] public string Rule { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("dateHintZh")] public string DateHintZh { get; set; } = "";
    [JsonPropertyName("dateHintEn")] public string DateHintEn { get; set; } = "";
    [JsonPropertyName("priority")] public int Priority { get; set; } = 2;
    [JsonPropertyName("preset")] public string Preset { get; set; } = "christmas";
    [JsonPropertyName("dockIcon")] public string DockIcon { get; set; } = "";
    [JsonPropertyName("launchpadIcon")] public string LaunchpadIcon { get; set; } = "";
    [JsonPropertyName("accent")] public string Accent { get; set; } = "#E84A5F";
    [JsonPropertyName("secondaryAccent")] public string SecondaryAccent { get; set; } = "#2E9E6B";
    [JsonPropertyName("dockPlacement")] public string DockPlacement { get; set; } = "top-left";
    [JsonPropertyName("dockSize")] public double DockSize { get; set; } = 32;
    [JsonPropertyName("autoPopupOnce")] public bool AutoPopupOnce { get; set; } = true;
    [JsonPropertyName("titleZh")] public string TitleZh { get; set; } = "";
    [JsonPropertyName("titleEn")] public string TitleEn { get; set; } = "";
    [JsonPropertyName("messageZh")] public string MessageZh { get; set; } = "";
    [JsonPropertyName("messageEn")] public string MessageEn { get; set; } = "";
    [JsonPropertyName("launchpadBadgeZh")] public string LaunchpadBadgeZh { get; set; } = "";
    [JsonPropertyName("launchpadBadgeEn")] public string LaunchpadBadgeEn { get; set; } = "";
}

internal sealed class ActiveHolidayEasterEgg
{
    public required HolidayEventConfig Config { get; init; }
    public required string SeasonKey { get; init; }
    public required ImageSource DockImage { get; init; }
    public required ImageSource LaunchpadImage { get; init; }
    public required Color AccentColor { get; init; }
    public required Color SecondaryColor { get; init; }
    public double DockSize => double.IsFinite(Config.DockSize) ? Math.Clamp(Config.DockSize, 20, 48) : 32;
    public bool PlaceTopRight => string.Equals(Config.DockPlacement, "top-right", StringComparison.OrdinalIgnoreCase);
    public string Title => Pick(Config.TitleZh, Config.TitleEn, "节日快乐", "Happy Holidays");
    public string Message => Pick(Config.MessageZh, Config.MessageEn, "", "");
    public string LaunchpadBadge => Pick(Config.LaunchpadBadgeZh, Config.LaunchpadBadgeEn, Title, Title);

    private static string Pick(string zh, string en, string fallbackZh, string fallbackEn)
    {
        if (UiText.IsEnglish)
            return !string.IsNullOrWhiteSpace(en) ? en.Trim() : !string.IsNullOrWhiteSpace(zh) ? zh.Trim() : fallbackEn;
        return !string.IsNullOrWhiteSpace(zh) ? zh.Trim() : !string.IsNullOrWhiteSpace(en) ? en.Trim() : fallbackZh;
    }
}

internal sealed class HolidayEasterEggService : IDisposable
{
    private const int MaxManifestBytes = 256 * 1024;
    private const int MaxImageBytes = 2 * 1024 * 1024;

    // Checked in order: fixed GitHub Release tag "easter-eggs" (no git commit needed, just upload files on GitHub web)
    // followed by "easter-eggs" branch and "master" branch with mainland-friendly CDN/mirror fallbacks.
    internal static readonly string[] DefaultRemoteManifestUrls =
    {
        "https://ghfast.top/https://github.com/JoenLee/DockForWin/releases/download/easter-eggs/manifest.json",
        "https://github.com/JoenLee/DockForWin/releases/download/easter-eggs/manifest.json",
        "https://fastly.jsdelivr.net/gh/JoenLee/DockForWin@easter-eggs/easter-eggs/manifest.json",
        "https://cdn.jsdelivr.net/gh/JoenLee/DockForWin@easter-eggs/easter-eggs/manifest.json",
        "https://raw.githubusercontent.com/JoenLee/DockForWin/easter-eggs/easter-eggs/manifest.json",
        "https://fastly.jsdelivr.net/gh/JoenLee/DockForWin@master/easter-eggs/manifest.json",
        "https://cdn.jsdelivr.net/gh/JoenLee/DockForWin@master/easter-eggs/manifest.json",
        "https://raw.githubusercontent.com/JoenLee/DockForWin/master/easter-eggs/manifest.json"
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true
    };

    private static readonly HttpClient Http = CreateHttpClient();
    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DockForWin-HolidayEngine/1.1");
        return client;
    }

    private sealed class PersistedState
    {
        public string RemoteBaseUrl { get; set; } = "";
        public HashSet<string> SeenPopupIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> DismissedIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly string _holidayDir;
    private readonly string _assetsDir;
    private readonly string _localOverridePath;
    private readonly string _cachedManifestPath;
    private readonly string _statePath;
    private readonly Func<DateTime> _clock;
    private readonly Action<string, Exception?>? _log;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _gate = new();
    private PersistedState _state = new();
    private HolidayManifest _manifest = CreateBuiltInManifest();
    private string? _manifestDirectory;
    private string? _manifestBaseUrl;
    private string? _previewHolidayId;
    private bool _enabled = true;
    private bool _disposed;

    public ActiveHolidayEasterEgg? Current { get; private set; }
    public string? PreviewHolidayId => _previewHolidayId;
    public event Action? Changed;

    public IReadOnlyList<HolidayEventConfig> GetAllEvents() => _manifest.Events.Where(e => e is not null && !string.IsNullOrWhiteSpace(e.Id)).ToList();

    public Task SetPreviewHolidayAsync(string? holidayId)
    {
        string? normalized = string.IsNullOrWhiteSpace(holidayId) ? null : holidayId.Trim();
        if (string.Equals(_previewHolidayId, normalized, StringComparison.OrdinalIgnoreCase))
            return Task.CompletedTask;
        _previewHolidayId = normalized;
        return RefreshEvaluationAsync();
    }

    public HolidayEasterEggService(string dataDirectory, Func<DateTime>? clock = null, Action<string, Exception?>? log = null)
    {
        _holidayDir = Path.Combine(dataDirectory, "holiday");
        _assetsDir = Path.Combine(_holidayDir, "assets");
        _localOverridePath = Path.Combine(_holidayDir, "local-manifest.json");
        _cachedManifestPath = Path.Combine(_holidayDir, "cached-manifest.json");
        _statePath = Path.Combine(_holidayDir, "state.json");
        _clock = clock ?? (() => DateTime.Now);
        _log = log;
        try { Directory.CreateDirectory(_assetsDir); } catch { }
        LoadState();
        LoadBestLocalManifest();
    }

    private static HolidayEventConfig Ev(
        string id, string category, int priority, string preset,
        string accent, string secondary,
        string titleZh, string titleEn,
        string messageZh, string messageEn,
        string badgeZh, string badgeEn,
        string dateHintZh, string dateHintEn,
        string start = "", string end = "", string rule = "",
        string dockIcon = "", string launchpadIcon = "") => new()
    {
        Id = id,
        Enabled = true,
        Category = category,
        Priority = priority,
        Start = start,
        End = end,
        Rule = rule,
        Preset = preset,
        DockIcon = dockIcon,
        LaunchpadIcon = launchpadIcon,
        Accent = accent,
        SecondaryAccent = secondary,
        DockPlacement = "top-left",
        DockSize = 32,
        AutoPopupOnce = priority >= 2,
        TitleZh = titleZh,
        TitleEn = titleEn,
        MessageZh = messageZh,
        MessageEn = messageEn,
        LaunchpadBadgeZh = badgeZh,
        LaunchpadBadgeEn = badgeEn,
        DateHintZh = dateHintZh,
        DateHintEn = dateHintEn
    };

    public static HolidayManifest CreateBuiltInManifest() => new()
    {
        Version = 20270101,
        Events = new List<HolidayEventConfig>
        {
            // 一、跨年与新年
            Ev("new-year", "跨年", 3, "newyear", "#E68A00", "#E84A5F",
                "新年快乐 · Happy New Year", "Happy New Year",
                "新岁启封，愿万事顺遂、热爱常新 ✨", "Here's to a bright, smooth, and inspiring new year ✨",
                "跨年限定 ✨", "New Year ✨", "12-31 ~ 01-02", "Dec 31 - Jan 2", start: "12-31", end: "01-02"),
            Ev("new-years-day", "法定", 4, "newyear", "#C5392B", "#28587B",
                "元旦快乐 · 新岁启程", "New Year's Day",
                "新年的第一天，愿你所盼皆如愿 ✨", "Wishing you a joyful start to the new year ✨",
                "元旦限定", "New Year's Day", "01-01", "Jan 1", start: "01-01", end: "01-01"),

            // 二、中国法定节假日
            Ev("spring-festival", "法定", 3, "firecracker", "#D93829", "#F4B400",
                "春节快乐 · 辞旧迎新", "Happy Chinese New Year",
                "爆竹声中一岁除，愿新岁平安喜乐、万事胜意 🏮", "Wishing you prosperity, warmth, and joy in the Lunar New Year 🏮",
                "新春限定 🏮", "Lunar New Year", "农历除夕 ~ 初七", "Lunar Eve - Day 7", rule: "lunar:12-00..01-07"),
            Ev("qingming", "法定", 3, "willow", "#2E9E6B", "#7BC99C",
                "清明时节 · 踏青思远", "Qingming Festival",
                "风轻柳绿，梨花风起正清明，愿安康顺遂 🌿", "Gentle spring breeze and fresh willow leaves on Qingming 🌿",
                "清明 · 节气", "Qingming", "公历 04-04 ~ 05", "Solar Term · Apr 4-5", rule: "solar:qingming"),
            Ev("labor-day", "法定", 3, "labor", "#E05A2B", "#F2A900",
                "劳动节快乐 · 致敬每一份热爱", "Happy Labor Day",
                "致敬认真生活的你，愿假期松弛自在 ☀️", "Celebrating every effort — enjoy a restful holiday ☀️",
                "劳动节限定", "Labor Day", "05-01 ~ 05-03", "May 1 - May 3", start: "05-01", end: "05-03"),
            Ev("dragon-boat", "法定", 3, "zongzi", "#1F8A5B", "#D99B26",
                "端午安康 · 粽叶飘香", "Dragon Boat Festival",
                "蒲艾青青粽香暖，愿岁岁安康、顺风顺水 🎋", "Wishing you peace, health, and sweet zongzi 🎋",
                "端午安康", "Dragon Boat", "农历五月初五", "Lunar May 5", rule: "lunar:05-05"),
            Ev("mid-autumn", "法定", 3, "moon", "#C9821E", "#3B5998",
                "中秋快乐 · 花好月圆", "Mid-Autumn Festival",
                "明月照归途，愿人月两团圆、桂香常伴 🌕", "Under the bright full moon, wishing you reunion and joy 🌕",
                "中秋团圆", "Mid-Autumn", "农历八月十五", "Lunar Aug 15", rule: "lunar:08-15"),
            Ev("national-day", "法定", 3, "national", "#D63031", "#F4B400",
                "国庆快乐 · 锦绣山河", "Happy National Day",
                "山河锦绣，盛世欢歌，愿假期舒心畅快 🎆", "Wishing you a joyful and relaxing National Day holiday 🎆",
                "国庆限定", "National Day", "10-01 ~ 10-07", "Oct 1 - Oct 7", start: "10-01", end: "10-07"),

            // 三、中国传统节日
            Ev("laba", "传统", 2, "laba", "#B84A27", "#E6A23C",
                "腊八节 · 过了腊八就是年", "Laba Festival",
                "一碗热粥暖寒冬，事事“粥”全、顺心如意 🥣", "A warm bowl of Laba porridge to welcome the festive season 🥣",
                "腊八暖粥", "Laba", "农历腊月初八", "Lunar Dec 8", rule: "lunar:12-08"),
            Ev("xiaonian", "传统", 2, "spring", "#D64541", "#F5B041",
                "北方小年 · 喜迎新春", "Little New Year (North)",
                "扫尘辞旧岁，糖瓜甜人心，新春脚步渐近 🏮", "Sweeping away the old and welcoming the Lunar New Year 🏮",
                "小年纳福", "Little New Year", "农历腊月廿三", "Lunar Dec 23", rule: "lunar:12-23"),
            Ev("xiaonian-south", "传统", 2, "spring", "#BE371F", "#AC6313",
                "南方小年 · 喜迎新春", "Little New Year (South)",
                "糖瓜甜，年味浓，愿阖家安康 🏮", "Warm wishes to your family as the New Year approaches 🏮",
                "小年纳福", "Little New Year", "农历腊月廿四", "Lunar Dec 24", rule: "lunar:12-24"),
            Ev("lantern-festival", "传统", 2, "spring", "#E04038", "#F7B731",
                "元宵佳节 · 花灯如昼", "Lantern Festival",
                "火树银花合，愿汤圆甜糯、新岁圆满 🏮", "Glowing lanterns and sweet tangyuan for a joyful year ahead 🏮",
                "元宵花灯", "Lantern Festival", "农历正月十五", "Lunar Jan 15", rule: "lunar:01-15"),
            Ev("longtaitou", "传统", 2, "dragon", "#1E7898", "#E6A23C",
                "二月二 · 龙抬头", "Dragon Head-Raising Day",
                "春雷惊蛰万物生，愿一年鸿运当头、生机勃勃 🐉", "Spring awakens — wishing you good fortune and fresh momentum 🐉",
                "龙抬头", "Longtaitou", "农历二月初二", "Lunar Feb 2", rule: "lunar:02-02"),
            Ev("huazhao", "传统", 2, "blossom", "#E06D94", "#5BB381",
                "花朝节 · 百花生日", "Flower Festival",
                "春风拂槛百花开，愿生活如繁花般明媚 🌸", "Celebrating the birthday of spring blossoms 🌸",
                "花朝春色", "Huazhao", "农历二月十二", "Lunar Feb 12", rule: "lunar:02-12"),
            Ev("huazhao-15", "传统", 2, "blossom", "#B14D58", "#316A59",
                "花朝节 · 赏红祈福", "Flower Festival",
                "春花满枝，愿美好如期而至 🌸", "May the season bring you joy in full bloom 🌸",
                "花朝春色", "Huazhao", "农历二月十五", "Lunar Feb 15", rule: "lunar:02-15"),
            Ev("shangsi", "传统", 2, "blossom", "#D96B8C", "#4BA886",
                "上巳节 · 三月三踏春", "Shangsi Festival",
                "曲水流觞春意浓，愿清风拂面、心情舒朗 🌺", "Enjoying the poetic spring breeze of March 3rd 🌺",
                "三月三", "Shangsi", "农历三月初三", "Lunar Mar 3", rule: "lunar:03-03"),
            Ev("qixi", "传统", 2, "qixi", "#9B59B6", "#F06292",
                "七夕今宵 · 银河鹊桥", "Qixi Festival",
                "星河滚烫，愿所念皆如愿、温柔常相伴 🌌", "Under the starry Milky Way, wishing you romance and warmth 🌌",
                "七夕星河", "Qixi", "农历七月初七", "Lunar Jul 7", rule: "lunar:07-07"),
            Ev("zhongyuan", "传统", 2, "lotuslantern", "#5B6AD0", "#F0B27A",
                "中元节 · 河灯寄思", "Zhongyuan Festival",
                "一盏河灯寄安康，愿岁月静好、平安常在 🪷", "Floating lotus lanterns carrying quiet remembrance and peace 🪷",
                "中元河灯", "Zhongyuan", "农历七月十五", "Lunar Jul 15", rule: "lunar:07-15"),
            Ev("chongyang", "传统", 2, "chongyang", "#D48806", "#C85A32",
                "重阳佳节 · 登高赏菊", "Double Ninth Festival",
                "秋高气爽菊花黄，愿岁岁安康、福寿绵长 🌼", "Crisp autumn air and golden chrysanthemums on Double Ninth 🌼",
                "重阳赏菊", "Double Ninth", "农历九月初九", "Lunar Sep 9", rule: "lunar:09-09"),
            Ev("hanyi", "传统", 2, "autumnleaf", "#A85D3B", "#D99B52",
                "寒衣节 · 岁寒添衣", "Winter Clothes Day",
                "秋深露重渐入冬，记得添衣保暖、照顾好自己 🍂", "As winter draws near, stay warm and well 🍂",
                "寒衣添暖", "Hanyi", "农历十月初一", "Lunar Oct 1", rule: "lunar:10-01"),
            Ev("dongzhi", "传统", 2, "dongzhi", "#3B74B8", "#E6953B",
                "冬至大如年 · 寒夜添暖", "Winter Solstice",
                "昼短情长，记得吃一碗热腾腾的饺子或汤圆 🥟", "The longest night brings the return of light — stay cozy 🥟",
                "冬至 · 节气", "Winter Solstice", "公历 12-21 ~ 22", "Solar Term · Dec 21-22", rule: "solar:dongzhi"),

            // 四、西方传统节日
            Ev("valentines", "西方", 2, "heart", "#E0486D", "#F48FB1",
                "情人节快乐 · Happy Valentine's Day", "Happy Valentine's Day",
                "愿爱与被爱常伴日常，甜度刚好 💝", "Wishing you love, warmth, and sweet moments 💝",
                "情人节 💝", "Valentine's", "02-14", "Feb 14", start: "02-14", end: "02-14"),
            Ev("st-patrick", "西方", 2, "clover", "#239B56", "#F4D03F",
                "圣帕特里克节 · 四叶草好运", "St. Patrick's Day",
                "一片翡翠四叶草，愿今天好运连连 🍀", "May a lucky four-leaf clover brighten your day 🍀",
                "幸运四叶草", "St. Patrick's", "03-17", "Mar 17", start: "03-17", end: "03-17"),
            Ev("april-fools", "西方", 2, "jester", "#7D5FFF", "#FF9F1A",
                "愚人节快乐 · 保持童心", "April Fools' Day",
                "生活偶有小玩笑，保持轻松与好心情 🎭", "Keep a playful smile and enjoy a lighthearted day 🎭",
                "愚人节限定", "April Fools'", "04-01", "Apr 1", start: "04-01", end: "04-01"),
            Ev("easter", "西方", 2, "easter", "#8E6CEF", "#58B99D",
                "复活节快乐 · 春日彩蛋", "Happy Easter",
                "春意盎然、万物新生，收获一枚春日彩蛋 🥚", "Fresh spring energy and colorful Easter wishes 🥚",
                "复活节彩蛋", "Easter", "春分满月后周日", "Easter Sunday", rule: "easter"),
            Ev("mothers-day", "西方", 2, "carnation", "#D95D88", "#F6A6C1",
                "母亲节快乐 · 感恩温暖", "Happy Mother's Day",
                "一束康乃馨，致敬温柔与无私的爱 💐", "Celebrating mothers with gratitude and warm carnations 💐",
                "母亲节 💐", "Mother's Day", "5月第二个周日", "2nd Sunday of May", rule: "nth:05-0-2"),
            Ev("fathers-day", "西方", 2, "tie", "#2C6EAA", "#D4A03D",
                "父亲节快乐 · 致敬守护", "Happy Father's Day",
                "感谢默默撑起一片天的他，祝健康顺遂 👔", "Honoring fathers with appreciation and warm wishes 👔",
                "父亲节", "Father's Day", "6月第三个周日", "3rd Sunday of Jun", rule: "nth:06-0-3"),
            Ev("halloween", "西方", 2, "halloween", "#E67E22", "#7E57C2",
                "万圣节快乐 · Trick or Treat", "Happy Halloween",
                "点亮一盏南瓜灯，今晚捣蛋也有糖 🎃", "Glowing jack-o'-lanterns and playful Halloween vibes 🎃",
                "万圣南瓜 🎃", "Halloween", "10-30 ~ 10-31", "Oct 30 - Oct 31", start: "10-30", end: "10-31"),
            Ev("dia-de-muertos", "西方", 2, "muertos", "#EB7A1C", "#C23B8A",
                "亡灵节 · 万寿菊与铭记", "Día de los Muertos",
                "金色万寿菊铺就归途，爱与记忆永不褪色 🌼", "Vibrant marigolds honoring love and cherished memories 🌼",
                "亡灵节限定", "Día de Muertos", "11-01 ~ 11-02", "Nov 1 - Nov 2", start: "11-01", end: "11-02"),
            Ev("thanksgiving", "西方", 2, "thanksgiving", "#C46A1E", "#D9A441",
                "感恩节快乐 · 感谢相伴", "Happy Thanksgiving",
                "秋收暖阳，感谢一路同行与点滴美好 🍁", "Grateful for warmth, harvest, and good company 🍁",
                "感恩暖秋", "Thanksgiving", "11月第四个周四", "4th Thu of Nov", rule: "nth:11-4-4"),
            Ev("christmas", "西方", 3, "christmas", "#E84A5F", "#2E9E6B",
                "圣诞快乐 · Merry Christmas", "Merry Christmas",
                "愿冬日温暖常伴，桌面与心情都闪闪发光 🎄✨", "Wishing you warmth, joy, and a sparkling holiday season 🎄✨",
                "圣诞限定 ✨", "Holiday Edition ✨", "12-24 ~ 12-26", "Dec 24 - Dec 26",
                start: "12-24", end: "12-26", dockIcon: "christmas-hat.png", launchpadIcon: "christmas-tree.png"),

            // 五、二十四节气（其余 22 个，清明与冬至已归入上方高优先级节日）
            Ev("solar-lichun", "节气", 1, "sprout", "#3FA35B", "#A3D977",
                "立春 · 万物复苏", "Start of Spring (Lichun)",
                "律回岁晚冰霜少，春到人间草木知 🌱", "Spring begins — fresh green shoots awaken 🌱",
                "二十四节气 · 立春", "Lichun", "公历 02-03 ~ 05", "Feb 3-5", rule: "solar:lichun"),
            Ev("solar-yushui", "节气", 1, "raindrop", "#3B95C9", "#7ED6DF",
                "雨水 · 润物细无声", "Rain Water (Yushui)",
                "好雨知时节，当春乃发生 💧", "Gentle spring rain nourishing the earth 💧",
                "二十四节气 · 雨水", "Yushui", "公历 02-18 ~ 20", "Feb 18-20", rule: "solar:yushui"),
            Ev("solar-jingzhe", "节气", 1, "sprout", "#4EA84E", "#F0B429",
                "惊蛰 · 春雷始鸣", "Awakening of Insects (Jingzhe)",
                "微雨众卉新，一雷惊蛰始 ⚡", "Spring thunder awakens nature's vitality ⚡",
                "二十四节气 · 惊蛰", "Jingzhe", "公历 03-05 ~ 07", "Mar 5-7", rule: "solar:jingzhe"),
            Ev("solar-chunfen", "节气", 1, "blossom", "#E57399", "#66BB6A",
                "春分 · 昼夜均分", "Spring Equinox (Chunfen)",
                "仲春初四日，春色正中分 🌸", "Day and night in harmony amidst spring blossoms 🌸",
                "二十四节气 · 春分", "Chunfen", "公历 03-20 ~ 22", "Mar 20-22", rule: "solar:chunfen"),
            Ev("solar-guyu", "节气", 1, "raindrop", "#2E9982", "#81C784",
                "谷雨 · 雨生百谷", "Grain Rain (Guyu)",
                "清明断雪，谷雨断霜，暮春清润 🌧️", "Soft rain nourishing young crops and tea leaves 🌧️",
                "二十四节气 · 谷雨", "Guyu", "公历 04-19 ~ 21", "Apr 19-21", rule: "solar:guyu"),
            Ev("solar-lixia", "节气", 1, "summerlotus", "#26A67D", "#F2A93B",
                "立夏 · 绿树阴浓", "Start of Summer (Lixia)",
                "绿树阴浓夏日长，万物繁茂生长 🌿", "Summer arrives with lush greenery and bright days 🌿",
                "二十四节气 · 立夏", "Lixia", "公历 05-05 ~ 07", "May 5-7", rule: "solar:lixia"),
            Ev("solar-xiaoman", "节气", 1, "wheat", "#C69524", "#68B96B",
                "小满 · 小得盈满", "Grain Buds (Xiaoman)",
                "麦穗初齐，小满胜万全，恰到好处 🌾", "Grains begin to plump — fullness in quiet balance 🌾",
                "二十四节气 · 小满", "Xiaoman", "公历 05-20 ~ 22", "May 20-22", rule: "solar:xiaoman"),
            Ev("solar-mangzhong", "节气", 1, "wheat", "#D49B1A", "#5DA85D",
                "芒种 · 麦浪金黄", "Grain in Ear (Mangzhong)",
                "时雨及芒种，四野皆插秧，耕耘皆有回响 🌾", "Golden wheat waves and midsummer harvest energy 🌾",
                "二十四节气 · 芒种", "Mangzhong", "公历 06-05 ~ 07", "Jun 5-7", rule: "solar:mangzhong"),
            Ev("solar-xiazhi", "节气", 1, "summersun", "#E67E22", "#F7B731",
                "夏至 · 盛夏光年", "Summer Solstice (Xiazhi)",
                "绿筠尚含粉，圆荷始散芳，白昼最明朗 ☀️", "The longest sunlit day of the year ☀️",
                "二十四节气 · 夏至", "Xiazhi", "公历 06-21 ~ 22", "Jun 21-22", rule: "solar:xiazhi"),
            Ev("solar-xiaoshu", "节气", 1, "summerlotus", "#E06A3B", "#3BA98C",
                "小暑 · 荷风送香", "Minor Heat (Xiaoshu)",
                "倏忽温风至，因循小暑来，记得清凉解暑 🪷", "Warm summer breezes and blooming lotus ponds 🪷",
                "二十四节气 · 小暑", "Xiaoshu", "公历 07-06 ~ 08", "Jul 6-8", rule: "solar:xiaoshu"),
            Ev("solar-dashu", "节气", 1, "summersun", "#E85D2A", "#F5A623",
                "大暑 · 萤火流夏", "Major Heat (Dashu)",
                "盛夏炽热，心静自然凉，多喝水注意防暑 ☀️", "Peak summer brilliance — stay cool and refreshed ☀️",
                "二十四节气 · 大暑", "Dashu", "公历 07-22 ~ 24", "Jul 22-24", rule: "solar:dashu"),
            Ev("solar-liqiu", "节气", 1, "autumnleaf", "#D47E2C", "#E0B44E",
                "立秋 · 一叶知秋", "Start of Autumn (Liqiu)",
                "云天收夏色，木叶动秋声 🍂", "The first gentle whisper of autumn arrives 🍂",
                "二十四节气 · 立秋", "Liqiu", "公历 08-07 ~ 09", "Aug 7-9", rule: "solar:liqiu"),
            Ev("solar-chushu", "节气", 1, "autumnleaf", "#C97A36", "#6A9EC0",
                "处暑 · 暑气渐消", "End of Heat (Chushu)",
                "离离暑云散，袅袅凉风起 🌤️", "Summer heat retreats as crisp breezes roll in 🌤️",
                "二十四节气 · 处暑", "Chushu", "公历 08-22 ~ 24", "Aug 22-24", rule: "solar:chushu"),
            Ev("solar-bailu", "节气", 1, "dew", "#4A90B8", "#9EC8DF",
                "白露 · 露从今夜白", "White Dew (Bailu)",
                "蒹葭苍苍，白露为霜，早晚微凉注意添衣 💧", "Morning dew glistens under clear autumn skies 💧",
                "二十四节气 · 白露", "Bailu", "公历 09-07 ~ 09", "Sep 7-9", rule: "solar:bailu"),
            Ev("solar-qiufen", "节气", 1, "autumnleaf", "#C96B2C", "#E5B452",
                "秋分 · 桂香满城", "Autumn Equinox (Qiufen)",
                "金风玉露平分秋色，丰收时节硕果累累 🍁", "Balanced light and golden autumn fragrance 🍁",
                "二十四节气 · 秋分", "Qiufen", "公历 09-22 ~ 24", "Sep 22-24", rule: "solar:qiufen"),
            Ev("solar-hanlu", "节气", 1, "dew", "#557FA8", "#C88B4B",
                "寒露 · 深秋澄明", "Cold Dew (Hanlu)",
                "袅袅凉风动，凄凄寒露零，菊香满院 🍂", "Crisp cool mornings and clear autumn vistas 🍂",
                "二十四节气 · 寒露", "Hanlu", "公历 10-08 ~ 09", "Oct 8-9", rule: "solar:hanlu"),
            Ev("solar-shuangjiang", "节气", 1, "frost", "#B85334", "#7AA6C9",
                "霜降 · 枫叶染红", "Frost's Descent (Shuangjiang)",
                "霜叶红于二月花，晚秋漫山红遍 🍁", "Autumn's final chapter painted in crimson leaves 🍁",
                "二十四节气 · 霜降", "Shuangjiang", "公历 10-23 ~ 24", "Oct 23-24", rule: "solar:shuangjiang"),
            Ev("solar-lidong", "节气", 1, "snowflake", "#4B7EB8", "#9EC2E6",
                "立冬 · 岁寒藏暖", "Start of Winter (Lidong)",
                "细雨生寒未有霜，冬日序章温暖启程 ❄️", "Winter begins — gather warmth and cozy moments ❄️",
                "二十四节气 · 立冬", "Lidong", "公历 11-07 ~ 08", "Nov 7-8", rule: "solar:lidong"),
            Ev("solar-xiaoxue", "节气", 1, "snowflake", "#5A8EC9", "#B8D6F4",
                "小雪 · 绿蚁新醅", "Minor Snow (Xiaoxue)",
                "晚来天欲雪，能饮一杯无 ❄️", "First delicate snowflakes drift across the sky ❄️",
                "二十四节气 · 小雪", "Xiaoxue", "公历 11-22 ~ 23", "Nov 22-23", rule: "solar:xiaoxue"),
            Ev("solar-daxue", "节气", 1, "snowflake", "#3E73B5", "#A6CCF0",
                "大雪 · 瑞雪丰年", "Major Snow (Daxue)",
                "仲冬雪盛，炉火正暖，愿万事顺遂 ❄️", "Deep winter stillness beneath crisp snow ❄️",
                "二十四节气 · 大雪", "Daxue", "公历 12-06 ~ 08", "Dec 6-8", rule: "solar:daxue"),
            Ev("solar-xiaohan", "节气", 1, "frost", "#3B6FA8", "#8AB8E6",
                "小寒 · 梅花初绽", "Minor Cold (Xiaohan)",
                "小寒料峭，暗香浮动，新春不远矣 ❄️", "Plum blossoms hint at spring amid crisp winter cold ❄️",
                "二十四节气 · 小寒", "Xiaohan", "公历 01-05 ~ 07", "Jan 5-7", rule: "solar:xiaohan"),
            Ev("solar-dahan", "节气", 1, "frost", "#3264A0", "#D9534F",
                "大寒 · 岁末迎春", "Major Cold (Dahan)",
                "大寒迎年，寒极生暖，春意已在归途 ❄️", "The final solar term — warmth and spring lie just ahead ❄️",
                "二十四节气 · 大寒", "Dahan", "公历 01-20 ~ 21", "Jan 20-21", rule: "solar:dahan")
        }
    };

    public void SetEnabled(bool enabled, bool clearDismissedWhenEnabling = false)
    {
        bool changed = _enabled != enabled;
        _enabled = enabled;
        if (enabled && clearDismissedWhenEnabling)
        {
            lock (_gate)
            {
                if (_state.DismissedIds.Count > 0)
                {
                    _state.DismissedIds.Clear();
                    SaveStateLocked();
                    changed = true;
                }
            }
        }
        if (changed) _ = RefreshEvaluationAsync();
    }

    public bool ShouldAutoPopup(ActiveHolidayEasterEgg? active)
    {
        if (active is null || !active.Config.AutoPopupOnce || string.IsNullOrWhiteSpace(active.Message)) return false;
        lock (_gate) return !_state.SeenPopupIds.Contains(active.SeasonKey);
    }

    public void MarkPopupSeen(string seasonKey)
    {
        if (string.IsNullOrWhiteSpace(seasonKey)) return;
        lock (_gate)
        {
            if (_state.SeenPopupIds.Add(seasonKey))
                SaveStateLocked();
        }
    }

    public void Dismiss(string seasonKey)
    {
        if (string.IsNullOrWhiteSpace(seasonKey)) return;
        lock (_gate)
        {
            _state.SeenPopupIds.Add(seasonKey);
            if (_state.DismissedIds.Add(seasonKey))
                SaveStateLocked();
        }
        _ = RefreshEvaluationAsync();
    }

    public async Task RefreshEvaluationAsync()
    {
        if (_disposed) return;
        ActiveHolidayEasterEgg? resolved = null;
        string? previewId = _previewHolidayId;
        if (!string.IsNullOrWhiteSpace(previewId))
        {
            var previewCfg = _manifest.Events.FirstOrDefault(e => e is not null && string.Equals(e.Id, previewId, StringComparison.OrdinalIgnoreCase));
            if (previewCfg is not null)
                resolved = await MaterializeAsync(previewCfg, $"preview:{previewCfg.Id}", _lifetime.Token).ConfigureAwait(false);
        }
        else if (_enabled)
        {
            var today = _clock();
            var match = SelectActiveEvent(_manifest, today, GetDismissedSnapshot());
            if (match is { } found)
                resolved = await MaterializeAsync(found.Config, found.SeasonKey, _lifetime.Token).ConfigureAwait(false);
        }
        if (_disposed) return;
        bool changed = !SameActive(Current, resolved);
        Current = resolved;
        if (changed) Changed?.Invoke();
    }

    public async Task SyncRemoteAndEvaluateAsync(IEnumerable<string>? customUrls = null)
    {
        await RefreshEvaluationAsync().ConfigureAwait(false);
        if (_disposed || File.Exists(_localOverridePath)) return;

        var urls = BuildCandidateUrls(customUrls);
        foreach (string url in urls)
        {
            if (_disposed || _lifetime.IsCancellationRequested) return;
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
                cts.CancelAfter(TimeSpan.FromSeconds(6));
                using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) continue;
                var bytes = await ReadCappedBytesAsync(response.Content, MaxManifestBytes, cts.Token).ConfigureAwait(false);
                if (bytes is null) continue;
                var remote = JsonSerializer.Deserialize<HolidayManifest>(bytes, JsonOptions);
                if (remote?.Events is null) continue;

                string baseUrl = GetBaseUrl(url);
                try { await File.WriteAllBytesAsync(_cachedManifestPath, bytes, cts.Token).ConfigureAwait(false); } catch { }
                lock (_gate)
                {
                    if (_state.RemoteBaseUrl != baseUrl)
                    {
                        _state.RemoteBaseUrl = baseUrl;
                        SaveStateLocked();
                    }
                }
                if (remote.Version >= _manifest.Version)
                {
                    _manifest = remote;
                    _manifestBaseUrl = baseUrl;
                    _manifestDirectory = null;
                    await RefreshEvaluationAsync().ConfigureAwait(false);
                }
                return;
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { return; }
            catch
            {
                // Silent fallback across mirrors; offline operation must never disturb the user.
            }
        }
    }

    internal static (HolidayEventConfig Config, string SeasonKey)? SelectActiveEvent(HolidayManifest? manifest, DateTime today, IReadOnlySet<string>? dismissed = null)
    {
        if (manifest?.Events is not { Count: > 0 }) return null;
        (HolidayEventConfig Config, string SeasonKey, int Priority)? best = null;
        foreach (var item in manifest.Events)
        {
            if (item is null || !item.Enabled || string.IsNullOrWhiteSpace(item.Id)) continue;
            string seasonYear;
            bool matched = !string.IsNullOrWhiteSpace(item.Rule)
                ? HolidayCalendar.TryMatchRule(item.Rule, today, out seasonYear)
                : TryMatchDateRange(item.Start, item.End, today, out seasonYear);
            if (!matched) continue;
            string seasonKey = $"{item.Id.Trim()}:{seasonYear}";
            if (dismissed?.Contains(seasonKey) == true) continue;
            if (best is null || item.Priority > best.Value.Priority)
                best = (item, seasonKey, item.Priority);
        }
        return best is { } found ? (found.Config, found.SeasonKey) : null;
    }

    internal static bool TryMatchDateRange(string? startText, string? endText, DateTime now, out string seasonYear)
    {
        var date = now.Date;
        seasonYear = date.Year.ToString(CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(startText) || string.IsNullOrWhiteSpace(endText)) return false;
        string s = startText.Trim(), e = endText.Trim();

        if (DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var exactStart) &&
            DateTime.TryParseExact(e, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var exactEnd))
        {
            seasonYear = exactStart.Year.ToString(CultureInfo.InvariantCulture);
            return date >= exactStart.Date && date <= exactEnd.Date;
        }

        if (TryParseMonthDay(s, out int sm, out int sd) && TryParseMonthDay(e, out int em, out int ed))
        {
            int cur = date.Month * 100 + date.Day;
            int startVal = sm * 100 + sd;
            int endVal = em * 100 + ed;
            if (startVal <= endVal)
                return cur >= startVal && cur <= endVal;
            // Cross-year range (e.g. 12-30 to 01-03): unify season key to the starting December's year.
            if (cur >= startVal)
            {
                seasonYear = date.Year.ToString(CultureInfo.InvariantCulture);
                return true;
            }
            if (cur <= endVal)
            {
                seasonYear = (date.Year - 1).ToString(CultureInfo.InvariantCulture);
                return true;
            }
        }
        return false;
    }

    private static bool TryParseHexColor(string? text, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string s = text.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length == 6 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
        {
            color = Color.FromRgb((byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));
            return true;
        }
        if (s.Length == 8 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb))
        {
            color = Color.FromArgb((byte)((argb >> 24) & 0xFF), (byte)((argb >> 16) & 0xFF), (byte)((argb >> 8) & 0xFF), (byte)(argb & 0xFF));
            return true;
        }
        return false;
    }

    private static bool TryParseMonthDay(string value, out int month, out int day)
    {
        month = day = 0;
        var parts = value.Split('-');
        if (parts.Length != 2) return false;
        return int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out month) &&
               int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out day) &&
               month is >= 1 and <= 12 && day is >= 1 and <= 31;
    }

    private async Task<ActiveHolidayEasterEgg> MaterializeAsync(HolidayEventConfig config, string seasonKey, CancellationToken token)
    {
        var accent = TryParseHexColor(config.Accent, out var a) ? a : Color.FromRgb(232, 74, 95);
        var secondary = TryParseHexColor(config.SecondaryAccent, out var b) ? b : Color.FromRgb(46, 158, 107);
        var dockImg = await ResolveImageAsync(config.DockIcon, token).ConfigureAwait(false)
                      ?? HolidayArtwork.CreatePreset(config.Preset, launchpadVariant: false, accent, secondary);
        var lpSpec = string.IsNullOrWhiteSpace(config.LaunchpadIcon) ? config.DockIcon : config.LaunchpadIcon;
        var lpImg = (!string.IsNullOrWhiteSpace(config.LaunchpadIcon)
                        ? await ResolveImageAsync(lpSpec, token).ConfigureAwait(false)
                        : null)
                    ?? HolidayArtwork.CreatePreset(config.Preset, launchpadVariant: true, accent, secondary);
        return new ActiveHolidayEasterEgg
        {
            Config = config,
            SeasonKey = seasonKey,
            DockImage = dockImg,
            LaunchpadImage = lpImg,
            AccentColor = accent,
            SecondaryColor = secondary
        };
    }

    private async Task<ImageSource?> ResolveImageAsync(string? spec, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(spec)) return null;
        string trimmed = spec.Trim();
        try
        {
            if (trimmed.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                int comma = trimmed.IndexOf(',');
                if (comma > 0)
                {
                    var raw = Convert.FromBase64String(trimmed[(comma + 1)..]);
                    return raw.Length <= MaxImageBytes ? DecodeBitmap(raw) : null;
                }
                return null;
            }

            // Check local directory first when using local-manifest.json or repo easter-eggs folder.
            if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                string safeRelative = trimmed.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                foreach (string? dir in new[] { _manifestDirectory, FindRepoEasterEggsDir() })
                {
                    if (string.IsNullOrWhiteSpace(dir)) continue;
                    string root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
                    string candidate = Path.GetFullPath(Path.Combine(dir, safeRelative));
                    if (candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(candidate))
                    {
                        var info = new FileInfo(candidate);
                        if (info.Length is > 0 and <= MaxImageBytes)
                        {
                            var localBytes = await File.ReadAllBytesAsync(candidate, token).ConfigureAwait(false);
                            var decoded = DecodeBitmap(localBytes);
                            if (decoded is not null) return decoded;
                        }
                    }
                }
            }

            // Remote URL or relative asset filename cached on disk.
            var assetUrls = BuildAssetUrls(trimmed);
            if (assetUrls.Count == 0) return null;
            string cacheFile = Path.Combine(_assetsDir, HashKey(trimmed) + "-" + SafeFileName(trimmed));
            if (File.Exists(cacheFile))
            {
                var cachedBytes = await File.ReadAllBytesAsync(cacheFile, token).ConfigureAwait(false);
                var cachedImg = DecodeBitmap(cachedBytes);
                if (cachedImg is not null) return cachedImg;
            }

            foreach (string url in assetUrls)
            {
                if (token.IsCancellationRequested) return null;
                try
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
                    cts.CancelAfter(TimeSpan.FromSeconds(6));
                    using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode) continue;
                    var bytes = await ReadCappedBytesAsync(resp.Content, MaxImageBytes, cts.Token).ConfigureAwait(false);
                    if (bytes is null) continue;
                    var decoded = DecodeBitmap(bytes);
                    if (decoded is null) continue;
                    try { await File.WriteAllBytesAsync(cacheFile, bytes, cts.Token).ConfigureAwait(false); } catch { }
                    return decoded;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
                catch { }
            }
        }
        catch (Exception ex)
        {
            _log?.Invoke("Holiday image decode fallback", ex);
        }
        return null;
    }

    private static BitmapSource? DecodeBitmap(byte[] bytes)
    {
        if (bytes.Length == 0) return null;
        using var stream = new MemoryStream(bytes);
        var header = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        int w = header.PixelWidth, h = header.PixelHeight;
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        if (w > 128 || h > 128)
        {
            if (w >= h) image.DecodePixelWidth = 128;
            else image.DecodePixelHeight = 128;
        }
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private List<string> BuildAssetUrls(string spec)
    {
        var list = new List<string>();
        if (spec.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || spec.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            if (spec.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase) ||
                spec.StartsWith("https://raw.githubusercontent.com/", StringComparison.OrdinalIgnoreCase))
                list.Add("https://ghfast.top/" + spec);
            list.Add(spec);
            return list;
        }
        string rel = spec.TrimStart('/');
        if (!string.IsNullOrWhiteSpace(_manifestBaseUrl))
            list.Add(_manifestBaseUrl + rel);
        foreach (string manifestUrl in DefaultRemoteManifestUrls)
        {
            string baseUrl = GetBaseUrl(manifestUrl);
            string full = baseUrl + rel;
            if (!list.Contains(full, StringComparer.OrdinalIgnoreCase))
                list.Add(full);
        }
        return list;
    }

    private static IReadOnlyList<string> BuildCandidateUrls(IEnumerable<string>? customUrls)
    {
        var list = new List<string>();
        string? envUrl = Environment.GetEnvironmentVariable("DOCKFORWINDOWS_HOLIDAY_URL");
        if (!string.IsNullOrWhiteSpace(envUrl)) list.Add(envUrl.Trim());
        if (customUrls is not null)
        {
            foreach (string u in customUrls)
                if (!string.IsNullOrWhiteSpace(u)) list.Add(u.Trim());
        }
        foreach (string u in DefaultRemoteManifestUrls)
            if (!list.Contains(u, StringComparer.OrdinalIgnoreCase)) list.Add(u);
        return list;
    }

    private void LoadBestLocalManifest()
    {
        // 1. Explicit local author override always takes precedence.
        if (TryReadManifestFile(_localOverridePath, out var localOverride))
        {
            _manifest = localOverride!;
            _manifestDirectory = Path.GetDirectoryName(_localOverridePath);
            _manifestBaseUrl = null;
            return;
        }

        HolidayManifest best = CreateBuiltInManifest();
        string? bestDir = null;
        string? bestBaseUrl = null;

        // 2. Repo/app-adjacent easter-eggs/manifest.json if present.
        string? repoDir = FindRepoEasterEggsDir();
        if (repoDir is not null && TryReadManifestFile(Path.Combine(repoDir, "manifest.json"), out var repoManifest) &&
            repoManifest!.Version >= best.Version)
        {
            best = repoManifest;
            bestDir = repoDir;
        }

        // 3. Cached remote manifest overrides built-in/repo when its version is newer or equal.
        if (TryReadManifestFile(_cachedManifestPath, out var cached) && cached!.Version >= best.Version)
        {
            best = cached;
            bestDir = null;
            lock (_gate) bestBaseUrl = string.IsNullOrWhiteSpace(_state.RemoteBaseUrl) ? null : _state.RemoteBaseUrl;
        }

        _manifest = best;
        _manifestDirectory = bestDir;
        _manifestBaseUrl = bestBaseUrl;
    }

    private static string? FindRepoEasterEggsDir()
    {
        try
        {
            string? dir = AppContext.BaseDirectory;
            for (int depth = 0; depth < 6 && !string.IsNullOrWhiteSpace(dir); depth++)
            {
                string candidate = Path.Combine(dir, "easter-eggs");
                if (File.Exists(Path.Combine(candidate, "manifest.json")))
                    return candidate;
                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }
        }
        catch { }
        return null;
    }

    private static bool TryReadManifestFile(string path, out HolidayManifest? manifest)
    {
        manifest = null;
        try
        {
            if (!File.Exists(path)) return false;
            var info = new FileInfo(path);
            if (info.Length is <= 0 or > MaxManifestBytes) return false;
            manifest = JsonSerializer.Deserialize<HolidayManifest>(File.ReadAllText(path, Encoding.UTF8), JsonOptions);
            return manifest?.Events is not null;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<byte[]?> ReadCappedBytesAsync(HttpContent content, int maxBytes, CancellationToken token)
    {
        if (content.Headers.ContentLength is > 0 && content.Headers.ContentLength.Value > maxBytes)
            return null;
        await using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[8192];
        int total = 0;
        while (true)
        {
            int read = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
            if (read <= 0) break;
            total += read;
            if (total > maxBytes) return null;
            ms.Write(buffer, 0, read);
        }
        return total > 0 ? ms.ToArray() : null;
    }

    private static string GetBaseUrl(string url)
    {
        int slash = url.LastIndexOf('/');
        return slash >= 0 ? url[..(slash + 1)] : url + "/";
    }

    private static string HashKey(string input)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash, 0, 6).ToLowerInvariant();
    }

    private static string SafeFileName(string spec)
    {
        string name = Path.GetFileName(spec.Split('?')[0]);
        if (string.IsNullOrWhiteSpace(name)) return "asset.png";
        var sb = new StringBuilder(name.Length);
        foreach (char ch in name)
            sb.Append(char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_' ? ch : '_');
        return sb.Length > 40 ? sb.ToString()[^40..] : sb.ToString();
    }

    private HashSet<string> GetDismissedSnapshot()
    {
        lock (_gate) return new HashSet<string>(_state.DismissedIds, StringComparer.OrdinalIgnoreCase);
    }

    private static bool SameActive(ActiveHolidayEasterEgg? a, ActiveHolidayEasterEgg? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        return a.SeasonKey == b.SeasonKey &&
               a.Config.Preset == b.Config.Preset &&
               a.Config.DockIcon == b.Config.DockIcon &&
               a.Config.LaunchpadIcon == b.Config.LaunchpadIcon &&
               a.Config.TitleZh == b.Config.TitleZh &&
               a.Config.TitleEn == b.Config.TitleEn &&
               a.Config.MessageZh == b.Config.MessageZh &&
               a.Config.MessageEn == b.Config.MessageEn &&
               a.Config.LaunchpadBadgeZh == b.Config.LaunchpadBadgeZh &&
               a.Config.LaunchpadBadgeEn == b.Config.LaunchpadBadgeEn &&
               a.AccentColor == b.AccentColor &&
               Math.Abs(a.DockSize - b.DockSize) < .01 &&
               a.PlaceTopRight == b.PlaceTopRight;
    }

    private void LoadState()
    {
        try
        {
            if (!File.Exists(_statePath)) return;
            var loaded = JsonSerializer.Deserialize<PersistedState>(File.ReadAllText(_statePath, Encoding.UTF8), JsonOptions);
            if (loaded is not null)
            {
                loaded.SeenPopupIds ??= new(StringComparer.OrdinalIgnoreCase);
                loaded.DismissedIds ??= new(StringComparer.OrdinalIgnoreCase);
                _state = loaded;
            }
        }
        catch { }
    }

    private void SaveStateLocked()
    {
        try
        {
            Directory.CreateDirectory(_holidayDir);
            File.WriteAllText(_statePath, JsonSerializer.Serialize(_state, JsonOptions), new UTF8Encoding(false));
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
