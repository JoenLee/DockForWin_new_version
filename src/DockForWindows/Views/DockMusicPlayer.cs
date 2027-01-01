using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using DockForWindows.Services;
using MediaState=DockForWindows.Services.MediaState;

namespace DockForWindows.Views;

internal sealed class DockMusicPlayer : FrameworkElement,IDisposable
{
    private const double IdleCollapseSeconds=20,TrackIntroSeconds=3.5;
    private static readonly SolidColorBrush LyricInk=Freeze(new SolidColorBrush(Color.FromArgb(250,255,255,255)));
    private static readonly SolidColorBrush IntroTitleInk=Freeze(new SolidColorBrush(Color.FromArgb(245,255,255,255)));
    private static readonly SolidColorBrush IntroArtistInk=Freeze(new SolidColorBrush(Color.FromArgb(196,255,255,255)));
    private static readonly DropShadowEffect IntroContrastShadow=Freeze(new DropShadowEffect{Color=Color.FromRgb(8,10,16),BlurRadius=6,ShadowDepth=.8,Direction=270,Opacity=.68,RenderingBias=RenderingBias.Performance});
    private static T Freeze<T>(T value)where T:Freezable{value.Freeze();return value;}
    internal static readonly DependencyProperty OpenProgressProperty=DependencyProperty.Register(nameof(OpenProgress),typeof(double),typeof(DockMusicPlayer),new FrameworkPropertyMetadata(0d,(o,_)=>((DockMusicPlayer)o).ProgressChanged()));
    internal static readonly DependencyProperty LyricsProgressProperty=DependencyProperty.Register(nameof(LyricsProgress),typeof(double),typeof(DockMusicPlayer),new FrameworkPropertyMetadata(0d,(o,_)=>((DockMusicPlayer)o).LyricsProgressChanged()));
    internal static readonly DependencyProperty LightFactorProperty=DependencyProperty.Register(nameof(LightFactor),typeof(double),typeof(DockMusicPlayer),new FrameworkPropertyMetadata(0d,(o,_)=>((DockMusicPlayer)o).LightFactorChanged()));
    internal double OpenProgress=>(double)GetValue(OpenProgressProperty);
    internal double LyricsProgress=>(double)GetValue(LyricsProgressProperty);
    internal double LightFactor=>(double)GetValue(LightFactorProperty);
    private double CompactLength=204,LyricsExtraWidth=155;
    internal double FullLength=>CompactLength+LyricsExtraWidth;
    internal double LayoutLength=>(CompactLength+LyricsExtraWidth*Math.Clamp(LyricsProgress,0,1))*Math.Clamp(OpenProgress,0,1);
    internal bool Allocated=>_present||OpenProgress>.001;
    internal bool IsAnimating=>_rendering;
    internal static readonly DependencyProperty PulseProperty=DependencyProperty.Register("Pulse",typeof(double),typeof(DockMusicPlayer),new PropertyMetadata(0d,(o,e)=>{var player=(DockMusicPlayer)o;player._halo.Opacity=(double)e.NewValue;player._innerHalo.Opacity=(double)e.NewValue;player.LightChanged?.Invoke();}));
    private Brush? _blendedLightBrush;
    internal Brush? LightBrush=>_blendedLightBrush??_halo.Stroke;
    internal double LightAmount=>_halo.MeanLevel*(double)GetValue(PulseProperty)*Math.Clamp(OpenProgress,0,1)*(1+.45*Math.Clamp(LyricsProgress,0,1));
    internal Rect LightBounds(Visual relative)=>_card.TransformToVisual(relative).TransformBounds(new Rect(_card.RenderSize));
    private readonly MusicHalo _halo=new(){IsHitTestVisible=false,Stroke=Brushes.White,Opacity=0};
    private readonly MusicInnerHalo _innerHalo;
    private readonly Grid _rotation=new(),_card=new(){ClipToBounds=true,Background=Brushes.Transparent},_leftSlot=new(){HorizontalAlignment=HorizontalAlignment.Left},_lyricsHost=new(){HorizontalAlignment=HorizontalAlignment.Left,ClipToBounds=true,IsHitTestVisible=false,Opacity=0};
    private readonly ScaleTransform _collapse=new(0,1);
    private readonly MusicAmbience _ambience=new();private readonly MusicWaveAurora _waveAurora=new(){IsHitTestVisible=false};private readonly Image _cover=new(){Stretch=Stretch.UniformToFill,Opacity=0,IsHitTestVisible=false,HorizontalAlignment=HorizontalAlignment.Left};
    private readonly MusicWaveView _wave=new();private readonly SingingLyricLine _lyricsLine=new(){MaxLines=2,LeftAlign=false,LineSpacing=2,HorizontalInset=10,UnsungAlpha=.44,BreathingMotion=true,ClipToBounds=false,FontWeight=FontWeights.Bold,Foreground=LyricInk,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};
    private readonly TextBlock _introTitle=new(){Foreground=IntroTitleInk,FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap};
    private readonly TextBlock _introArtist=new(){Foreground=IntroArtistInk,FontWeight=FontWeights.Normal,TextAlignment=TextAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap,Margin=new Thickness(0,1,0,0),Visibility=Visibility.Collapsed};
    private readonly StackPanel _trackIntro=new(){Orientation=Orientation.Vertical,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,10,0),Opacity=0,IsHitTestVisible=false,Effect=IntroContrastShadow};
    private readonly StackPanel _controls=new(){Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0),Opacity=0,IsHitTestVisible=false};
    private readonly Button _previous,_play,_next;
    private readonly Func<string,Task> _command;private readonly Action<int> _volume;private readonly Action _details;private readonly Action<Exception> _error;
    private MediaState? _state;private MusicAudioWaveform? _audio;private bool _present,_vertical,_animate=true,_hovered,_rendering,_hostActive=true,_disposed,_showLyrics,_lyricsExpanded,_hadTrack,_showingIntro,_wasPlaying;private bool? _playingIcon;private double _iconSize=50,_last,_phase,_lyricsObserved,_lyricsTickAccum,_lastPlayingAt=-1000,_trackIntroUntil=-1000,_cornerRadius=80,_cornerExponent;private int _artVersion;private byte[]? _artBytes;
    private readonly float[] _samples=new float[21],_levels=new float[21],_glowLevels=new float[21];private readonly VisualCollection _children;
    private Brush _ink=Brushes.White;private string? _audioError,_lyricTrackKey;private double _pulse,_glowFloor,_sampleScale=.18,_targetLightFactor,_appliedPaletteLight=-1,_appliedAuroraLight=-1;private bool _lightInitialized;private Color[] _paletteColors={Color.FromRgb(30,96,116),Color.FromRgb(64,81,143),Color.FromRgb(111,64,126)};
    internal event Action? LightChanged;
    internal event Action? LengthChanged,Collapsed;
    internal DockMusicPlayer(Func<string,Task> command,Action<int> volume,Action details,Action<Exception> error)
    {
        _command=command;_volume=volume;_details=details;_error=error;Focusable=true;Cursor=Cursors.Hand;
        _innerHalo=new MusicInnerHalo(_halo){IsHitTestVisible=false,Opacity=0};
        _halo.VisualChanged+=()=>_innerHalo.Sync();
        _card.RenderTransform=_collapse;_card.RenderTransformOrigin=new Point(.5,.5);
        _card.Children.Add(_ambience);_card.Children.Add(_waveAurora);_card.Children.Add(_cover);_card.Children.Add(_innerHalo);
        _leftSlot.Children.Add(_wave);
        var fade=new LinearGradientBrush(Colors.Black,Colors.Transparent,new Point(0,0),new Point(1,0));fade.Freeze();_cover.OpacityMask=fade;
        _previous=Transport("previous","Previous",LocalizedText.Get("上一首"));_play=Transport("toggle","Play",LocalizedText.Get("播放或暂停"));_next=Transport("next","Next",LocalizedText.Get("下一首"));
        _controls.Children.Add(_previous);_controls.Children.Add(_play);_controls.Children.Add(_next);_leftSlot.Children.Add(_controls);
        _card.Children.Add(_leftSlot);
        _trackIntro.Children.Add(_introTitle);_trackIntro.Children.Add(_introArtist);
        _lyricsHost.Children.Add(_lyricsLine);_lyricsHost.Children.Add(_trackIntro);_card.Children.Add(_lyricsHost);
        _halo.RenderTransform=_collapse;_halo.RenderTransformOrigin=new Point(.5,.5);
        _rotation.Children.Add(_halo);_rotation.Children.Add(_card);_children=new VisualCollection(this){_rotation};AddLogicalChild(_rotation);
        MouseEnter+=(_,_)=>SetHovered(true);MouseLeave+=(_,_)=>SetHovered(false);GotKeyboardFocus+=(_,_)=>{if(Keyboard.IsKeyDown(Key.Tab))SetHovered(true);};LostKeyboardFocus+=(_,_)=>{if(!IsMouseOver)SetHovered(false);};
        PreviewMouseWheel+=(_,e)=>{if(_state is null)return;_volume(e.Delta);e.Handled=true;};
        MouseLeftButtonUp+=(_,e)=>{if(e.Handled)return;_details();e.Handled=true;};
        Loaded+=(_,_)=>SyncActivity();Unloaded+=(_,_)=>StopActivity();IsVisibleChanged+=(_,_)=>SyncActivity();
        AutomationProperties.SetAutomationId(this,"dock-music-player");AutomationProperties.SetName(this,LocalizedText.Get("音乐播放器"));
    }
    protected override int VisualChildrenCount=>1;
    protected override AutomationPeer OnCreateAutomationPeer()=>new PlayerPeer(this);
    private sealed class PlayerPeer(DockMusicPlayer owner):FrameworkElementAutomationPeer(owner){protected override string GetClassNameCore()=>nameof(DockMusicPlayer);protected override AutomationControlType GetAutomationControlTypeCore()=>AutomationControlType.Group;}
    protected override Visual GetVisualChild(int index)=>index==0?_rotation:throw new ArgumentOutOfRangeException(nameof(index));
    internal void Configure(double iconSize,bool vertical,bool animate,double radius=80,double exponent=0,bool showLyrics=false)
    {
        _iconSize=iconSize;CompactLength=(iconSize*3.8+12)*.66;LyricsExtraWidth=Math.Round(iconSize*3.1);_vertical=vertical;_animate=animate;_showLyrics=showLyrics;_cornerRadius=radius;_cornerExponent=exponent;
        double compactCard=CompactLength-12;
        _card.Height=iconSize+8;_cover.Width=_cover.Height=_card.Height;_rotation.LayoutTransform=vertical?new RotateTransform(90):Transform.Identity;
        _leftSlot.Width=compactCard;_leftSlot.Height=_card.Height;
        // Start slightly before the rightmost spectrum bar so the soft left fade-in touches the spectrum's right edge seamlessly.
        _waveAurora.SetLyricsStart(Math.Max(0,compactCard*.86-12));
        _lyricsHost.Margin=new Thickness(Math.Max(0,compactCard-8),2,8,2);_lyricsHost.Width=Math.Max(48,LyricsExtraWidth);_lyricsHost.Height=Math.Max(24,_card.Height-4);
        _lyricsLine.Width=_lyricsHost.Width;
        _lyricsLine.FontSize=Math.Clamp(Math.Floor((_card.Height-10)/3.35),12,14.5);
        _introTitle.FontSize=Math.Clamp(Math.Floor((_card.Height-10)/3.55),11.5,13.5);
        _introArtist.FontSize=Math.Clamp(Math.Floor((_card.Height-10)/4.25),10,11.5);
        _wave.Margin=new Thickness(8,6,8,6);
        foreach(var button in new[]{_previous,_play,_next}){double side=Math.Min(24,Math.Max(14,iconSize-26));button.Width=button.Height=side;button.LayoutTransform=vertical?new RotateTransform(-90):Transform.Identity;}
        if(!animate)ControlMotion.Stop(this,OpenProgressProperty,_present?1:0);
        ApplyCardMetrics();RefreshLyrics();InvalidateMeasure();LengthChanged?.Invoke();SyncActivity();
    }
    internal void SetCorners(double radius,double exponent){_cornerRadius=radius;_cornerExponent=exponent;ApplyCardGeometry();}
    private void ApplyCardMetrics()
    {
        double p=Math.Clamp(LyricsProgress,0,1);
        double lf=Math.Clamp(LightFactor,0,1);
        double width=Math.Max(1,CompactLength-12+LyricsExtraWidth*p);
        _card.Width=width;_halo.Width=width+MusicHalo.HaloPad*2;_halo.Height=_card.Height+MusicHalo.HaloPad*2;_halo.Margin=new Thickness(-MusicHalo.HaloPad);_halo.Intensity=(1+.55*p)*(1+.42*lf);
        _innerHalo.Width=width+MusicHalo.HaloPad*2;_innerHalo.Height=_card.Height+MusicHalo.HaloPad*2;_innerHalo.Margin=new Thickness(-MusicHalo.HaloPad);
        _lyricsHost.Opacity=p;_waveAurora.SetReveal(p);_ambience.SetParticleDarken(p);
        ApplyCardGeometry();
        _rotation.InvalidateMeasure();
        _rotation.InvalidateArrange();
    }
    private void ApplyCardGeometry(){if(_card.Width<=0||_card.Height<=0)return;_card.Clip=DockSurface.CreateGeometry(new Size(_card.Width,_card.Height),_cornerRadius,exponent:_cornerExponent);_halo.Data=_card.Clip;}
    internal void Update(MediaState? state,double? observedAt=null)
    {
        bool next=state is not null;_state=state;_lyricsObserved=observedAt is >0?observedAt.Value:ControlMotion.Now;
        if(next){_previous.IsEnabled=state!.CanPrevious;_play.IsEnabled=state.CanPlay;_next.IsEnabled=state.CanNext;if(_playingIcon!=state.Playing){_playingIcon=state.Playing;_play.Content=Glyph(state.Playing?"Pause":"Play");}ToolTip=state.Title+(state.Artist.Length>0?" · "+state.Artist:"");
            if(!ReferenceEquals(_artBytes,state.Artwork)){_artBytes=state.Artwork;_ =UpdateArtwork(state.Artwork,++_artVersion);}
        }
        if(_present!=next){_present=next;if(!_animate)ControlMotion.Stop(this,OpenProgressProperty,next?1:0);else ControlMotion.To(this,OpenProgressProperty,next?1:0,speed:1.5,completed:()=>{if(!_present&&OpenProgress<.002)Collapsed?.Invoke();});if(!_animate&&!next)Collapsed?.Invoke();}
        else if(next&&OpenProgress<.99){if(!_animate)ControlMotion.Stop(this,OpenProgressProperty,1);else ControlMotion.To(this,OpenProgressProperty,1,speed:1.5);}
        if(state?.Playing!=true){Array.Clear(_levels);Array.Clear(_glowLevels);_wave.SetLevels(_levels);}
        RefreshLyrics();SyncActivity();
    }
    internal void SetShowLyrics(bool showLyrics){if(_showLyrics==showLyrics)return;_showLyrics=showLyrics;RefreshLyrics();}
    internal void SetHostActive(bool active){_hostActive=active;SyncActivity();}
    private void ProgressChanged(){_collapse.ScaleX=Math.Clamp(OpenProgress,0,1);InvalidateMeasure();LengthChanged?.Invoke();LightChanged?.Invoke();}
    private void LyricsProgressChanged(){ApplyCardMetrics();InvalidateMeasure();LengthChanged?.Invoke();LightChanged?.Invoke();}
    private void SetShowingIntro(bool showIntro,bool restartFade=false)
    {
        bool animate=_animate&&SystemParameters.ClientAreaAnimation;
        if(_showingIntro==showIntro){
            if(showIntro&&restartFade){
                if(animate){ControlMotion.Stop(_trackIntro,OpacityProperty,0);ControlMotion.To(_trackIntro,OpacityProperty,1,speed:2.2);}
                else ControlMotion.Stop(_trackIntro,OpacityProperty,1);
            }
            return;
        }
        _showingIntro=showIntro;
        if(animate){
            ControlMotion.To(_trackIntro,OpacityProperty,showIntro?1:0,speed:2.2);
            ControlMotion.To(_lyricsLine,OpacityProperty,showIntro?0:1,speed:2.2);
        }else{
            ControlMotion.Stop(_trackIntro,OpacityProperty,showIntro?1:0);
            ControlMotion.Stop(_lyricsLine,OpacityProperty,showIntro?0:1);
        }
    }
    private void RefreshLyrics()
    {
        var media=_state;var lyrics=media?.Lyrics;LyricLine? line=null;string? text=null;double at=0;double? end=null;
        double now=ControlMotion.Now;
        string? trackKey=media is null?null:MediaLyricsService.TrackKey(media)+"\n"+media.SourceApp;
        bool hasTrackInfo=media is {IsPending:false}&&!string.IsNullOrWhiteSpace(media.Title);
        bool hasTrackLyrics=lyrics is {Instrumental:false}&&(lyrics.Lines.Count>0||!string.IsNullOrWhiteSpace(lyrics.Plain));
        bool isPlaying=media?.Playing==true;
        // Detect waking back up after being paused/idle long enough to collapse, BEFORE overwriting _lastPlayingAt.
        bool resumedFromIdle=!_wasPlaying&&isPlaying&&(now-_lastPlayingAt>=IdleCollapseSeconds);
        bool trackChanged=false;
        if(media is null){
            _lyricTrackKey=null;_hadTrack=false;_wasPlaying=false;_trackIntroUntil=-1000;
            _lyricsLine.Update(null,"",0,false);
        }else if(!media.IsPending&&trackKey!=_lyricTrackKey){
            bool switched=_hadTrack;
            _lyricTrackKey=trackKey;
            if(hasTrackInfo)_hadTrack=true;
            _lyricsLine.Update(null,"",0,false);
            if(hasTrackInfo&&(switched||media.Position<TimeSpan.FromSeconds(5)||(isPlaying&&!hasTrackLyrics))){
                _trackIntroUntil=now+TrackIntroSeconds;
                trackChanged=true;
            }else{
                _trackIntroUntil=-1000;
            }
        }else if(hasTrackInfo&&resumedFromIdle){
            _trackIntroUntil=now+TrackIntroSeconds;
            trackChanged=true;
        }
        if(hasTrackInfo){
            string title=media!.Title.Trim(),artist=media.Artist.Trim();
            if(_introTitle.Text!=title)_introTitle.Text=title;
            if(_introArtist.Text!=artist)_introArtist.Text=artist;
            _introArtist.Visibility=artist.Length>0?Visibility.Visible:Visibility.Collapsed;
        }
        if(isPlaying)_lastPlayingAt=now;
        _wasPlaying=isPlaying;
        bool recentlyPlayed=now-_lastPlayingAt<IdleCollapseSeconds;
        bool beforeFirstLyric=false;
        bool expanded=false;
        if(_showLyrics&&_present&&media is {IsPending:false}){
            if(hasTrackLyrics&&(media.Playing||recentlyPlayed)){
                expanded=true;
                if(lyrics!.Lines.Count>0){
                    var effectiveDuration=media.Duration>TimeSpan.Zero?media.Duration:lyrics.Lines[^1].At+TimeSpan.FromSeconds(10);
                    at=MediaControlService.PositionAt(media.Position,effectiveDuration,media.Playing,media.PlaybackRate,now-_lyricsObserved).TotalMilliseconds;
                    int lo=0,hi=lyrics.Lines.Count-1,index=-1;
                    while(lo<=hi){int mid=lo+(hi-lo)/2;if(lyrics.Lines[mid].At.TotalMilliseconds<=at){index=mid;lo=mid+1;}else hi=mid-1;}
                    while(index>=0&&string.IsNullOrWhiteSpace(lyrics.Lines[index].Text))index--;
                    if(index>=0){
                        line=lyrics.Lines[index];
                        end=line.End?.TotalMilliseconds??(index+1<lyrics.Lines.Count?lyrics.Lines[index+1].At.TotalMilliseconds:effectiveDuration.TotalMilliseconds);
                        text=line.Text;
                    }else{
                        beforeFirstLyric=true;
                    }
                }else if(!string.IsNullOrWhiteSpace(lyrics.Plain)){
                    foreach(var part in lyrics.Plain.Split('\n')){if(!string.IsNullOrWhiteSpace(part)){text=part.Trim();break;}}
                }
            }else if(_lyricsExpanded&&recentlyPlayed&&(lyrics is null||!media.Playing)){
                // Keep the placeholder steady while paused briefly or fetching lyrics after a track change.
                expanded=true;
            }
        }
        bool showIntro=_showLyrics&&_present&&hasTrackInfo&&(media!.Playing||recentlyPlayed)&&(now<_trackIntroUntil||beforeFirstLyric);
        if(showIntro)expanded=true;
        if(expanded&&!showIntro&&!string.IsNullOrWhiteSpace(text))
            _lyricsLine.Update(line,text!,at,_animate&&SystemParameters.ClientAreaAnimation,end);
        SetShowingIntro(showIntro,trackChanged);
        if(_lyricsExpanded!=expanded){
            _lyricsExpanded=expanded;
            if(!_animate)ControlMotion.Stop(this,LyricsProgressProperty,expanded?1:0);
            else ControlMotion.To(this,LyricsProgressProperty,expanded?1:0,speed:1.05,damping:.98);
        }
    }
    protected override Size MeasureOverride(Size available){_rotation.InvalidateMeasure();_rotation.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));return _vertical?new Size(_iconSize+12,LayoutLength):new Size(LayoutLength,_iconSize+12);}
    protected override Size ArrangeOverride(Size size){double rw=_vertical?_card.Height:_card.Width,rh=_vertical?_card.Width:_card.Height;if(!double.IsFinite(rw)||rw<=0)rw=_rotation.DesiredSize.Width;if(!double.IsFinite(rh)||rh<=0)rh=_rotation.DesiredSize.Height;double x=_vertical?6+(_iconSize-rw)/2:(size.Width-rw)/2;double y=_vertical?(size.Height-rh)/2:3+(_iconSize-rh)/2;_rotation.Arrange(new Rect(x,y,rw,rh));return size;}
    private Button Transport(string command,string glyph,string name)
    {
        var chrome=new FrameworkElementFactory(typeof(Border));chrome.SetValue(Border.BackgroundProperty,Brushes.Transparent);
        var content=new FrameworkElementFactory(typeof(ContentPresenter));content.SetBinding(ContentPresenter.ContentProperty,new Binding("Content"){RelativeSource=RelativeSource.TemplatedParent});content.SetValue(HorizontalAlignmentProperty,HorizontalAlignment.Center);content.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);chrome.AppendChild(content);
        var template=new ControlTemplate(typeof(Button)){VisualTree=chrome};var disabled=new Trigger{Property=IsEnabledProperty,Value=false};disabled.Setters.Add(new Setter(OpacityProperty,.3));template.Triggers.Add(disabled);
        var button=new Button{Content=Glyph(glyph),Template=template,Margin=new Thickness(4,0,4,0),ToolTip=name,Focusable=true};AutomationProperties.SetName(button,name);AutomationProperties.SetAutomationId(button,"dock-music-"+command);
        button.Click+=async(_,e)=>{e.Handled=true;try{await _command(command);}catch(Exception ex){Report(ex);}};
        var scale=new ScaleTransform(1,1);button.RenderTransform=scale;button.RenderTransformOrigin=new Point(.5,.5);void Hover(double value){foreach(var property in new[]{ScaleTransform.ScaleXProperty,ScaleTransform.ScaleYProperty}){if(_animate)ControlMotion.To(scale,property,value,speed:2.4);else ControlMotion.Stop(scale,property,value);}}
        button.MouseEnter+=(_,_)=>Hover(1.1);button.MouseLeave+=(_,_)=>Hover(1);return button;
    }
    private ControlCenterIcon Glyph(string name)=>new(name){Width=13,Height=14,Brush=_ink,IsHitTestVisible=false};
    internal void SetHovered(bool hovered)
    {
        _hovered=hovered;_controls.IsHitTestVisible=hovered;KeyboardNavigation.SetTabNavigation(_controls,hovered?KeyboardNavigationMode.Continue:KeyboardNavigationMode.None);
        foreach(var (element,opacity) in new (UIElement,double)[]{(_wave,hovered?0:1),(_controls,hovered?1:0)}){if(_animate)ControlMotion.To(element,OpacityProperty,opacity,speed:1.8);else ControlMotion.Stop(element,OpacityProperty,opacity);}
    }
    internal void SetBackdropLuminance(double luminance)
    {
        double t=Math.Clamp((luminance-.24)/.60,0,1);
        double target=t*t*(3-2*t);
        if(!_lightInitialized){
            _lightInitialized=true;_targetLightFactor=target;
            ControlMotion.Stop(this,LightFactorProperty,target);
            LightFactorChanged();
            return;
        }
        if(Math.Abs(target-_targetLightFactor)<.004)return;
        _targetLightFactor=target;
        if(_animate&&!_disposed&&IsLoaded&&SystemParameters.ClientAreaAnimation)
            ControlMotion.To(this,LightFactorProperty,target,speed:1.05);
        else
            ControlMotion.Stop(this,LightFactorProperty,target);
    }
    private void LightFactorChanged()
    {
        double lf=Math.Clamp(LightFactor,0,1);
        double p=Math.Clamp(LyricsProgress,0,1);
        _halo.Intensity=(1+.55*p)*(1+.42*lf);
        _halo.LightBoost=lf;
        _waveAurora.SetLightFactor(lf);
        _ambience.SetLightFactor(lf);
        _wave.SetLightFactor(lf);
        _lyricsLine.BackdropLightFactor=lf;
        if(Math.Abs(lf-_appliedPaletteLight)>=.04)ApplyAdaptivePalette(paletteChanged:false,updateHeavy:Math.Abs(lf-_appliedAuroraLight)>=.08);
        else LightChanged?.Invoke();
    }
    private void ApplyAdaptivePalette(bool paletteChanged=true,bool updateHeavy=true)
    {
        double lf=Math.Clamp(LightFactor,0,1);
        _appliedPaletteLight=lf;
        var e0=MusicArtwork.Emission(_paletteColors[0]);var e1=MusicArtwork.Emission(_paletteColors[1]);var e2=MusicArtwork.Emission(_paletteColors[2]);
        var r0=MusicArtwork.RichEmission(_paletteColors[0]);var r1=MusicArtwork.RichEmission(_paletteColors[1]);var r2=MusicArtwork.RichEmission(_paletteColors[2]);
        var c0=MusicArtwork.LerpColor(e0,r0,lf);var c1=MusicArtwork.LerpColor(e1,r1,lf);var c2=MusicArtwork.LerpColor(e2,r2,lf);
        var blended=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0),GradientStops=new GradientStopCollection{new(c0,0),new(c1,.5),new(c2,1)}};blended.Freeze();
        _blendedLightBrush=blended;
        if(paletteChanged){
            var emission=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0),GradientStops=new GradientStopCollection{new(e0,0),new(e1,.5),new(e2,1)}};emission.Freeze();
            var rich=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0),GradientStops=new GradientStopCollection{new(r0,0),new(r1,.5),new(r2,1)}};rich.Freeze();
            _halo.Stroke=emission;
            _halo.RichStroke=rich;
        }
        if(paletteChanged||updateHeavy){
            _appliedAuroraLight=lf;
            _waveAurora.SetColors(c0,c1,c2);
            _lyricsLine.SetStrokeGlowBrush(blended);
        }
        _wave.SetPalette(c0,c1,c2);_wave.SetGlowBrush(blended);
        LightChanged?.Invoke();
    }
    private async Task UpdateArtwork(byte[]? bytes,int version)
    {
        try{var decoded=await Task.Run(()=>MusicArtwork.Decode(bytes));if(_disposed||version!=_artVersion)return;_cover.Source=decoded.Image;_paletteColors=decoded.Colors;_ambience.SetPalette(decoded.Colors);_lyricsLine.Foreground=LyricInk;_ink=Brushes.White;ApplyAdaptivePalette();foreach(var button in new[]{_previous,_play,_next})if(button.Content is ControlCenterIcon icon)icon.Brush=_ink;}catch(Exception ex){if(!_disposed&&version==_artVersion){_cover.Source=null;_paletteColors=MusicArtwork.Decode(null).Colors;_ambience.SetPalette(_paletteColors);ApplyAdaptivePalette();_lyricsLine.Foreground=LyricInk;Report(ex);}}
    }
    private void SyncActivity()
    {
        bool run=IsLoaded&&IsVisible&&_hostActive&&_present&&_state?.Playing==true&&_animate&&!_disposed;
        if(run){_audio??=new MusicAudioWaveform();_audio.SetSource(_state!.SourceApp);if(!_rendering){_pulse=0;_halo.ResetPulse();_lyricsLine.StrokeGlowLevel=_halo.MeanLevel;ControlMotion.Stop(this,PulseProperty,1);_last=ControlMotion.Now;CompositionTarget.Rendering+=Frame;_rendering=true;}}
        else StopActivity();
    }
    private void StopActivity(){if(_rendering){CompositionTarget.Rendering-=Frame;_rendering=false;}_audio?.Dispose();_audio=null;Array.Clear(_glowLevels);_pulse=0;_glowFloor=0;_sampleScale=.18;_lyricsLine.StrokeGlowLevel=.22;_waveAurora.SetIdle();if((double)GetValue(PulseProperty)>0){if(!_disposed&&IsLoaded&&IsVisible&&_hostActive&&_animate)ControlMotion.To(this,PulseProperty,0,speed:1.8);else ControlMotion.Stop(this,PulseProperty,0);}}
    private void Frame(object? sender,EventArgs e)
    {
        double now=ControlMotion.Now,dt=Math.Clamp(now-_last,0,.05);if(dt<1d/36)return;_last=now;_phase+=dt;
        _audio?.CopyTo(_samples);
        double rawPeak=0;
        for(int i=0;i<_samples.Length;i++)if(_samples[i]>rawPeak)rawPeak=_samples[i];
        // Moderate rolling peak keeps quiet playback lively without flattening song sections.
        if(rawPeak>.001)_sampleScale+=(Math.Max(.08,rawPeak)-_sampleScale)*(1-Math.Exp(-dt*(rawPeak>_sampleScale?2.2:.22)));
        else _sampleScale+=(.18-_sampleScale)*(1-Math.Exp(-dt*.4));
        double normDiv=Math.Max(.08,_sampleScale);
        double glowEnergy=0,glowPeak=0;
        for(int i=0;i<_levels.Length;i++){
            double norm=Math.Clamp(_samples[i]/normDiv,0,1.2);
            double weight=i<5?1.08:i<12?1.0:.92;
            float target=(float)Math.Clamp(Math.Pow(Math.Clamp(norm*weight,0,1),1.15),0,1);
            _levels[i]+=(target-_levels[i])*(float)(1-Math.Exp(-dt*(target>_levels[i]?20:7.5)));
            float glowTarget=(float)(Math.Min(1,Math.Log(1+_samples[i]*18)/Math.Log(19)*1.18));
            _glowLevels[i]+=(glowTarget-_glowLevels[i])*(float)(1-Math.Exp(-dt*(glowTarget>_glowLevels[i]?18:7)));
            glowEnergy+=_glowLevels[i];
            if(_glowLevels[i]>glowPeak)glowPeak=_glowLevels[i];
        }
        _wave.SetLevels(_levels);_ambience.Tick(_phase,glowEnergy/_glowLevels.Length);
        UpdateGlow(glowEnergy/_glowLevels.Length,glowPeak,dt);
        if(_showLyrics){
            _lyricsTickAccum+=dt;
            if(_lyricsTickAccum>=1d/30){_lyricsTickAccum=0;RefreshLyrics();}
        }
        if(_audio?.Error!=_audioError){_audioError=_audio?.Error;ToolTip=(_state?.Title??"")+(_audioError is null?"":"\n"+_audioError);}
    }
    internal void UpdateGlow(double mean,double peak,double dt){dt=Math.Clamp(dt,0,.05);double energy=Math.Clamp(mean*2+peak*.7,0,1);_glowFloor+=(energy-_glowFloor)*(1-Math.Exp(-dt*.9));double target=Math.Clamp(energy*.12+Math.Max(0,energy-_glowFloor)*5.5,0,1);_pulse+=(target-_pulse)*(1-Math.Exp(-dt*(target>_pulse?6:3.5)));_halo.UpdatePulse(_pulse,dt);_wave.SetGlowLevel(_halo.MeanLevel);_waveAurora.Step(dt,_levels,_pulse,_halo.MeanLevel);_lyricsLine.StrokeGlowLevel=_halo.MeanLevel;if((double)GetValue(PulseProperty)!=1)ControlMotion.Stop(this,PulseProperty,1);else LightChanged?.Invoke();}
    private void Report(Exception ex){ToolTip=ex.Message;_error(ex);}
    public void Dispose(){if(_disposed)return;_disposed=true;++_artVersion;StopActivity();_audio?.Dispose();ControlMotion.Stop(this,OpenProgressProperty,0);ControlMotion.Stop(this,LyricsProgressProperty,0);ControlMotion.Stop(this,LightFactorProperty,0);ControlMotion.Stop(_trackIntro,OpacityProperty,0);ControlMotion.Stop(_lyricsLine,OpacityProperty,1);}
}

