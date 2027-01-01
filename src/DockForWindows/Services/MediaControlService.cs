using System;
using System.Threading.Tasks;
using Windows.Media.Control;
using Windows.UI.Shell;
using Windows.Foundation.Metadata;

namespace DockForWindows.Services;

public sealed record MediaState(string Title,string Artist,bool Playing,bool CanPlay,bool CanPrevious,bool CanNext,byte[]? Artwork,TimeSpan Position,TimeSpan Duration,bool CanSeek,double PlaybackRate=1)
{
    public string Album {get;init;}="";
    public string SourceApp {get;init;}="";
    public bool CanShuffle {get;init;}
    public bool CanRepeat {get;init;}
    public bool? Shuffle {get;init;}
    public MediaLyrics? Lyrics {get;init;}
    public bool CanDesktopLyrics {get;init;}
    public bool IsPending {get;init;}
    public long? SongId {get;init;}
    public Windows.Media.MediaPlaybackAutoRepeatMode? Repeat {get;init;}
    public double ObservedAt {get;init;}
}
public sealed class MediaControlService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private bool _disposed,_artLoading,_lastPlaying;private volatile bool _artDirty;private string? _artKey,_boundSource;private byte[]? _artwork,_previousTrackArtwork;private int _artLoadVersion,_artAttempts;
    private Task? _initializing;private string? _lyricsKey,_lyricsTrackKey;private MediaLyrics? _lyrics;private int _lyricsVersion;private bool _lyricsRequested;private string? _currentSource;
    // Set after a seek the player accepted. Some players (seen with Apple Music) move playback but republish
    // their timeline late, so a plain re-read snaps the bar back to the old position until they catch up.
    private (TimeSpan Target,DateTimeOffset At,string Track)? _seekAnchor;
    // Tracks the last published SMTC timeline so pause -> resume without a fresh LastUpdatedTime never jumps forward by the paused gap.
    private (string Track,bool Playing,TimeSpan RawPos,DateTimeOffset LastUpdated,TimeSpan EffectivePos,DateTimeOffset ObservedUtc)? _timelineClock;
    private static readonly TimeSpan SmtcCallTimeout=TimeSpan.FromMilliseconds(1000);
    private static readonly TimeSpan SmtcCommandTimeout=TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan ArtworkTimeout=TimeSpan.FromMilliseconds(1500);
    public static readonly TimeSpan SeekAnchorLifetime=TimeSpan.FromSeconds(3);
    public event Action? Changed;
    public Task Initialize()=>_initializing??=InitializeCore();
    private async Task InitializeCore(){var manager=await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();if(_disposed)return;_manager=manager;_manager.CurrentSessionChanged+=SessionChanged;_manager.SessionsChanged+=SessionsChanged;Bind(forceRebind:true);}
    private void SessionChanged(GlobalSystemMediaTransportControlsSessionManager sender,CurrentSessionChangedEventArgs args){Bind(forceRebind:true);Changed?.Invoke();}
    private void SessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender,SessionsChangedEventArgs args){Bind(forceRebind:true);Changed?.Invoke();}
    private GlobalSystemMediaTransportControlsSession? SelectSession()
    {
        var manager=_manager;
        if(manager is null)return _session;
        GlobalSystemMediaTransportControlsSession? current=null;
        try{current=manager.GetCurrentSession();}catch{ }
        System.Collections.Generic.IReadOnlyList<GlobalSystemMediaTransportControlsSession>? sessions=null;
        try{sessions=manager.GetSessions();}catch{ }
        if(sessions is null||sessions.Count==0)return current;
        if(current is not null&&!System.Linq.Enumerable.Any(sessions,s=>string.Equals(s.SourceAppUserModelId,current.SourceAppUserModelId,StringComparison.OrdinalIgnoreCase)))
            current=null;
        bool currentPlaying=false;
        try{currentPlaying=current?.GetPlaybackInfo()?.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;}catch{ }
        if(!currentPlaying)
        {
            foreach(var candidate in sessions)
            {
                try{if(candidate.GetPlaybackInfo()?.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)return candidate;}catch{ }
            }
        }
        return current??sessions[0];
    }
    private GlobalSystemMediaTransportControlsSession? Bind(bool forceRebind=false)
    {
        var previous=_session;
        var next=SelectSession();
        string? nextSource=null;
        try{nextSource=next?.SourceAppUserModelId;}catch{next=null;}
        if(previous is null&&next is null)return null;
        bool sameSource=previous is not null&&next is not null&&string.Equals(_boundSource,nextSource,StringComparison.OrdinalIgnoreCase);
        if(sameSource&&!forceRebind)return next;
        if(previous is not null)
        {
            try{previous.MediaPropertiesChanged-=PropertiesChanged;previous.PlaybackInfoChanged-=PlaybackChanged;previous.TimelinePropertiesChanged-=TimelineChanged;}catch{ }
        }
        if(!sameSource)
        {
            _artKey=null;_artwork=null;_previousTrackArtwork=null;_artDirty=false;_artLoading=false;_artAttempts=0;System.Threading.Interlocked.Increment(ref _artLoadVersion);
            _timelineClock=null;_seekAnchor=null;
        }
        _session=next;_boundSource=nextSource;
        if(_session is not null)
        {
            try{_session.MediaPropertiesChanged+=PropertiesChanged;_session.PlaybackInfoChanged+=PlaybackChanged;_session.TimelinePropertiesChanged+=TimelineChanged;}catch{ }
        }
        return _session;
    }
    private void PropertiesChanged(GlobalSystemMediaTransportControlsSession sender,MediaPropertiesChangedEventArgs args){_artDirty=true;Changed?.Invoke();}
    private void PlaybackChanged(GlobalSystemMediaTransportControlsSession sender,PlaybackInfoChangedEventArgs args)=>Changed?.Invoke();
    private void TimelineChanged(GlobalSystemMediaTransportControlsSession sender,TimelinePropertiesChangedEventArgs args)=>Changed?.Invoke();
    public async Task<MediaState?> Read()
    {
        // Always query a fresh session handle from SMTC manager so long-idle / recreated sessions never wedge reads.
        var session=_manager is not null?Bind():_session;
        if(session is null){_timelineClock=null;var pending=await MediaPlayerAdapters.RunningPlayer();_currentSource=pending?.SourceApp;return pending;}
        GlobalSystemMediaTransportControlsSessionMediaProperties? properties;
        GlobalSystemMediaTransportControlsSessionPlaybackInfo? playback;
        string sourceId;
        try
        {
            sourceId=session.SourceAppUserModelId;
            properties=await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(SmtcCallTimeout);
            playback=session.GetPlaybackInfo();
        }
        catch{ResetSession();Bind(forceRebind:true);return null;}
        _currentSource=sourceId;
        // A closing session or a minimal provider can return no properties/playback info at all.
        if(properties is null||playback is null)return null;var controls=playback.Controls;
        string title=properties.Title??"",artist=properties.Artist??"",album=properties.AlbumTitle??"";
        string key=sourceId+"\0"+title+"\0"+artist;
        bool playing=playback.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        if(playing&&!_lastPlaying)Bind(forceRebind:true);
        _lastPlaying=playing;
        if(key!=_artKey)
        {
            if(_artwork is {Length:>0})_previousTrackArtwork=_artwork;
            _artKey=key;_artwork=null;_artDirty=false;_artLoading=false;_artAttempts=0;
            int artVersion=System.Threading.Interlocked.Increment(ref _artLoadVersion);
            if(properties.Thumbnail is {} thumbnail)
            {
                _artLoading=true;_artAttempts=1;
                _ = LoadArtworkAsync(thumbnail,key,artVersion,_previousTrackArtwork);
            }
        }
        else if(_artDirty&&properties.Thumbnail is {} updatedThumbnail)
        {
            _artDirty=false;_artLoading=true;
            int artVersion=System.Threading.Interlocked.Increment(ref _artLoadVersion);
            _ = LoadArtworkAsync(updatedThumbnail,key,artVersion,_previousTrackArtwork);
        }
        else if(_artwork is null&&!_artLoading&&_artAttempts<3&&properties.Thumbnail is {} lateThumbnail)
        {
            _artLoading=true;_artAttempts++;
            int artVersion=System.Threading.Interlocked.Increment(ref _artLoadVersion);
            _ = LoadArtworkAsync(lateThumbnail,key,artVersion,_previousTrackArtwork);
        }
        var timeline=session.GetTimelineProperties();
        double rate=playback.PlaybackRate is >0.05 and <8?playback.PlaybackRate.Value:1;
        // Some players publish no timeline: report an unknown duration (no seeking, no invented progress).
        var duration=timeline is null?TimeSpan.Zero:timeline.EndTime-timeline.StartTime;
        if(duration<TimeSpan.Zero)duration=TimeSpan.Zero;
        var nowUtc=DateTimeOffset.UtcNow;
        double observedAt=System.Diagnostics.Stopwatch.GetTimestamp()/(double)System.Diagnostics.Stopwatch.Frequency;
        var rawPos=timeline is null?TimeSpan.Zero:timeline.Position-timeline.StartTime;
        var lastUpdated=timeline?.LastUpdatedTime??DateTimeOffset.MinValue;
        var position=ResolveTimelinePosition(key,playing,rawPos,duration,rate,lastUpdated,nowUtc,ref _timelineClock);
        if(_seekAnchor is {} anchor){
            var age=nowUtc-anchor.At;
            bool republished=timeline is not null&&timeline.LastUpdatedTime>=anchor.At;
            if(republished||age>SeekAnchorLifetime||anchor.Track!=key)_seekAnchor=null;
            else position=PositionAt(anchor.Target,duration,playing,rate,age.TotalSeconds);
        }
        var playerKind=MediaPlayerAdapters.Identify(sourceId);
        if(playerKind==MediaPlayerKind.AppleMusic&&artist.IndexOf(" — ",StringComparison.Ordinal) is int split&&split>0&&(album.Length==0||album==artist[(split+3)..])){album=artist[(split+3)..];artist=artist[..split];}
        else if(playerKind==MediaPlayerKind.KuGou&&string.IsNullOrWhiteSpace(artist)&&title.IndexOf(" - ",StringComparison.Ordinal) is int kgSplit&&kgSplit>0&&kgSplit+3<title.Length){artist=title[..kgSplit].Trim();title=title[(kgSplit+3)..].Trim();}
        var state=new MediaState(title,artist,playing,controls?.IsPlayPauseToggleEnabled==true,controls?.IsPreviousEnabled==true,controls?.IsNextEnabled==true,_artwork,position,duration,(controls?.IsPlaybackPositionEnabled==true||playerKind==MediaPlayerKind.QqMusic)&&duration>TimeSpan.Zero,rate){Album=album,SourceApp=sourceId,CanShuffle=controls?.IsShuffleEnabled==true,CanRepeat=controls?.IsRepeatEnabled==true,Shuffle=playback.IsShuffleActive,Repeat=playback.AutoRepeatMode,CanDesktopLyrics=MediaPlayerAdapters.HasDesktopLyrics(sourceId),ObservedAt=observedAt};
        if(playerKind==MediaPlayerKind.Netease){
            var native=NeteasePlaybackReader.ReadCached(()=>Changed?.Invoke());
            if(native is not null&&NeteasePlaybackReader.Matches(native,state)){
                bool trustNativePosition=native.Playing==state.Playing||state.Duration<=TimeSpan.Zero;
                double nativeObserved=System.Diagnostics.Stopwatch.GetTimestamp()/(double)System.Diagnostics.Stopwatch.Frequency;
                state=state with{
                    SongId=native.SongId,
                    Album=string.IsNullOrWhiteSpace(state.Album)?native.Album:state.Album,
                    Position=trustNativePosition?native.Position:state.Position,
                    Duration=native.Duration>TimeSpan.Zero?native.Duration:state.Duration,
                    ObservedAt=trustNativePosition?nativeObserved:state.ObservedAt
                };
                state=state with{CanSeek=controls?.IsPlaybackPositionEnabled==true&&state.Duration>TimeSpan.Zero};
            }
        }
        string trackKey=MediaLyricsService.TrackKey(state),lyricKey=MediaLyricsService.Key(state);bool sameTrack=_lyricsTrackKey==trackKey;bool hasWorkingLyrics=sameTrack&&_lyrics is {Instrumental:false}&&(_lyrics.Lines.Count>0||!string.IsNullOrWhiteSpace(_lyrics.Plain));if(!sameTrack){_lyricsTrackKey=trackKey;_lyricsKey=lyricKey;_lyrics=null;int version=System.Threading.Interlocked.Increment(ref _lyricsVersion);if(_lyricsRequested)_ =LoadLyrics(state,version);}else if(_lyricsKey!=lyricKey&&!hasWorkingLyrics){_lyricsKey=lyricKey;if(_lyricsRequested){int version=System.Threading.Interlocked.Increment(ref _lyricsVersion);_ =LoadLyrics(state,version);}}
        return state with{Lyrics=_lyrics};
    }
    private async Task<byte[]?> ReadThumbnailBytesAsync(Windows.Storage.Streams.IRandomAccessStreamReference thumbnail,int version)
    {
        using var stream=await thumbnail.OpenReadAsync().AsTask().WaitAsync(ArtworkTimeout).ConfigureAwait(false);
        if(_disposed||version!=System.Threading.Volatile.Read(ref _artLoadVersion))return null;
        uint size=(uint)Math.Min(stream.Size,2*1024*1024);
        using var input=stream.GetInputStreamAt(0);
        using var reader=new Windows.Storage.Streams.DataReader(input);
        uint count=await reader.LoadAsync(size).AsTask().WaitAsync(ArtworkTimeout).ConfigureAwait(false);
        if(_disposed||version!=System.Threading.Volatile.Read(ref _artLoadVersion))return null;
        var bytes=new byte[count];
        reader.ReadBytes(bytes);
        return bytes;
    }
    private async Task LoadArtworkAsync(Windows.Storage.Streams.IRandomAccessStreamReference thumbnail,string key,int version,byte[]? previousTrackBytes)
    {
        try
        {
            var bytes=await ReadThumbnailBytesAsync(thumbnail,version).ConfigureAwait(false);
            if(bytes is null||_disposed||version!=System.Threading.Volatile.Read(ref _artLoadVersion))return;
            // Many players (NetEase/QQ/KuGou) publish the new track title BEFORE replacing SMTC Thumbnail.
            // If the bytes still equal the previous track's cover, re-poll briefly before accepting (handles both delayed updates and same-album songs).
            if(previousTrackBytes is {Length:>0}&&bytes.AsSpan().SequenceEqual(previousTrackBytes))
            {
                foreach(int delayMs in new[]{220,420,650})
                {
                    await Task.Delay(delayMs).ConfigureAwait(false);
                    if(_disposed||version!=System.Threading.Volatile.Read(ref _artLoadVersion)||_artKey!=key)return;
                    var freshSession=SelectSession();
                    if(freshSession is null)break;
                    var freshProps=await freshSession.TryGetMediaPropertiesAsync().AsTask().WaitAsync(SmtcCallTimeout).ConfigureAwait(false);
                    if(freshProps?.Thumbnail is null)continue;
                    var freshBytes=await ReadThumbnailBytesAsync(freshProps.Thumbnail,version).ConfigureAwait(false);
                    if(freshBytes is {Length:>0}&&!freshBytes.AsSpan().SequenceEqual(previousTrackBytes))
                    {
                        bytes=freshBytes;
                        break;
                    }
                }
            }
            if(_artKey==key&&version==System.Threading.Volatile.Read(ref _artLoadVersion))
            {
                if(_artwork is null||!bytes.AsSpan().SequenceEqual(_artwork))
                {
                    _artwork=bytes;
                    Changed?.Invoke();
                }
            }
        }
        catch(Exception)
        {
            // Cover load failure or timeout must never block track display or playback controls.
        }
        finally
        {
            if(version==System.Threading.Volatile.Read(ref _artLoadVersion))_artLoading=false;
        }
    }
    private void ResetSession()
    {
        if(_session is not null){try{_session.MediaPropertiesChanged-=PropertiesChanged;_session.PlaybackInfoChanged-=PlaybackChanged;_session.TimelinePropertiesChanged-=TimelineChanged;}catch{ }}
        _session=null;_boundSource=null;_artKey=null;_artwork=null;_previousTrackArtwork=null;_artDirty=false;_artLoading=false;_artAttempts=0;_lastPlaying=false;System.Threading.Interlocked.Increment(ref _artLoadVersion);_timelineClock=null;
    }
    private async Task LoadLyrics(MediaState state,int version){var value=await MediaLyricsService.Get(state).ConfigureAwait(false);if(!_disposed&&version==System.Threading.Volatile.Read(ref _lyricsVersion)){_lyrics=value;Changed?.Invoke();}}
    public Task<AudioState?> ReadPlayerVolume(){string? source=_currentSource;return Task.Run(()=>source is null?null:PlayerAudioService.Read(source)?.Audio);}
    public Task SetPlayerVolume(double percent){string source=_currentSource??throw new InvalidOperationException(LocalizedText.Get("没有可控制的播放器。"));return Task.Run(()=>PlayerAudioService.SetVolume(source,percent));}
    public static TimeSpan PositionAt(TimeSpan position,TimeSpan duration,bool playing,double rate,double elapsed)=>TimeSpan.FromSeconds(Math.Clamp(position.TotalSeconds+(playing?Math.Max(0,elapsed)*rate:0),0,Math.Max(0,duration.TotalSeconds)));
    internal static TimeSpan ResolveTimelinePosition(string trackKey,bool playing,TimeSpan rawPos,TimeSpan duration,double rate,DateTimeOffset lastUpdated,DateTimeOffset nowUtc,ref (string Track,bool Playing,TimeSpan RawPos,DateTimeOffset LastUpdated,TimeSpan EffectivePos,DateTimeOffset ObservedUtc)? clock)
    {
        double safeRate=rate is >0.05 and <8?rate:1;
        var clampMax=duration>TimeSpan.Zero?duration:TimeSpan.FromHours(24);
        if(duration<=TimeSpan.Zero&&rawPos<=TimeSpan.Zero&&clock?.Track!=trackKey){clock=(trackKey,playing,rawPos,lastUpdated,TimeSpan.Zero,nowUtc);return TimeSpan.Zero;}
        bool hasStamp=lastUpdated.Year>=2000;
        if(clock is {} prev&&prev.Track==trackKey)
        {
            bool unchanged=prev.RawPos==rawPos&&prev.LastUpdated==lastUpdated;
            // Some players periodically re-emit LastUpdatedTime with a frozen non-zero RawPos while playing.
            bool frozenHeartbeat=playing&&prev.Playing&&rawPos==prev.RawPos&&rawPos>TimeSpan.Zero&&prev.EffectivePos>rawPos+TimeSpan.FromSeconds(1);
            if(unchanged||frozenHeartbeat)
            {
                double step=prev.Playing&&playing?Math.Max(0,(nowUtc-prev.ObservedUtc).TotalSeconds):0;
                var effective=PositionAt(prev.EffectivePos,clampMax,prev.Playing&&playing,safeRate,step);
                clock=(trackKey,playing,rawPos,lastUpdated,effective,nowUtc);
                return effective;
            }
            // Guard against players that advance rawPos without advancing LastUpdatedTime (prevents double-counting elapsed time),
            // and against pause -> resume publishing a tiny rawPos nudge with a stale pre-pause LastUpdatedTime.
            bool staleStamp=hasStamp&&(prev.LastUpdated==lastUpdated||(!prev.Playing&&playing&&lastUpdated<=prev.ObservedUtc));
            if(staleStamp)
            {
                var direct=PositionAt(rawPos,clampMax,false,safeRate,0);
                clock=(trackKey,playing,rawPos,lastUpdated,direct,nowUtc);
                return direct;
            }
        }
        else if(clock is {} prevTrack&&prevTrack.Track!=trackKey&&hasStamp&&lastUpdated<=prevTrack.LastUpdated)
        {
            // Track metadata switched before the player published the new track's TimelineProperties:
            // avoid carrying over the previous track's position/timestamp.
            var startPos=rawPos==prevTrack.RawPos&&rawPos>TimeSpan.FromSeconds(1)?TimeSpan.Zero:rawPos;
            var direct=PositionAt(startPos,clampMax,false,safeRate,0);
            clock=(trackKey,playing,rawPos,lastUpdated,direct,nowUtc);
            return direct;
        }
        double elapsed=playing&&hasStamp?Math.Max(0,(nowUtc-lastUpdated).TotalSeconds):0;
        var synced=PositionAt(rawPos,clampMax,playing,safeRate,elapsed);
        clock=(trackKey,playing,rawPos,lastUpdated,synced,nowUtc);
        return synced;
    }
    public async Task Command(string command)
    {
        if(command=="request-lyrics"){_lyricsRequested=true;var state=await Read();if(state is not null){MediaLyricsService.ClearError(state);_ =LoadLyrics(state,System.Threading.Interlocked.Increment(ref _lyricsVersion));}return;}
        if(command=="lyrics"){MediaPlayerAdapters.DesktopLyrics(_currentSource??"");return;}
        // Always grab a fresh live session handle so idle/recreated players respond immediately.
        var session=(_manager is not null?Bind(forceRebind:true):_session)??throw new InvalidOperationException(LocalizedText.Get("没有支持系统媒体控制的播放器。"));
        var info=session.GetPlaybackInfo();
        if(command is "previous" or "next"){_timelineClock=null;_seekAnchor=null;}
        bool result=command switch{
            "previous"=>await session.TrySkipPreviousAsync().AsTask().WaitAsync(SmtcCommandTimeout),
            "next"=>await session.TrySkipNextAsync().AsTask().WaitAsync(SmtcCommandTimeout),
            "toggle" or "play"=>await session.TryTogglePlayPauseAsync().AsTask().WaitAsync(SmtcCommandTimeout),
            "shuffle"=>await session.TryChangeShuffleActiveAsync(info.IsShuffleActive!=true).AsTask().WaitAsync(SmtcCommandTimeout),
            "repeat"=>await session.TryChangeAutoRepeatModeAsync(info.AutoRepeatMode==Windows.Media.MediaPlaybackAutoRepeatMode.None?Windows.Media.MediaPlaybackAutoRepeatMode.List:Windows.Media.MediaPlaybackAutoRepeatMode.None).AsTask().WaitAsync(SmtcCommandTimeout),
            _=>throw new ArgumentException("Unknown media command",nameof(command))
        };
        if(!result)throw new InvalidOperationException(LocalizedText.Get("播放器拒绝了此控制操作。"));
    }
    public static bool? ReadFocus()=>ApiInformation.IsTypePresent("Windows.UI.Shell.FocusSessionManager")&&FocusSessionManager.IsSupported?FocusSessionManager.GetDefault().IsFocusActive:null;
    public async Task Seek(TimeSpan position)
    {
        var session=(_manager is not null?Bind():_session)??throw new InvalidOperationException(LocalizedText.Get("没有正在播放的媒体。"));
        var timeline=session.GetTimelineProperties();var start=timeline?.StartTime??TimeSpan.Zero;
        var duration=timeline is null?TimeSpan.Zero:timeline.EndTime-start;
        if(duration<=TimeSpan.Zero&&MediaPlayerAdapters.Identify(session.SourceAppUserModelId)==MediaPlayerKind.Netease){var native=await NeteasePlaybackReader.Read();var current=await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(SmtcCallTimeout);if(native is not null&&native.Title==current?.Title)duration=native.Duration;}
        if(duration<=TimeSpan.Zero)throw new InvalidOperationException(LocalizedText.Get("播放器未提供可跳转的时间线。"));
        position=TimeSpan.FromTicks(Math.Clamp(position.Ticks,0,duration.Ticks));
        bool accepted=await session.TryChangePlaybackPositionAsync((position+start).Ticks).AsTask().WaitAsync(SmtcCommandTimeout);
        if(MediaPlayerAdapters.Identify(session.SourceAppUserModelId)==MediaPlayerKind.QqMusic)accepted=await Task.Run(()=>MediaPlayerAdapters.SeekQq(position))||accepted;
        if(!accepted)throw new InvalidOperationException(LocalizedText.Get("播放器不支持跳转。"));
        var properties=await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(SmtcCallTimeout);
        _seekAnchor=(position,DateTimeOffset.UtcNow,session.SourceAppUserModelId+"\0"+properties?.Title+"\0"+properties?.Artist);
    }
    public void Dispose(){_disposed=true;System.Threading.Interlocked.Increment(ref _lyricsVersion);if(_manager is not null){_manager.CurrentSessionChanged-=SessionChanged;_manager.SessionsChanged-=SessionsChanged;}if(_session is not null){_session.MediaPropertiesChanged-=PropertiesChanged;_session.PlaybackInfoChanged-=PlaybackChanged;_session.TimelinePropertiesChanged-=TimelineChanged;}_session=null;_manager=null;_artwork=null;}
}
