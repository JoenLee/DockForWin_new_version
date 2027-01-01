using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DockForWindows.Services;

public sealed record LyricWord(TimeSpan Start,TimeSpan End,string Text);
public sealed record LyricLine(TimeSpan At,string Text)
{
    public TimeSpan? End {get;init;}
    public IReadOnlyList<LyricWord> Words {get;init;}=Array.Empty<LyricWord>();
}
public sealed record MediaLyrics(IReadOnlyList<LyricLine> Lines,string Plain,bool Instrumental,string? Error=null)
{
    public string Source {get;init;}="LRCLIB";
    public string LineAt(TimeSpan at){string text="";foreach(var line in Lines){if(line.At>at)break;text=line.Text;}return text;}
}
internal static partial class MediaLyricsService
{
    private static readonly HttpClient Client=new(){Timeout=TimeSpan.FromSeconds(8)};
    private static readonly ConcurrentDictionary<string,Lazy<Task<MediaLyrics>>> Cache=new(StringComparer.Ordinal);
    private static readonly Regex Stamp=new(@"\[(\d{1,3}):(\d{2}(?:\.\d{1,3})?)\]",RegexOptions.Compiled|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));
    internal static string TrackKey(MediaState state)=>state.Title+"\n"+state.Artist;
    internal static string Key(MediaState state)=>state.Title+"\n"+state.Artist+"\n"+state.Album+"\n"+Math.Round(state.Duration.TotalSeconds).ToString(CultureInfo.InvariantCulture)+"\n"+state.SongId;
    internal static void ClearError(MediaState state)
    {
        string key=Key(state);
        if(Cache.TryGetValue(key,out var existing)&&existing.IsValueCreated&&existing.Value.IsCompletedSuccessfully&&!string.IsNullOrWhiteSpace(existing.Value.Result.Error))
            Cache.TryRemove(key,out _);
    }
    internal static Task<MediaLyrics> Get(MediaState state)
    {
        string key=Key(state);
        if(Cache.TryGetValue(key,out var existing)&&existing.IsValueCreated&&(existing.Value.IsFaulted||existing.Value.IsCanceled||(existing.Value.IsCompletedSuccessfully&&!string.IsNullOrWhiteSpace(existing.Value.Result.Error))))
            Cache.TryRemove(key,out _);
        if(Cache.Count>32)foreach(var old in Cache.Where(p=>p.Value.IsValueCreated&&p.Value.Value.IsCompleted).Take(16))Cache.TryRemove(old.Key,out _);
        var metadata=state with{Artwork=null,Lyrics=null};return Cache.GetOrAdd(key,_=>new Lazy<Task<MediaLyrics>>(()=>Fetch(metadata))).Value;
    }
    internal static MediaLyrics Parse(string? synced,string? plain,bool instrumental)
    {
        var lines=new List<LyricLine>();
        foreach(string row in (synced??"").Split('\n')){
            var matches=Stamp.Matches(row);string text=Stamp.Replace(row,"").Trim();
            foreach(Match match in matches)if(double.TryParse(match.Groups[2].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out double seconds)&&seconds<60&&int.TryParse(match.Groups[1].Value,out int minutes))lines.Add(new(TimeSpan.FromSeconds(minutes*60+seconds),text));
        }
        return new(EnhancedLines(lines),plain?.Trim()??string.Join("\n",lines.Select(l=>l.Text).Distinct()),instrumental);
    }
    private static async Task<MediaLyrics> Fetch(MediaState state)
    {
        if(state.IsPending||string.IsNullOrWhiteSpace(state.Title))return new(Array.Empty<LyricLine>(),"",false);
        string title=state.Title.Trim(),artist=state.Artist.Trim();
        if(artist.Length==0){
            int dash=title.IndexOf(" - ",StringComparison.Ordinal);
            if(dash>0&&dash+3<title.Length){artist=title[..dash].Trim();title=title[(dash+3)..].Trim();}
        }
        try{
            var kind=MediaPlayerAdapters.Identify(state.SourceApp);
            if(state.SongId is >0&&kind==MediaPlayerKind.Netease){try{using var nativeRequest=new HttpRequestMessage(HttpMethod.Get,"https://music.163.com/api/song/lyric/v1?id="+state.SongId+"&cp=false&lv=0&tv=0&rv=0&kv=0&yv=0&ytv=0&yrv=0");nativeRequest.Headers.Referrer=new Uri("https://music.163.com/");nativeRequest.Headers.UserAgent.ParseAdd("Mozilla/5.0");using var nativeResponse=await Client.SendAsync(nativeRequest,HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);nativeResponse.EnsureSuccessStatusCode();byte[] nativeBytes=await ReadBounded(nativeResponse).ConfigureAwait(false);if(nativeBytes.Length<=262144){using var native=JsonDocument.Parse(nativeBytes);if(native.RootElement.TryGetProperty("lrc",out var lrc)&&lrc.TryGetProperty("lyric",out var text)&&text.ValueKind==JsonValueKind.String){string? yrc=native.RootElement.TryGetProperty("yrc",out var y)&&y.TryGetProperty("lyric",out var yt)&&yt.ValueKind==JsonValueKind.String?yt.GetString():null;var parsed=ParseYrc(yrc,text.GetString());if(parsed.Lines.Count>0)return parsed with{Source="NetEase Music"};}}}catch(Exception ex)when(ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException){}}
            if(kind==MediaPlayerKind.KuGou){
                var localKrc=await Task.Run(()=>KuGouLyricsReader.TryReadLocal(title,artist)).ConfigureAwait(false);
                if(localKrc is not null&&localKrc.Lines.Count>0)return localKrc;
                var onlineKrc=await KuGouLyricsReader.FetchOnlineAsync(Client,title,artist,state.Duration).ConfigureAwait(false);
                if(onlineKrc is not null&&onlineKrc.Lines.Count>0)return onlineKrc;
            }
            if(artist.Length>0){
                string query="https://lrclib.net/api/get?track_name="+Uri.EscapeDataString(title)+"&artist_name="+Uri.EscapeDataString(artist);
                if(!string.IsNullOrWhiteSpace(state.Album))query+="&album_name="+Uri.EscapeDataString(state.Album);
                if(state.Duration.TotalSeconds is >=1 and <=3600)query+="&duration="+state.Duration.TotalSeconds.ToString("0.###",CultureInfo.InvariantCulture);
                var exact=await FetchLrcLibExact(query).ConfigureAwait(false);
                if(exact is not null&&(exact.Lines.Count>0||exact.Instrumental||!string.IsNullOrWhiteSpace(exact.Plain)))return exact;
            }
            var searched=await FetchLrcLibSearch(title,artist,state.Duration).ConfigureAwait(false);
            if(searched is not null)return searched;
            return new(Array.Empty<LyricLine>(),"",false);
        }catch(Exception ex)when(ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or RegexMatchTimeoutException){return new(Array.Empty<LyricLine>(),"",false,ex.Message);}
    }
    private static async Task<MediaLyrics?> FetchLrcLibExact(string url)
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,url);request.Headers.UserAgent.ParseAdd("DockForWin/1.0");
        using var response=await Client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        if(response.StatusCode==HttpStatusCode.NotFound)return null;
        response.EnsureSuccessStatusCode();
        byte[] bytes=await ReadBounded(response).ConfigureAwait(false);
        using var document=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=12});var root=document.RootElement;
        string? Read(string name)=>root.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;
        return Parse(Read("syncedLyrics"),Read("plainLyrics"),root.TryGetProperty("instrumental",out var instrumental)&&instrumental.ValueKind==JsonValueKind.True);
    }
    private static async Task<MediaLyrics?> FetchLrcLibSearch(string title,string artist,TimeSpan duration)
    {
        string url=artist.Length>0
            ?"https://lrclib.net/api/search?track_name="+Uri.EscapeDataString(title)+"&artist_name="+Uri.EscapeDataString(artist)
            :"https://lrclib.net/api/search?q="+Uri.EscapeDataString(title);
        using var request=new HttpRequestMessage(HttpMethod.Get,url);request.Headers.UserAgent.ParseAdd("DockForWin/1.0");
        using var response=await Client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        if(response.StatusCode==HttpStatusCode.NotFound)return null;
        response.EnsureSuccessStatusCode();
        byte[] bytes=await ReadBounded(response).ConfigureAwait(false);
        using var document=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=12});
        if(document.RootElement.ValueKind!=JsonValueKind.Array)return null;
        MediaLyrics? bestSynced=null,bestPlain=null;double bestSyncedDelta=double.MaxValue;
        double targetSeconds=duration.TotalSeconds;
        foreach(var item in document.RootElement.EnumerateArray()){
            if(item.ValueKind!=JsonValueKind.Object)continue;
            string? synced=item.TryGetProperty("syncedLyrics",out var s)&&s.ValueKind==JsonValueKind.String?s.GetString():null;
            string? plain=item.TryGetProperty("plainLyrics",out var p)&&p.ValueKind==JsonValueKind.String?p.GetString():null;
            bool instrumental=item.TryGetProperty("instrumental",out var ins)&&ins.ValueKind==JsonValueKind.True;
            double candDuration=item.TryGetProperty("duration",out var d)&&d.TryGetDouble(out double dv)?dv:0;
            double delta=targetSeconds>=1&&candDuration>=1?Math.Abs(candDuration-targetSeconds):0;
            if(!string.IsNullOrWhiteSpace(synced)){
                if(targetSeconds>=1&&candDuration>=1&&delta>18)continue;
                var parsed=Parse(synced,plain,instrumental);
                if(parsed.Lines.Count>0&&delta<bestSyncedDelta){bestSynced=parsed;bestSyncedDelta=delta;}
            }else if(bestPlain is null&&(instrumental||!string.IsNullOrWhiteSpace(plain))){
                bestPlain=Parse(null,plain,instrumental);
            }
        }
        return bestSynced??bestPlain;
    }
    private static async Task<byte[]> ReadBounded(HttpResponseMessage response)
    {
        if(response.Content.Headers.ContentLength is >262144)throw new HttpRequestException("Lyrics response is too large.");using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8));using var input=await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);using var body=new System.IO.MemoryStream();var bytes=new byte[8192];int count;while((count=await input.ReadAsync(bytes.AsMemory(),timeout.Token).ConfigureAwait(false))>0){if(body.Length+count>262144)throw new HttpRequestException("Lyrics response is too large.");body.Write(bytes,0,count);}return body.ToArray();
    }
}