internal sealed class MusicWaveAurora : FrameworkElement
{
    private const int Nodes=11,ParticleCount=220,AlphaTiers=7,RibbonSteps=18,LutSteps=24;
    private struct DustParticle
    {
        public double U,V,Z,Scatter,Speed,BaseRadius,TwinklePhase,TwinkleFreq,DriftPhase,Jitter;
        public byte Kind,ColorBias; // Kind: 0 = wave-following stardust, 1 = wider fast-fading diffuse dust
    }
    private Color _c0=Color.FromRgb(80,210,235),_c1=Color.FromRgb(135,165,255),_c2=Color.FromRgb(225,135,250);
    private readonly BitmapSource[] _nebulaSprites=new BitmapSource[Nodes];
    private readonly LinearGradientBrush[] _ribbonVeil=new LinearGradientBrush[3],_ribbonCore=new LinearGradientBrush[3];
    // Pre-baked 20x20 frozen Pbgra32 soft Gaussian bokeh sprites: [colorSlot 0..3, soft 0..1, alphaTier 0..6].
    // Drawn as hardware-accelerated textured quads (0 vector tessellation, 0 PushOpacity, 0 per-frame allocations).
    private readonly BitmapSource[,,] _bokeh=new BitmapSource[4,2,AlphaTiers];
    private readonly DustParticle[] _particles=new DustParticle[ParticleCount];
    private readonly double[] _slowBands=new double[Nodes];
    private readonly Point[] _ribTop=new Point[RibbonSteps],_ribBot=new Point[RibbonSteps],_veilTop=new Point[RibbonSteps],_veilBot=new Point[RibbonSteps];
    private readonly double[] _lutSy=new double[LutSteps],_lutHalfH=new double[LutSteps],_lutRot=new double[LutSteps],_lutFastRot=new double[LutSteps],_lutAmp=new double[LutSteps];
    private readonly StreamGeometry[] _cachedVeilGeos=new StreamGeometry[3],_cachedCoreGeos=new StreamGeometry[3];
    private double _lyricsStartX=120,_reveal,_phaseA=.45,_phaseB=1.85,_phaseFast=0.95,_phaseC=.90,_beatGlow=.22,_dustTime,_renderAccum,_paletteLum=.5,_lightFactor;
    internal MusicWaveAurora()
    {
        IsHitTestVisible=false;
        Array.Fill(_slowBands,.18);
        InitParticles();
        RebuildBrushes();
    }
    private void InitParticles()
    {
        uint state=0x6A09E667u;
        double Next(){state^=state<<13;state^=state>>17;state^=state<<5;return (state&0x00FFFFFFu)/(double)0x01000000u;}
        const double Golden=0.61803398875;
        for(int i=0;i<ParticleCount;i++)
        {
            bool ambient=i%5==0;
            // Stratified U + Golden-ratio 3D cylindrical cross-section (V, Z) so particles stay evenly dispersed
            // with minimal overlapping clumps and smoothly invert top <-> bottom without ever collapsing into a line.
            double u=(i+.15+.70*Next())/ParticleCount;
            double theta=(i*Golden*Math.PI*2.0)+(Next()-.5)*.35;
            double rad=ambient?(0.55+0.65*Next()):(0.35+0.65*Math.Sqrt(Next()));
            double v=Math.Cos(theta)*rad;
            double z=Math.Sin(theta)*rad;
            double scatter=(Next()+Next()-1.0);
            _particles[i]=new DustParticle
            {
                U=u,
                V=v,
                Z=z,
                Scatter=scatter,
                Speed=.026+Next()*.058,
                BaseRadius=ambient?(.95+Next()*1.10):(.68+Math.Pow(Next(),1.8)*.95),
                TwinklePhase=Next()*Math.PI*2,
                TwinkleFreq=1.9+Next()*3.8,
                DriftPhase=Next()*Math.PI*2,
                Jitter=(Next()*2.0-1.0),
                Kind=(byte)(ambient?1:0),
                ColorBias=(byte)(i%3)
            };
        }
    }
    internal void SetLyricsStart(double startX)
    {
        if(Math.Abs(_lyricsStartX-startX)<.5)return;
        _lyricsStartX=startX;
        InvalidateVisual();
    }
    internal void SetReveal(double reveal)
    {
        reveal=Math.Clamp(reveal,0,1);
        if(Math.Abs(_reveal-reveal)<.005)return;
        _reveal=reveal;
        InvalidateVisual();
    }
    internal void SetLightFactor(double factor)
    {
        factor=Math.Clamp(factor,0,1);
        if(Math.Abs(_lightFactor-factor)<.005)return;
        _lightFactor=factor;
        InvalidateVisual();
    }
    internal void SetColors(Color c0,Color c1,Color c2)
    {
        if(c0==_c0&&c1==_c1&&c2==_c2)return;
        _c0=c0;_c1=c1;_c2=c2;
        RebuildBrushes();
        InvalidateVisual();
    }
    private static LinearGradientBrush MakeRibbonBrush(Color a,Color b,Color c,byte peakAlpha)
    {
        var br=new LinearGradientBrush
        {
            StartPoint=new Point(0,.5),
            EndPoint=new Point(1,.5),
            GradientStops=new GradientStopCollection
            {
                new(Color.FromArgb(0,a.R,a.G,a.B),0),
                new(Color.FromArgb((byte)(peakAlpha*.45),a.R,a.G,a.B),.16),
                new(Color.FromArgb(peakAlpha,b.R,b.G,b.B),.52),
                new(Color.FromArgb((byte)(peakAlpha*.72),c.R,c.G,c.B),.84),
                new(Color.FromArgb(0,c.R,c.G,c.B),1)
            }
        };
        br.Freeze();
        return br;
    }
    private static StreamGeometry BuildRibbonGeometry(Point[] top,Point[] bot)
    {
        var geo=new StreamGeometry();
        using(var ctx=geo.Open())
        {
            ctx.BeginFigure(top[0],isFilled:true,isClosed:true);
            for(int i=1;i<top.Length;i++)ctx.LineTo(top[i],isStroked:false,isSmoothJoin:true);
            for(int i=bot.Length-1;i>=0;i--)ctx.LineTo(bot[i],isStroked:false,isSmoothJoin:true);
        }
        geo.Freeze();
        return geo;
    }
    private static BitmapSource CreateNebulaSprite(Color c,int size=32)
    {
        double half=(size-1)*.5;
        var pixels=new byte[size*size*4];
        for(int y=0;y<size;y++)
        {
            double dy=(y-half)/half;
            for(int x=0;x<size;x++)
            {
                double dx=(x-half)/half;
                double r=Math.Sqrt(dx*dx+dy*dy);
                if(r>=1.0)continue;
                double a;
                if(r<.35)a=152/255d+(84-152)/255d*(r/.35);
                else if(r<.68)a=84/255d+(30-84)/255d*((r-.35)/.33);
                else a=30/255d*(1.0-(r-.68)/.32);
                a=Math.Clamp(a,0,1);
                int idx=(y*size+x)*4;
                pixels[idx+0]=(byte)Math.Clamp(Math.Round(c.B*a),0,255);
                pixels[idx+1]=(byte)Math.Clamp(Math.Round(c.G*a),0,255);
                pixels[idx+2]=(byte)Math.Clamp(Math.Round(c.R*a),0,255);
                pixels[idx+3]=(byte)Math.Clamp(Math.Round(a*255),0,255);
            }
        }
        var bmp=BitmapSource.Create(size,size,96,96,PixelFormats.Pbgra32,null,pixels,size*4);
        bmp.Freeze();
        return bmp;
    }
    private static BitmapSource CreateBokehSprite(Color c,bool soft,double alphaScale,int size=20)
    {
        double half=(size-1)*.5;
        var pixels=new byte[size*size*4];
        for(int y=0;y<size;y++)
        {
            double dy=(y-half)/half;
            for(int x=0;x<size;x++)
            {
                double dx=(x-half)/half;
                double r2=dx*dx+dy*dy;
                if(r2>=1.0)continue;
                double edge=1.0-r2;
                edge*=edge;
                // Soft glowing stardust mote with a rich outer halo skirt and sparkling luminous pinpoint center.
                double profile=soft
                    ? Math.Clamp(Math.Exp(-r2*2.0)*.92+Math.Exp(-r2*.95)*.36,0,1)*edge
                    : Math.Clamp(Math.Exp(-r2*6.5)*.96+Math.Exp(-r2*1.65)*.60,0,1)*edge;
                double a=Math.Clamp(profile*alphaScale,0,1);
                double hot=soft?Math.Exp(-r2*5.8)*.16:Math.Exp(-r2*10.2)*.48;
                double cr=c.R+(255-c.R)*hot;
                double cg=c.G+(255-c.G)*hot;
                double cb=c.B+(255-c.B)*hot;
                int idx=(y*size+x)*4;
                pixels[idx+0]=(byte)Math.Clamp(Math.Round(cb*a),0,255);
                pixels[idx+1]=(byte)Math.Clamp(Math.Round(cg*a),0,255);
                pixels[idx+2]=(byte)Math.Clamp(Math.Round(cr*a),0,255);
                pixels[idx+3]=(byte)Math.Clamp(Math.Round(a*255),0,255);
            }
        }
        var bmp=BitmapSource.Create(size,size,96,96,PixelFormats.Pbgra32,null,pixels,size*4);
        bmp.Freeze();
        return bmp;
    }
    private static double RelativeLum(Color c)=>(.2126*c.R+.7152*c.G+.0722*c.B)/255d;
    private void RebuildBrushes()
    {
        _paletteLum=(RelativeLum(_c0)+RelativeLum(_c1)+RelativeLum(_c2))/3.0;
        for(int i=0;i<Nodes;i++)
        {
            double t=i/(double)(Nodes-1);
            Color nc=t<.5
                ? MusicArtwork.LerpColor(_c0,_c1,t*2)
                : MusicArtwork.LerpColor(_c1,_c2,(t-.5)*2);
            Color ncLift=MusicArtwork.LerpColor(nc,Colors.White,.14);
            _nebulaSprites[i]=CreateNebulaSprite(ncLift);
        }

        // Pre-bake 3 tapered silk wave ribbon brushes (soft veil + luminous core) with smooth zero-alpha end fades.
        Color[] triad={_c0,_c1,_c2};
        for(int w=0;w<3;w++)
        {
            Color ca=MusicArtwork.LerpColor(triad[w],Colors.White,.16);
            Color cb=MusicArtwork.LerpColor(triad[(w+1)%3],Colors.White,.24);
            Color cc=MusicArtwork.LerpColor(triad[(w+2)%3],Colors.White,.16);
            _ribbonVeil[w]=MakeRibbonBrush(ca,cb,cc,96);
            _ribbonCore[w]=MakeRibbonBrush(
                MusicArtwork.LerpColor(ca,Colors.White,.22),
                MusicArtwork.LerpColor(cb,Colors.White,.30),
                MusicArtwork.LerpColor(cc,Colors.White,.20),
                148);
        }

        // Luminous album-tinted stardust palette + brighter glowing pastel center slot (no harsh white stripe).
        Color[] slots=
        {
            MusicArtwork.LerpColor(_c0,Colors.White,.36),
            MusicArtwork.LerpColor(_c1,Colors.White,.34),
            MusicArtwork.LerpColor(_c2,Colors.White,.34),
            MusicArtwork.LerpColor(_c1,Colors.White,.58)
        };
        double[] alphaLevels={.06,.16,.30,.48,.68,.86,1.00};
        for(int s=0;s<4;s++)
            for(int soft=0;soft<2;soft++)
                for(int a=0;a<AlphaTiers;a++)
                    _bokeh[s,soft,a]=CreateBokehSprite(slots[s],soft==1,alphaLevels[a]);
    }
    internal void SetIdle()
    {
        Array.Fill(_slowBands,.16);
        _beatGlow=.18;
        InvalidateVisual();
    }
    internal void Step(double dt,float[] spectrumLevels,double pulse,double haloMean)
    {
        dt=Math.Clamp(dt,0,.05);
        int active=Math.Min(17,spectrumLevels.Length);
        if(active>0)
        {
            for(int i=0;i<Nodes;i++)
            {
                double center=i/(double)(Nodes-1)*(active-1);
                int idx0=Math.Clamp((int)Math.Floor(center),0,active-1);
                int idx1=Math.Clamp(idx0+1,0,active-1);
                int idxPrev=Math.Clamp(idx0-1,0,active-1);
                double sample=(spectrumLevels[idxPrev]*.25+spectrumLevels[idx0]*.50+spectrumLevels[idx1]*.25);
                double target=Math.Clamp(.12+sample*.78+pulse*.12,0,1);
                double rate=target>_slowBands[i]?3.2:1.4;
                _slowBands[i]+=(target-_slowBands[i])*(1-Math.Exp(-dt*rate));
            }
        }
        double beatTarget=Math.Clamp(Math.Max(haloMean,pulse*.92),0,1);
        double beatRate=beatTarget>_beatGlow?8.5:3.8;
        _beatGlow+=(beatTarget-_beatGlow)*(1-Math.Exp(-dt*beatRate));
        _phaseA+=dt*(.74+.42*_beatGlow);
        _phaseB+=dt*(.52+.30*_beatGlow);
        // Third wave advances moderately faster than the other two for livelier layered rhythm without feeling frantic.
        _phaseFast+=dt*(.94+.50*_beatGlow);
        _phaseC+=dt*(.34+.18*_beatGlow);
        _dustTime+=dt;
        double driftBoost=1.0+.65*_beatGlow;
        for(int i=0;i<ParticleCount;i++)
        {
            ref var pt=ref _particles[i];
            double waveSpeedMul=pt.ColorBias==2?1.38:1.0;
            pt.U+=dt*pt.Speed*driftBoost*waveSpeedMul;
            if(pt.U>1.0)pt.U-=1.0;
        }
        _renderAccum+=dt;
        if(_renderAccum>=1d/30){_renderAccum=0;InvalidateVisual();}
    }
    private static double QuinticSmooth(double t)
    {
        t=Math.Clamp(t,0,1);
        return t*t*t*(t*(t*6-15)+10);
    }
    private double SampleBand(double u)
    {
        double f=Math.Clamp(u,0,1)*(Nodes-1);
        int i0=(int)Math.Floor(f);
        int i1=Math.Min(Nodes-1,i0+1);
        return _slowBands[i0]+(_slowBands[i1]-_slowBands[i0])*(f-i0);
    }
    private void EvaluateWaves(double u,double h,out double spineY,out double waveHalfH,out double rotAngle,out double fastRotAngle,out double amp)
    {
        double bandA=SampleBand(u);
        double bandB=SampleBand(1.0-u);
        amp=.5*(bandA+bandB);
        double midY=h*.5;
        double s=u-.50;
        // Compact, cohesive multi-direction spine centered around midY with generous breathing room from top/bottom borders.
        double spineAmp=h*(.055+.055*amp+.030*_beatGlow);
        spineY=midY
            +Math.Sin(s*3.2+_phaseA)*spineAmp
            +Math.Cos(s*2.1-_phaseC)*(spineAmp*.40);

        // Continuous 3D twist rotation angles: Waves 1 & 2 glide calmly while Wave 3 travels moderately faster.
        rotAngle=s*3.4-_phaseB;
        fastRotAngle=s*3.8-_phaseFast;
        waveHalfH=h*(.15+.075*amp+.045*_beatGlow);
    }
    protected override void OnRender(DrawingContext dc)
    {
        if(_reveal<=.01)return;
        double w=RenderSize.Width,h=RenderSize.Height;
        double spanW=w-_lyricsStartX;
        if(spanW<8||h<8)return;
        double beatPow=Math.Pow(_beatGlow,.80);
        // Smooth climax boost that layers extra radiant halo intensity on top during strong beats / chorus peaks.
        double climax=Math.Pow(Math.Clamp((_beatGlow-.42)/.58,0,1),1.45);
        // Smoothly enrich & brighten all aurora waves and particles as desktop backdrop transitions from dark to light.
        double lightBoost=1.0+.46*_lightFactor;
        double lightSpread=1.0+.14*_lightFactor;
        double beatLum=(.62+.68*beatPow+.34*climax)*(1.0+.38*_lightFactor);
        // Gently tame bright white/silver background wave glare so white lyrics stay sharp and separated instead of washing out.
        double whiteGlareT=Math.Clamp((_paletteLum-.66)/.30,0,1);
        whiteGlareT=whiteGlareT*whiteGlareT*(3-2*whiteGlareT);
        double waveGlareGuard=1.0-.42*whiteGlareT;

        // Pre-sample the wave spine and twist angles into a compact lookup table once per frame
        // so all ribbon points and 220 particles interpolate in O(1) instead of running ~400 trig loops/frame.
        for(int sIdx=0;sIdx<LutSteps;sIdx++)
        {
            double u=sIdx/(double)(LutSteps-1);
            EvaluateWaves(u,h,out _lutSy[sIdx],out _lutHalfH[sIdx],out _lutRot[sIdx],out _lutFastRot[sIdx],out _lutAmp[sIdx]);
        }
        void SampleWaveLut(double u,out double sy,out double halfH,out double rot,out double fastRot,out double amp)
        {
            double f=Math.Clamp(u,0,1)*(LutSteps-1);
            int i0=(int)f;
            int i1=i0<LutSteps-1?i0+1:i0;
            double frac=f-i0;
            sy=_lutSy[i0]+(_lutSy[i1]-_lutSy[i0])*frac;
            halfH=_lutHalfH[i0]+(_lutHalfH[i1]-_lutHalfH[i0])*frac;
            rot=_lutRot[i0]+(_lutRot[i1]-_lutRot[i0])*frac;
            fastRot=_lutFastRot[i0]+(_lutFastRot[i1]-_lutFastRot[i0])*frac;
            amp=_lutAmp[i0]+(_lutAmp[i1]-_lutAmp[i0])*frac;
        }

        // Pass 1: Three 120-degree phase-separated beat-reactive colorful diffuse wave halos drawn as pre-baked Gaussian sprites.
        const double TwoPiThird=Math.PI*2.0/3.0;
        double midY=h*.5,maxOffset=h*.34;
        for(int i=0;i<Nodes;i++)
        {
            double t=i/(double)(Nodes-1);
            double leftFade=QuinticSmooth((t-.02)/.28);
            double rightFade=QuinticSmooth((1.0-t)/.12);
            double feather=Math.Min(leftFade,rightFade);
            if(feather<=.004)continue;
            SampleWaveLut(t,out double sy,out double halfH,out double rot,out double fastRot,out double amp);
            double y1=midY+maxOffset*Math.Tanh(((sy-midY)+Math.Cos(rot)*halfH*.68)/maxOffset);
            double y2=midY+maxOffset*Math.Tanh(((sy-midY)+Math.Cos(rot+TwoPiThird)*halfH*.68)/maxOffset);
            double y3=midY+maxOffset*Math.Tanh(((sy-midY)+Math.Cos(fastRot+TwoPiThird*2.0)*halfH*.68)/maxOffset);
            double x=_lyricsStartX+t*spanW;
            double auraSpread=(1.0+.28*_beatGlow+.18*climax)*lightSpread;
            double rx=spanW*(.16+.09*Math.Sin(t*Math.PI))*auraSpread;
            double ry=h*(.20+.12*amp)*auraSpread;
            double op=Math.Min(1,_reveal*feather*(.34+.48*beatPow+.30*climax)*(.62+.46*amp)*waveGlareGuard*lightBoost);
            dc.PushOpacity(op);
            dc.DrawImage(_nebulaSprites[i],new Rect(x-rx,y1-ry,rx*2,ry*2));
            dc.DrawImage(_nebulaSprites[(i+4)%Nodes],new Rect(x-rx,y2-ry,rx*2,ry*2));
            dc.DrawImage(_nebulaSprites[(i+7)%Nodes],new Rect(x-rx,y3-ry,rx*2,ry*2));
            dc.Pop();
        }

        // Pass 1.5: Three subtly visible, variable-thickness silk wave ribbons tapered to delicate pointed tips at both ends.
        double ribbonVeilOp=Math.Min(1,_reveal*(.24+.34*beatPow+.22*climax)*waveGlareGuard*lightBoost);
        double ribbonCoreOp=Math.Min(1,_reveal*(.20+.36*beatPow+.24*climax)*waveGlareGuard*lightBoost);
        for(int wIdx=0;wIdx<3;wIdx++)
        {
            double phaseT=wIdx==2?_phaseFast:_phaseB;
            double thickFreq=4.8+wIdx*1.55;
            double thickSpeed=.78+wIdx*.28;
            for(int k=0;k<RibbonSteps;k++)
            {
                double t=.02+(k/(double)(RibbonSteps-1))*.96;
                SampleWaveLut(t,out double sy,out double halfH,out double rot,out double fastRot,out double amp);
                double wRot=wIdx==2?(fastRot+TwoPiThird*2.0):(rot+wIdx*TwoPiThird);
                double rawY=(sy-midY)+Math.Cos(wRot)*halfH*.74;
                double cy=midY+maxOffset*Math.Tanh(rawY/maxOffset);
                double x=_lyricsStartX+t*spanW;

                // Pointed taper at both ends (`sin(pi*t)^1.55`) + organic varying thickness along the ribbon.
                double endTaper=Math.Pow(Math.Sin(t*Math.PI),1.55);
                double varThick=.32+.68*(.5+.5*Math.Sin(t*thickFreq-phaseT*thickSpeed+wIdx*2.15));
                double halfT=h*(.036+.028*amp+.018*_beatGlow+.012*climax)*endTaper*varThick;
                double veilT=halfT*2.15;
                _ribTop[k]=new Point(x,cy-halfT);
                _ribBot[k]=new Point(x,cy+halfT);
                _veilTop[k]=new Point(x,cy-veilT);
                _veilBot[k]=new Point(x,cy+veilT);
            }
            _cachedVeilGeos[wIdx]=BuildRibbonGeometry(_veilTop,_veilBot);
            _cachedCoreGeos[wIdx]=BuildRibbonGeometry(_ribTop,_ribBot);
        }
        dc.PushOpacity(ribbonVeilOp);
        for(int wIdx=0;wIdx<3;wIdx++)dc.DrawGeometry(_ribbonVeil[wIdx],null,_cachedVeilGeos[wIdx]);
        dc.Pop();
        dc.PushOpacity(ribbonCoreOp);
        for(int wIdx=0;wIdx<3;wIdx++)dc.DrawGeometry(_ribbonCore[wIdx],null,_cachedCoreGeos[wIdx]);
        dc.Pop();

        // Pass 2: 220 Gaussian-bokeh stardust particles diffusing widely around the 3 tapered waves with rapid distance falloff.
        for(int i=0;i<ParticleCount;i++)
        {
            ref readonly var pt=ref _particles[i];
            double u=pt.U;
            double uFadeLeft=u+pt.Jitter*.045;
            double leftFade=QuinticSmooth((uFadeLeft-.02)/.28);
            double rightFade=QuinticSmooth((1.0-(u+pt.Jitter*.03))/.13);
            double edgeFade=Math.Min(leftFade,rightFade);
            if(edgeFade<=.01)continue;

            SampleWaveLut(u,out double sy,out double halfH,out double rot,out double fastRot,out double amp);
            double waveRot=pt.ColorBias==2?(fastRot+TwoPiThird*2.0):(rot+pt.ColorBias*TwoPiThird);
            double waveCenterY=(sy-midY)+Math.Cos(waveRot)*halfH*.74;
            double depth=Math.Sin(waveRot);
            double endNarrow=.36+.64*Math.Pow(Math.Sin(Math.Clamp(u,0,1)*Math.PI),.85);
            // Wider diffusion outward around each wave ribbon, paired with rapid exponential falloff so outer mist fades quickly.
            double maxSpread=Math.Max(4.0,h*.28);
            double spreadY=(pt.V*halfH*.56+pt.Scatter*h*(pt.Kind==1?.22:.125))*endNarrow;
            double distNorm=Math.Abs(spreadY)/maxSpread;
            double diffuseDecay=Math.Exp(-distNorm*distNorm*4.4);
            double flutter=Math.Sin(_dustTime*1.45+pt.DriftPhase)*(.65+halfH*.03);
            double px=_lyricsStartX+u*spanW+pt.Jitter*1.6;
            // Smooth Tanh vertical cushion keeps peak-amplitude particles cleanly inset from top/bottom pill borders.
            double rawOffset=waveCenterY+spreadY+flutter;
            double py=midY+maxOffset*Math.Tanh(rawOffset/maxOffset);
            if(py<-4||py>h+4)continue;

            double n1=Math.Sin(u*12.5+pt.V*3.0-_dustTime*1.05);
            double n2=Math.Cos(u*8.2-pt.V*3.6+_dustTime*.70);
            double clump=.54+.46*(.5+.5*(n1*n2+.30*Math.Sin(u*19.0+pt.V*1.8)));

            double twinkle=.50+.50*(.5+.5*Math.Sin(_dustTime*pt.TwinkleFreq+pt.TwinklePhase));
            double depthFade=.74+.26*(.5+.5*depth);
            // Smooth center proximity: particles closer to the middle of the lyrics region glow noticeably brighter and grow larger.
            double cdx=(u-.55)/.34;
            double cdy=(py-midY)/(h*.34);
            double centerProx=Math.Exp(-(cdx*cdx+cdy*cdy));
            double baseInt=_reveal*edgeFade*twinkle*clump*depthFade*diffuseDecay*beatLum*(.64+.56*amp);
            double intensity=baseInt*(.68+1.68*centerProx);
            if(intensity<.025)continue;
            int tier=(int)Math.Floor(Math.Clamp(intensity,0,.999)*AlphaTiers);

            double defocus=Math.Clamp(distNorm*.68+(.5-.5*depth)*.36+(pt.Kind==1?.32:0)-centerProx*.22,0,1);
            int soft=defocus>.44?1:0;

            double colorU=Math.Clamp(u+pt.Jitter*.18,0,1);
            int slot;
            if(centerProx>.54&&distNorm<.48)slot=3;
            else if(colorU<.35)slot=pt.ColorBias==2?1:0;
            else if(colorU<.68)slot=pt.ColorBias==0?1:pt.ColorBias;
            else slot=pt.ColorBias==0?1:2;

            double r=pt.BaseRadius*1.08*(soft==1?(1.28+.66*defocus):(.94+.30*defocus))*(.86+.60*centerProx)*(.94+.24*_beatGlow+.16*climax)*(1.0+.08*_lightFactor);
            dc.DrawImage(_bokeh[slot,soft,tier],new Rect(px-r,py-r,r*2,r*2));
        }
    }
}

