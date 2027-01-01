using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using DockForWindows.Services;
using MediaState=DockForWindows.Services.MediaState;

namespace DockForWindows.Views;

public sealed partial class DockWindow
{
    private readonly MediaControlService _dockMusicMedia=new();private DockMusicPlayer? _dockMusic;private MediaState? _dockMusicState;
    private static readonly TimeSpan MusicPollPlayingInterval = TimeSpan.FromMilliseconds(500), MusicPollIdleInterval = TimeSpan.FromMilliseconds(2500);
    private readonly DispatcherTimer _musicPoll=new(DispatcherPriority.Background){Interval=MusicPollIdleInterval};private bool _musicReading,_musicAgain,_musicDisposed,_musicVolumeWriting,_musicWasPlaying;private double _musicVolumeDelta,_dockMusicObserved,_dockLyricsRetryAt,_musicReadStartedAt;private string? _musicVolumeApp,_dockLyricsRequested;private int _dockLyricsRetries,_musicBurstVersion;
    private double MusicLayoutReserve=>_dockMusic?.Allocated==true?Math.Max(0,_dockMusic.FullLength-_dockMusic.LayoutLength):0;
    private static readonly System.Windows.Media.RadialGradientBrush MusicSpillFalloff=CreateMusicSpillFalloff();
    private static readonly System.Windows.Media.BitmapCache MusicSpillCache=CreateMusicSpillCache();
    private static System.Windows.Media.RadialGradientBrush CreateMusicSpillFalloff(){var b=new System.Windows.Media.RadialGradientBrush{GradientStops=new System.Windows.Media.GradientStopCollection{new(System.Windows.Media.Colors.White,0),new(System.Windows.Media.Color.FromArgb(148,255,255,255),.38),new(System.Windows.Media.Color.FromArgb(38,255,255,255),.72),new(System.Windows.Media.Colors.Transparent,.96),new(System.Windows.Media.Colors.Transparent,1)},RadiusX=.49,RadiusY=.50};b.Freeze();return b;}
    private static System.Windows.Media.BitmapCache CreateMusicSpillCache(){var c=new System.Windows.Media.BitmapCache{EnableClearType=false,RenderAtScale=1,SnapsToDevicePixels=false};c.Freeze();return c;}
    private System.Windows.Controls.Canvas? _musicLightHost;
    private System.Windows.Shapes.Rectangle? _musicLightRect;
    private Rect _musicLightLastBounds;
    private System.Windows.Controls.Canvas CreateMusicLightHost()
    {
        var host=new System.Windows.Controls.Canvas{IsHitTestVisible=false,Visibility=Visibility.Collapsed};
        var rect=new System.Windows.Shapes.Rectangle{IsHitTestVisible=false,OpacityMask=MusicSpillFalloff,CacheMode=MusicSpillCache,Opacity=0};
        host.Children.Add(rect);
        _musicLightHost=host;_musicLightRect=rect;
        _surface.OutlineChanged+=outline=>{SyncMusicLightHostGeometry(outline);UpdateMusicLightBounds();};
        return host;
    }
    private void SyncMusicLightHostGeometry(System.Windows.Media.Geometry? outline)
    {
        if(_musicLightHost is null)return;
        _musicLightHost.Width=_surface.Width;_musicLightHost.Height=_surface.Height;
        _musicLightHost.HorizontalAlignment=_surface.HorizontalAlignment;_musicLightHost.VerticalAlignment=_surface.VerticalAlignment;
        _musicLightHost.Margin=_surface.Margin;
        _musicLightHost.Clip=outline;
    }
    private void UpdateMusicLightBounds()
    {
        if(_musicLightHost is null||_musicLightRect is null||_dockMusic is null||!_dockMusic.IsLoaded||!_surface.IsLoaded||_dockMusic.FindCommonVisualAncestor(_surface) is null)return;
        var bounds=_dockMusic.LightBounds(_surface);
        if(bounds.IsEmpty)return;
        bounds.Inflate(44,24);
        if(Math.Abs(bounds.X-_musicLightLastBounds.X)<.5&&Math.Abs(bounds.Y-_musicLightLastBounds.Y)<.5&&Math.Abs(bounds.Width-_musicLightLastBounds.Width)<.5&&Math.Abs(bounds.Height-_musicLightLastBounds.Height)<.5)return;
        _musicLightLastBounds=bounds;
        System.Windows.Controls.Canvas.SetLeft(_musicLightRect,bounds.X);
        System.Windows.Controls.Canvas.SetTop(_musicLightRect,bounds.Y);
        _musicLightRect.Width=Math.Max(0,bounds.Width);
        _musicLightRect.Height=Math.Max(0,bounds.Height);
    }
    private void UpdateMusicLight()
    {
        if(_musicLightHost is null||_musicLightRect is null)return;
        bool visible=_dockMusic is not null&&_dockMusic.LightAmount>.001&&_dockMusic.IsLoaded&&_surface.IsLoaded&&!_surface.ClassicMaterial&&(_surface.UseGlass||_surface.UseFrosted);
        if(!visible)
        {
            if(_musicLightHost.Visibility!=Visibility.Collapsed){_musicLightRect.Opacity=0;_musicLightHost.Visibility=Visibility.Collapsed;}
            return;
        }
        if(_musicLightHost.Visibility!=Visibility.Visible){SyncMusicLightHostGeometry(_surface.OutlineGeometry);UpdateMusicLightBounds();_musicLightHost.Visibility=Visibility.Visible;}
        var brush=_dockMusic!.LightBrush;
        if(!ReferenceEquals(_musicLightRect.Fill,brush))_musicLightRect.Fill=brush;
        double dynamic=Math.Pow(Math.Clamp(_dockMusic.LightAmount,0,1),1.15);
        double lightBoost=1.0+.75*Math.Clamp(_dockMusic.LightFactor,0,1);
        double gain=(_surface.UseFrosted?.48:.46*Math.Max(.48,_surface.GlassOpacity))*lightBoost;
        double opacity=Math.Min(.96,dynamic*gain);
        if(Math.Abs(_musicLightRect.Opacity-opacity)>.006)_musicLightRect.Opacity=opacity;
    }
    private void InitializeDockMusic()
    {
        _dockMusicMedia.Changed+=DockMusicChanged;_musicPoll.Tick+=async(_,_)=>await ReadDockMusic();
        Loaded+=async(_,_)=>{try{await _dockMusicMedia.Initialize();if(!_musicDisposed){await ReadDockMusic();_musicPoll.Start();}}catch(Exception ex){if(!_musicDisposed)_model.LogDiagnostic(LocalizedText.Get("程序坞音乐接入"),ex);}};
        Closed+=(_,_)=>{_musicDisposed=true;_musicPoll.Stop();_dockMusicMedia.Changed-=DockMusicChanged;_dockMusicMedia.Dispose();_dockMusic?.Dispose();};
    }
    private void DockMusicChanged(){if(!_musicDisposed&&!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(DispatcherPriority.Normal,async()=>await ReadDockMusic());}
    private void EnsureDockLyricsRequested(bool retryOnError=false)
    {
        if(!ViewSettings.ShowDockMusicLyrics||_musicDisposed||_dockMusicState is null||_dockMusicState.IsPending)return;
        string key=MediaLyricsService.TrackKey(_dockMusicState);
        if(_dockLyricsRequested!=key){_dockLyricsRequested=key;_dockLyricsRetries=0;_dockLyricsRetryAt=0;_ = RequestDockLyrics();return;}
        bool missing=_dockMusicState.Lyrics is null;
        bool hasError=!string.IsNullOrWhiteSpace(_dockMusicState.Lyrics?.Error);
        double now=ControlMotion.Now;
        if(retryOnError&&(missing||hasError)){
            _dockLyricsRetryAt=now+5;
            _ = RequestDockLyrics();
        }else if(hasError&&_dockMusicState.Playing&&_dockLyricsRetries<2&&now>=_dockLyricsRetryAt){
            _dockLyricsRetries++;_dockLyricsRetryAt=now+5;
            _ = RequestDockLyrics();
        }
    }
    private async Task RequestDockLyrics()
    {
        try{await _dockMusicMedia.Command("request-lyrics");}
        catch(Exception ex){if(!_musicDisposed)_model.LogDiagnostic(LocalizedText.Get("读取程序坞歌词"),ex);}
    }
    private async Task ExecuteDockMusicCommand(string command)
    {
        var before=_dockMusicState;
        string? beforeKey=before is null?null:MediaLyricsService.TrackKey(before)+"\0"+before.SourceApp;
        bool beforePlaying=before?.Playing==true;
        // Optimistic immediate UI response on Play/Pause so clicks never feel sluggish.
        if(command is "toggle" or "play"&&before is not null)
        {
            var optimistic=before with{Playing=!before.Playing};
            _dockMusicState=optimistic;
            _dockMusicObserved=ControlMotion.Now;
            _dockMusic?.Update(optimistic,_dockMusicObserved);
        }
        try
        {
            await _dockMusicMedia.Command(command);
        }
        catch
        {
            await ReadDockMusic();
            throw;
        }
        await ReadDockMusic();
        // Players often publish new track metadata or playback status 80-400ms after accepting a command.
        int burst=++_musicBurstVersion;
        _ = PollAfterCommandAsync(command,beforeKey,beforePlaying,burst);
    }
    private async Task PollAfterCommandAsync(string command,string? beforeKey,bool beforePlaying,int burst)
    {
        foreach(int delayMs in new[]{90,220,450,750})
        {
            await Task.Delay(delayMs);
            if(_musicDisposed||burst!=_musicBurstVersion)return;
            await ReadDockMusic();
            var current=_dockMusicState;
            string? currentKey=current is null?null:MediaLyricsService.TrackKey(current)+"\0"+current.SourceApp;
            if(command is "next" or "previous"&&currentKey!=beforeKey)return;
            if(command is "toggle" or "play"&&current is not null&&current.Playing!=beforePlaying)return;
        }
    }
    private async Task ReadDockMusic()
    {
        if(_musicDisposed)return;
        double started=ControlMotion.Now;
        if(_musicReading&&started-_musicReadStartedAt<1.5){_musicAgain=true;return;}
        _musicReading=true;_musicReadStartedAt=started;
        try{
            // Run WinRT SMTC queries off the UI thread so cross-process RuntimeBroker RPCs never hitch Dock rendering.
            var state=await Task.Run(()=>_dockMusicMedia.Read());if(_musicDisposed)return;
            _dockMusicObserved=state is {ObservedAt:>0}?state.ObservedAt:ControlMotion.Now;
            bool resumed=!_musicWasPlaying&&state?.Playing==true;
            _musicWasPlaying=state?.Playing==true;
            var desiredInterval=_musicWasPlaying?MusicPollPlayingInterval:MusicPollIdleInterval;
            if(_musicPoll.Interval!=desiredInterval)_musicPoll.Interval=desiredInterval;
            bool structural=state is not null&&_dockMusic?.Parent is null;_dockMusicState=state;
            EnsureDockLyricsRequested(retryOnError:resumed);
            if(structural)Rebuild();else _dockMusic?.Update(state,_dockMusicObserved);
            _dockMusic?.SetHostActive(!_hidden);
        }catch(Exception ex){if(!_musicDisposed){_dockMusicState=null;_dockMusic?.Update(null);_model.LogDiagnostic(LocalizedText.Get("读取程序坞音乐"),ex);}}
        finally{if(_musicReadStartedAt==started)_musicReading=false;if(_musicAgain&&!_musicDisposed){_musicAgain=false;_ =ReadDockMusic();}}
    }
    private void AttachDockMusic()
    {
        if(_dockMusicState is null&&_dockMusic?.Allocated!=true)return;
        if(_dockMusic is null){
            _dockMusic=new DockMusicPlayer(ExecuteDockMusicCommand,ChangeDockMusicVolume,OpenDockMusicDetails,error=>_model.LogDiagnostic(LocalizedText.Get("程序坞播放器"),error));
            _dockMusic.LengthChanged+=()=>{DockStrip.SetMainLength(_dockMusic,_dockMusic.LayoutLength);UpdateMusicLightBounds();};
            _dockMusic.SizeChanged+=(_,_)=>UpdateMusicLightBounds();
            _dockMusic.Collapsed+=()=>{if(!_musicDisposed&&_dockMusicState is null)Rebuild();};DockStrip.SetIsMagnifiable(_dockMusic,false);
            _dockMusic.MouseEnter+=(_,_)=>CloseWindowPreviews();
            _dockMusic.LightChanged+=UpdateMusicLight;
        }
        EnsureDockLyricsRequested();
        _dockMusic.Configure(ViewSettings.IconSize,_strip.Vertical,ViewSettings.Animations&&!_palette.ReducedMotion,_palette.CornerRadius,DockSurface.SmoothCornerExponent(_palette.CornerRadius),ViewSettings.ShowDockMusicLyrics);_dockMusic.SetBackdropLuminance(_surface.EffectiveBackdropLuminance);_strip.Children.Add(_dockMusic);DockStrip.SetMainLength(_dockMusic,_dockMusic.LayoutLength);_dockMusic.Update(_dockMusicState,_dockMusicObserved);
    }
    private void SyncDockMusicLyricsSetting()
    {
        EnsureDockLyricsRequested(retryOnError:true);
        _dockMusic?.SetShowLyrics(ViewSettings.ShowDockMusicLyrics);
    }
    private void OpenDockMusicDetails(){}
    private async void ChangeDockMusicVolume(int delta)
    {
        if(_dockMusicState is null)return;
        string source=_dockMusicState.SourceApp;
        if(_musicVolumeApp!=source){_musicVolumeDelta=0;_musicVolumeApp=source;}
        _musicVolumeDelta+=delta/120d*2;if(_musicVolumeWriting)return;_musicVolumeWriting=true;
        try{
            while(!_musicDisposed&&_musicVolumeDelta!=0&&_dockMusicState is not null){
                source=_dockMusicState.SourceApp;var audio=await _dockMusicMedia.ReadPlayerVolume();
                if(source!=_dockMusicState?.SourceApp||source!=_musicVolumeApp){_musicVolumeDelta=0;break;}
                if(audio is null)throw new InvalidOperationException(LocalizedText.Get("播放器尚未建立可控制的音频会话。"));
                double value=Math.Clamp(audio.Volume+_musicVolumeDelta,0,100);_musicVolumeDelta=0;await _dockMusicMedia.SetPlayerVolume(value);
                if(_dockMusic is not null)_dockMusic.ToolTip=LocalizedText.Get("播放器音量")+$" · {value:0}%";
                await Task.Delay(24);
            }
        }catch(Exception ex){_musicVolumeDelta=0;if(!_musicDisposed){if(_dockMusic is not null)_dockMusic.ToolTip=ex.Message;_model.LogDiagnostic(LocalizedText.Get("程序坞播放器音量"),ex);}}
        finally{_musicVolumeWriting=false;}
    }
}