internal sealed class MusicHalo : Grid
{
    internal const double HaloPad=28;
    internal static readonly TranslateTransform PadShift=FreezeShift();
    private static readonly BitmapCache EdgeCache=FreezeCache();
    private static TranslateTransform FreezeShift(){var t=new TranslateTransform(HaloPad,HaloPad);t.Freeze();return t;}
    private static BitmapCache FreezeCache(){var c=new BitmapCache{EnableClearType=false,RenderAtScale=1,SnapsToDevicePixels=false};c.Freeze();return c;}
    private Geometry? _data;private Brush? _stroke,_richStroke;
    private readonly double[] _times=new double[128],_values=new double[128],_edges=new double[4];private int _cursor,_count;private double _time,_intensity=1,_lightBoost;
    internal static readonly LinearGradientBrush[] Masks={Mask(new Point(0,0),new Point(0,1)),Mask(new Point(1,0),new Point(0,0)),Mask(new Point(0,1),new Point(0,0)),Mask(new Point(0,0),new Point(1,0))};
    private readonly Grid[] _edgeHosts=new Grid[4],_richEdgeHosts=new Grid[4];
    private readonly System.Windows.Shapes.Path[] _outerPaths=new System.Windows.Shapes.Path[4],_midPaths=new System.Windows.Shapes.Path[4],_corePaths=new System.Windows.Shapes.Path[4];
    private readonly System.Windows.Shapes.Path[] _richOuterPaths=new System.Windows.Shapes.Path[4],_richMidPaths=new System.Windows.Shapes.Path[4],_richCorePaths=new System.Windows.Shapes.Path[4];
    internal MusicHalo()
    {
        ClipToBounds=false;IsHitTestVisible=false;
        for(int edge=0;edge<4;edge++){
            // Cache the static blurred+masked edge once on the GPU; per-frame audio pulse & light-backdrop boost only animate host.Opacity (0 blur passes/frame).
            var host=new Grid{ClipToBounds=false,IsHitTestVisible=false,Opacity=.18};
            var cached=new Grid{ClipToBounds=false,IsHitTestVisible=false,OpacityMask=Masks[edge],CacheMode=EdgeCache};
            var outer=new System.Windows.Shapes.Path{StrokeThickness=5.4,Opacity=.74,IsHitTestVisible=false,RenderTransform=PadShift,Effect=new BlurEffect{Radius=21,KernelType=KernelType.Gaussian,RenderingBias=RenderingBias.Performance}};
            var mid=new System.Windows.Shapes.Path{StrokeThickness=3.2,Opacity=.64,IsHitTestVisible=false,RenderTransform=PadShift,Effect=new BlurEffect{Radius=10.5,KernelType=KernelType.Gaussian,RenderingBias=RenderingBias.Performance}};
            var core=new System.Windows.Shapes.Path{StrokeThickness=1.8,Opacity=.42,IsHitTestVisible=false,RenderTransform=PadShift,Effect=new BlurEffect{Radius=4.2,KernelType=KernelType.Gaussian,RenderingBias=RenderingBias.Performance}};
            cached.Children.Add(outer);cached.Children.Add(mid);cached.Children.Add(core);
            host.Children.Add(cached);
            _edgeHosts[edge]=host;_outerPaths[edge]=outer;_midPaths[edge]=mid;_corePaths[edge]=core;
            Children.Add(host);

            // Second pre-cached rich-chroma halo layer that crossfades in smoothly on light backgrounds (zero GPU cache rebuilds during transitions).
            var rHost=new Grid{ClipToBounds=false,IsHitTestVisible=false,Opacity=0,Visibility=Visibility.Collapsed};
            var rCached=new Grid{ClipToBounds=false,IsHitTestVisible=false,OpacityMask=Masks[edge],CacheMode=EdgeCache};
            var rOuter=new System.Windows.Shapes.Path{StrokeThickness=6.2,Opacity=.88,IsHitTestVisible=false,RenderTransform=PadShift,Effect=new BlurEffect{Radius=21,KernelType=KernelType.Gaussian,RenderingBias=RenderingBias.Performance}};
            var rMid=new System.Windows.Shapes.Path{StrokeThickness=3.8,Opacity=.82,IsHitTestVisible=false,RenderTransform=PadShift,Effect=new BlurEffect{Radius=10.5,KernelType=KernelType.Gaussian,RenderingBias=RenderingBias.Performance}};
            var rCore=new System.Windows.Shapes.Path{StrokeThickness=2.2,Opacity=.66,IsHitTestVisible=false,RenderTransform=PadShift,Effect=new BlurEffect{Radius=4.2,KernelType=KernelType.Gaussian,RenderingBias=RenderingBias.Performance}};
            rCached.Children.Add(rOuter);rCached.Children.Add(rMid);rCached.Children.Add(rCore);
            rHost.Children.Add(rCached);
            _richEdgeHosts[edge]=rHost;_richOuterPaths[edge]=rOuter;_richMidPaths[edge]=rMid;_richCorePaths[edge]=rCore;
            Children.Add(rHost);
        }
        ResetPulse();
    }
    private static LinearGradientBrush Mask(Point start,Point end){var brush=new LinearGradientBrush{StartPoint=start,EndPoint=end,GradientStops=new GradientStopCollection{new(Colors.White,0),new(Colors.Transparent,.65),new(Colors.Transparent,1)}};brush.Freeze();return brush;}
    internal ReadOnlySpan<double> EdgeLevels=>_edges;
    internal double MeanLevel=>(_edges[0]+_edges[1]+_edges[2]+_edges[3])/4;
    internal event Action? VisualChanged;
    private void ApplyEdgeOpacities()
    {
        bool showRich=_lightBoost>.002;
        for(int edge=0;edge<4;edge++){
            double nextOp=Math.Min(1,Math.Max(0,_edges[edge]*_intensity));
            if(Math.Abs(_edgeHosts[edge].Opacity-nextOp)>.005)_edgeHosts[edge].Opacity=nextOp;
            var rHost=_richEdgeHosts[edge];
            if(!showRich){
                if(rHost.Visibility!=Visibility.Collapsed){rHost.Opacity=0;rHost.Visibility=Visibility.Collapsed;}
            }else{
                if(rHost.Visibility!=Visibility.Visible)rHost.Visibility=Visibility.Visible;
                double nextRich=Math.Min(1,Math.Max(0,_edges[edge]*_intensity*_lightBoost*.92));
                if(Math.Abs(rHost.Opacity-nextRich)>.005)rHost.Opacity=nextRich;
            }
        }
        VisualChanged?.Invoke();
    }
    internal void ResetPulse(){_cursor=_count=0;_time=0;Array.Fill(_edges,.18);ApplyEdgeOpacities();}
    internal void UpdatePulse(double pulse,double dt){_time+=Math.Max(0,dt);_times[_cursor]=_time;_values[_cursor]=Math.Clamp(pulse,0,1);_cursor=(_cursor+1)%_times.Length;_count=Math.Min(_count+1,_times.Length);for(int edge=0;edge<4;edge++)_edges[edge]=.18+.82*At(_time-edge*.1);ApplyEdgeOpacities();}
    private double At(double target){int newer=(_cursor-1+_times.Length)%_times.Length;for(int i=0;i<_count;i++){int index=(_cursor-1-i+_times.Length)%_times.Length;if(_times[index]<=target+1e-9){double span=_times[newer]-_times[index];return span<=0?_values[index]:_values[index]+(_values[newer]-_values[index])*Math.Clamp((target-_times[index])/span,0,1);}newer=index;}return 0;}
    internal double Intensity{get=>_intensity;set{if(Math.Abs(_intensity-value)<.001)return;_intensity=value;ApplyEdgeOpacities();}}
    internal double LightBoost{get=>_lightBoost;set{value=Math.Clamp(value,0,1);if(Math.Abs(_lightBoost-value)<.002)return;_lightBoost=value;ApplyEdgeOpacities();}}
    internal Geometry? Data{get=>_data;set{if(ReferenceEquals(_data,value))return;_data=value;for(int i=0;i<4;i++){_outerPaths[i].Data=value;_midPaths[i].Data=value;_corePaths[i].Data=value;_richOuterPaths[i].Data=value;_richMidPaths[i].Data=value;_richCorePaths[i].Data=value;}VisualChanged?.Invoke();}}
    internal Brush? Stroke{get=>_stroke;set{if(ReferenceEquals(_stroke,value))return;_stroke=value;for(int i=0;i<4;i++){_outerPaths[i].Stroke=value;_midPaths[i].Stroke=value;_corePaths[i].Stroke=value;}VisualChanged?.Invoke();}}
    internal Brush? RichStroke{get=>_richStroke;set{if(ReferenceEquals(_richStroke,value))return;_richStroke=value;for(int i=0;i<4;i++){_richOuterPaths[i].Stroke=value;_richMidPaths[i].Stroke=value;_richCorePaths[i].Stroke=value;}VisualChanged?.Invoke();}}
}

internal sealed class MusicInnerHalo : Grid
{
    private static readonly BitmapCache InnerEdgeCache=FreezeInnerCache();
    private static BitmapCache FreezeInnerCache(){var c=new BitmapCache{EnableClearType=false,RenderAtScale=1,SnapsToDevicePixels=false};c.Freeze();return c;}
    private readonly MusicHalo _source;
    private readonly Grid[] _edgeHosts=new Grid[4],_richEdgeHosts=new Grid[4];
    private readonly System.Windows.Shapes.Path[] _widePaths=new System.Windows.Shapes.Path[4],_corePaths=new System.Windows.Shapes.Path[4];
    private readonly System.Windows.Shapes.Path[] _richWidePaths=new System.Windows.Shapes.Path[4],_richCorePaths=new System.Windows.Shapes.Path[4];
    private Geometry? _lastData;private Brush? _lastStroke,_lastRichStroke;
    internal MusicInnerHalo(MusicHalo source)
    {
        _source=source;ClipToBounds=false;IsHitTestVisible=false;
        for(int edge=0;edge<4;edge++){
            var host=new Grid{ClipToBounds=false,IsHitTestVisible=false,Opacity=.14};
            var cached=new Grid{ClipToBounds=false,IsHitTestVisible=false,OpacityMask=MusicHalo.Masks[edge],CacheMode=InnerEdgeCache};
            var wide=new System.Windows.Shapes.Path{StrokeThickness=8.5,Opacity=.88,IsHitTestVisible=false,RenderTransform=MusicHalo.PadShift,Effect=new BlurEffect{Radius=15.0,KernelType=KernelType.Gaussian,RenderingBias=RenderingBias.Performance}};
            var core=new System.Windows.Shapes.Path{StrokeThickness=4.2,Opacity=.86,IsHitTestVisible=false,RenderTransform=MusicHalo.PadShift,Effect=new BlurEffect{Radius=5.5,KernelType=KernelType.Gaussian,RenderingBias=RenderingBias.Performance}};
            cached.Children.Add(wide);cached.Children.Add(core);
            host.Children.Add(cached);
            _edgeHosts[edge]=host;_widePaths[edge]=wide;_corePaths[edge]=core;
            Children.Add(host);

            var rHost=new Grid{ClipToBounds=false,IsHitTestVisible=false,Opacity=0,Visibility=Visibility.Collapsed};
            var rCached=new Grid{ClipToBounds=false,IsHitTestVisible=false,OpacityMask=MusicHalo.Masks[edge],CacheMode=InnerEdgeCache};
            var rWide=new System.Windows.Shapes.Path{StrokeThickness=9.6,Opacity=.92,IsHitTestVisible=false,RenderTransform=MusicHalo.PadShift,Effect=new BlurEffect{Radius=15.0,KernelType=KernelType.Gaussian,RenderingBias=RenderingBias.Performance}};
            var rCore=new System.Windows.Shapes.Path{StrokeThickness=4.8,Opacity=.90,IsHitTestVisible=false,RenderTransform=MusicHalo.PadShift,Effect=new BlurEffect{Radius=5.5,KernelType=KernelType.Gaussian,RenderingBias=RenderingBias.Performance}};
            rCached.Children.Add(rWide);rCached.Children.Add(rCore);
            rHost.Children.Add(rCached);
            _richEdgeHosts[edge]=rHost;_richWidePaths[edge]=rWide;_richCorePaths[edge]=rCore;
            Children.Add(rHost);
        }
        Sync();
    }
    internal void Sync()
    {
        var data=_source.Data;var stroke=_source.Stroke;var richStroke=_source.RichStroke??stroke;
        bool dataChanged=!ReferenceEquals(_lastData,data),strokeChanged=!ReferenceEquals(_lastStroke,stroke),richChanged=!ReferenceEquals(_lastRichStroke,richStroke);
        _lastData=data;_lastStroke=stroke;_lastRichStroke=richStroke;
        var levels=_source.EdgeLevels;double intensity=_source.Intensity,lb=_source.LightBoost;
        bool showRich=lb>.002;
        for(int edge=0;edge<4;edge++){
            if(dataChanged){_widePaths[edge].Data=data;_corePaths[edge].Data=data;_richWidePaths[edge].Data=data;_richCorePaths[edge].Data=data;}
            if(strokeChanged){_widePaths[edge].Stroke=stroke;_corePaths[edge].Stroke=stroke;}
            if(richChanged){_richWidePaths[edge].Stroke=richStroke;_richCorePaths[edge].Stroke=richStroke;}
            double nextOp=Math.Min(1,Math.Max(0,levels[edge]*intensity*(.78+.22*lb)));
            if(Math.Abs(_edgeHosts[edge].Opacity-nextOp)>.005)_edgeHosts[edge].Opacity=nextOp;
            var rHost=_richEdgeHosts[edge];
            if(!showRich){
                if(rHost.Visibility!=Visibility.Collapsed){rHost.Opacity=0;rHost.Visibility=Visibility.Collapsed;}
            }else{
                if(rHost.Visibility!=Visibility.Visible)rHost.Visibility=Visibility.Visible;
                double nextRich=Math.Min(1,Math.Max(0,levels[edge]*intensity*lb*.66));
                if(Math.Abs(rHost.Opacity-nextRich)>.005)rHost.Opacity=nextRich;
            }
        }
    }
}

internal sealed class MusicWaveView : FrameworkElement
{
    private readonly float[] _levels=new float[17];private Brush _ink=Brushes.White;
    private readonly Brush[] _barBrushes=new Brush[17];
    private Brush? _glowBrush;private double _glowLevel=.4,_lightFactor;
    internal MusicWaveView(){Array.Fill(_barBrushes,Brushes.White);}
    internal void SetInk(Brush ink){_ink=ink;Array.Fill(_barBrushes,ink);InvalidateVisual();}
    internal void SetLightFactor(double factor){factor=Math.Clamp(factor,0,1);if(Math.Abs(_lightFactor-factor)<.008)return;_lightFactor=factor;InvalidateVisual();}
    internal void SetPalette(Color left,Color middle,Color right)
    {
        for(int i=0;i<_barBrushes.Length;i++){
            double u=i/(double)(_barBrushes.Length-1);
            Color c=u<.5?Lerp(left,middle,u*2):Lerp(middle,right,(u-.5)*2);
            var brush=new SolidColorBrush(c);brush.Freeze();
            _barBrushes[i]=brush;
        }
        InvalidateVisual();
    }
    private static Color Lerp(Color a,Color b,double t)=>Color.FromRgb((byte)Math.Round(a.R+(b.R-a.R)*t),(byte)Math.Round(a.G+(b.G-a.G)*t),(byte)Math.Round(a.B+(b.B-a.B)*t));
    internal void SetGlowBrush(Brush? brush){_glowBrush=brush;InvalidateVisual();}
    internal void SetGlowLevel(double level){level=Math.Clamp(level,0,1);if(Math.Abs(level-_glowLevel)<.015)return;_glowLevel=level;InvalidateVisual();}
    internal void SetLevels(float[] values){for(int i=0;i<_levels.Length;i++)_levels[i]=values[(int)Math.Round(i*(values.Length-1d)/(_levels.Length-1))];InvalidateVisual();}
    protected override void OnRender(DrawingContext dc)
    {
        double w=ActualWidth,h=ActualHeight;if(w<=0||h<=0)return;
        double span=w*.82,step=span/_levels.Length,width=Math.Min(3.5,step*.65),left=(w-span)/2;int middle=_levels.Length/2;
        if(_glowBrush is not null){
            double pad=2.0+.9*_lightFactor;
            dc.PushOpacity(.18+.26*_lightFactor);
            for(int i=0;i<_levels.Length;i++){
                int distance=Math.Abs(i-middle),band=Math.Min(_levels.Length-1,distance==0?0:(int)Math.Round(distance*1.45)-(i<middle?1:0));
                double taper=.38+.62*Math.Pow(Math.Sin(Math.PI*(i+.5)/_levels.Length),.55);
                double height=2.5+_levels[band]*Math.Max(0,h*.88-2.5)*taper;
                var glowRect=new Rect(left+i*step+(step-width)/2-pad,(h-height)/2-pad,width+pad*2,height+pad*2);
                double radius=(width+pad*2)/2;
                dc.DrawRoundedRectangle(_barBrushes[i],null,glowRect,radius,radius);
            }
            dc.Pop();
        }
        for(int i=0;i<_levels.Length;i++){
            int distance=Math.Abs(i-middle),band=Math.Min(_levels.Length-1,distance==0?0:(int)Math.Round(distance*1.45)-(i<middle?1:0));
            double taper=.38+.62*Math.Pow(Math.Sin(Math.PI*(i+.5)/_levels.Length),.55);
            double height=2.5+_levels[band]*Math.Max(0,h*.88-2.5)*taper;
            var rect=new Rect(left+i*step+(step-width)/2,(h-height)/2,width,height);
            double radius=width/2;
            dc.DrawRoundedRectangle(_barBrushes[i],null,rect,radius,radius);
        }
    }
}
