using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;

namespace DockForWindows.Views;

internal partial class SettingsShellWindow
{
    internal const double TabBarHeight=52;
    private sealed record SidebarTab(string Title,string Key,int ColorIndex,string Glyph,string? GroupHeader=null,bool SeparatorBefore=false,bool PinBottom=false);
    private static readonly SidebarTab[] Tabs=
    {
        new("外观与材质","appearance",3,"Palette","程序坞"),
        new("图标与动效","motion",4,"Sparkles"),
        new("位置与隐藏","placement",0,"Desktop"),
        new("应用与功能","apps",1,"Media"),
        new("通用设置","general",6,"Settings","系统"),
        new("性能","performance",5,"Performance"),
        new("开发者","developer",2,"KeepAwake",SeparatorBefore:true),
        new("关于","about",7,"Grid",PinBottom:true)
    };
    private readonly List<(Button Button,TextBlock Text)> _tabs=new();
    private Grid? _categoryHost;
    private readonly Border _categorySelection=new(){CornerRadius=new CornerRadius(9),HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Top,IsHitTestVisible=false,Visibility=Visibility.Hidden,RenderTransform=new TranslateTransform()};
    private int _selectedTab;
    private bool _permanentClose;
    private WindowState _restoreState=WindowState.Normal;
    private readonly StackPanel _toolbarActions=new(){Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)};

    private readonly ContextMenu _railMenu=new();
    private Button? _railSaveButton;
    private TextBlock? _railSaveLabel;
    protected void SetToolbarActions(Button cancel,Button save)
    {
        _toolbarActions.Children.Clear();_railSaveButton=save;
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        var icon=SaveGlyph();icon.Margin=new Thickness(0,0,5,0);
        _railSaveLabel=new TextBlock{Text=LocalizedText.Get("保存设置"),FontSize=12,FontWeight=FontWeights.Medium,VerticalAlignment=VerticalAlignment.Center};
        _railSaveLabel.SetBinding(TextBlock.ForegroundProperty,new System.Windows.Data.Binding("Foreground"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,typeof(Button),1)});
        row.Children.Add(icon);row.Children.Add(_railSaveLabel);
        save.Content=row;
        save.Template=FlatSaveButtonTemplate();
        save.SetResourceReference(Control.BackgroundProperty,"SettingsQuiet");
        save.SetResourceReference(Control.BorderBrushProperty,"SettingsLine");
        save.SetResourceReference(Control.ForegroundProperty,"SettingsInk");
        save.BorderThickness=new Thickness(1);
        save.MinWidth=0;save.Width=double.NaN;save.Height=26;save.MinHeight=26;
        save.HorizontalAlignment=HorizontalAlignment.Center;
        save.VerticalAlignment=VerticalAlignment.Center;
        save.Margin=new Thickness(0);save.Padding=new Thickness(10,0,10,1);
        save.Cursor=System.Windows.Input.Cursors.Hand;
        save.ContextMenu=_railMenu;save.ToolTip=LocalizedText.Get("保存设置");
        WindowChrome.SetIsHitTestVisibleInChrome(save,true);
        _toolbarActions.Orientation=Orientation.Horizontal;
        _toolbarActions.Children.Add(save);
        var discard=new MenuItem{Header=LocalizedText.Get("取消")};AutomationProperties.SetAutomationId(discard,"settings-discard-draft");
        discard.Click+=(_,_)=>cancel.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));_railMenu.Items.Add(discard);
    }
    private static ControlTemplate FlatSaveButtonTemplate()
    {
        var border=new FrameworkElementFactory(typeof(Border)){Name="Body"};
        border.SetValue(Border.CornerRadiusProperty,new CornerRadius(7));
        border.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});
        border.SetBinding(Border.BorderBrushProperty,new System.Windows.Data.Binding("BorderBrush"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});
        border.SetBinding(Border.BorderThicknessProperty,new System.Windows.Data.Binding("BorderThickness"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});
        var state=new FrameworkElementFactory(typeof(Border)){Name="State"};
        state.SetValue(Border.CornerRadiusProperty,new CornerRadius(7));
        state.SetValue(Border.BackgroundProperty,Brushes.Transparent);
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetBinding(FrameworkElement.MarginProperty,new System.Windows.Data.Binding("Padding"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        state.AppendChild(presenter);
        border.AppendChild(state);
        var template=new ControlTemplate(typeof(Button)){VisualTree=border};
        var over=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};
        over.Setters.Add(new Setter(Border.BackgroundProperty,new DynamicResourceExtension("SettingsHover"),"State"));
        template.Triggers.Add(over);
        var pressed=new Trigger{Property=System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty,Value=true};
        pressed.Setters.Add(new Setter(Border.BackgroundProperty,new DynamicResourceExtension("SettingsPressed"),"State"));
        template.Triggers.Add(pressed);
        return template;
    }
    private static FrameworkElement SaveGlyph(bool saved=false)
    {
        var glyph=new System.Windows.Shapes.Path{Data=Geometry.Parse("M2,6 L5,9 L11,2"),Stroke=saved?Brushes.White:Brushes.Black,StrokeThickness=1.7,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Width=10.5,Height=9,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        if(!saved)glyph.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,new System.Windows.Data.Binding("Foreground"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,typeof(Button),1)});return glyph;
    }
    protected void SetRailSaveFeedback(bool saved)
    {
        if(_railSaveButton is null)return;
        if(_railSaveButton.Content is StackPanel row&&row.Children.Count>=2){
            var glyph=SaveGlyph(saved);glyph.Margin=new Thickness(0,0,5,0);
            row.Children[0]=glyph;
        }
        if(saved){
            var green=DesignSystem.Brush(DesignSystem.Hex(Design.Dark?"#16794F":"#00865B"));
            _railSaveButton.Background=green;
            _railSaveButton.BorderBrush=green;
            _railSaveButton.Foreground=Brushes.White;
        }else{
            _railSaveButton.SetResourceReference(Control.BackgroundProperty,"SettingsQuiet");
            _railSaveButton.SetResourceReference(Control.BorderBrushProperty,"SettingsLine");
            _railSaveButton.SetResourceReference(Control.ForegroundProperty,"SettingsInk");
        }
        if(_railSaveLabel is not null)_railSaveLabel.Text=LocalizedText.Get(saved?"设置已保存":"保存设置");
    }
    protected void SetRailPreview(CheckBox preview)
    {
        var item=new MenuItem{Header=preview.Content,IsCheckable=true};AutomationProperties.SetAutomationId(item,"settings-preview-menu");
        item.SetBinding(MenuItem.IsCheckedProperty,new System.Windows.Data.Binding("IsChecked"){Source=preview,Mode=System.Windows.Data.BindingMode.TwoWay});_railMenu.Items.Add(item);
    }
    private void RailButton(Button button)
    {
        ApplyGlassControl(button);button.SetResourceReference(Control.ForegroundProperty,"SettingsInk");button.MinWidth=0;button.Width=button.Height=button.MinHeight=28;button.Margin=new Thickness(0);button.Padding=new Thickness(0);
        WindowChrome.SetIsHitTestVisibleInChrome(button,true);
    }
    private static int TabFor(int section)=>section switch
    {
        0=>0,
        1 or 2=>1,
        4=>2,
        3=>3,
        10=>5,
        13=>6,
        12=>7,
        _=>4
    };

    private FrameworkElement BuildTabBar()
    {
        var bar=new Grid{Background=Brushes.Transparent};
        bar.Children.Add(BuildHolidayTopDecorations());
        AutomationProperties.SetName(_frogTitle, "DockForWin");
        bar.Children.Add(_frogTitle);
        _appTitle = new TextBlock{Text="DockForWin",FontFamily=DesignSystem.DisplayFont,FontSize=14,FontWeight=FontWeights.ExtraBold,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetAutomationId(_appTitle,"settings-app-title");
        bar.Children.Add(_appTitle);
        var rightCluster=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,20,0)};
        rightCluster.Children.Add(_toolbarActions);
        var controls=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        controls.Children.Add(Traffic(LocalizedText.Get("最小化"),"minimize","−","#F7D789","#93600C",HideToTray));
        controls.Children.Add(Traffic(LocalizedText.Get("最大化或还原"),"maximize","+","#9CD591","#276C28",()=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized));
        controls.Children.Add(Traffic(LocalizedText.Get("关闭"),"close","×","#F6A099","#A32E29",HideToTray));
        rightCluster.Children.Add(controls);
        bar.Children.Add(rightCluster);
        Closing+=(_,e)=>{if(!_permanentClose){e.Cancel=true;HideToTray();}};
        StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized)HideToTray();else _restoreState=WindowState;};return bar;
    }
    private Grid BuildSidebar()
    {
        var sidebar=new Grid();AutomationProperties.SetAutomationId(sidebar,"settings-compact-rail");
        sidebar.RowDefinitions.Add(new(){Height=new GridLength(TabBarHeight)});
        sidebar.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});

        // Subtle sidebar tint + right hairline separator matching the Settings palette.
        var backdrop=new Border{BorderThickness=new Thickness(0,0,1,0),IsHitTestVisible=false};
        backdrop.SetResourceReference(Border.BackgroundProperty,"SettingsQuiet");
        backdrop.SetResourceReference(Border.BorderBrushProperty,"SettingsLine");
        Grid.SetRowSpan(backdrop,2);
        sidebar.Children.Add(backdrop);

        // Top row: compact back/forward navigation controls aligned at the top-right of the sidebar.
        var header=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,12,0)};
        _back=Arrow(LocalizedText.Get("返回"),true,()=>_pages.Back());
        _forward=Arrow(LocalizedText.Get("前进"),false,()=>_pages.Forward());
        RailButton(_back);RailButton(_forward);
        _forward.Margin=new Thickness(6,0,0,0);
        header.Children.Add(_back);header.Children.Add(_forward);
        sidebar.Children.Add(header);
        _frogPeek.HorizontalAlignment = HorizontalAlignment.Left;
        _frogPeek.VerticalAlignment = VerticalAlignment.Bottom;
        _frogPeek.Margin = new Thickness(16, 0, 0, 0);
        sidebar.Children.Add(_frogPeek);

        // Category host spans the full sidebar body so selection highlight works across both upper items and bottom-pinned About.
        _categoryHost=new Grid{ClipToBounds=false};
        _categoryHost.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        _categoryHost.RowDefinitions.Add(new(){Height=GridLength.Auto});
        _categorySelection.SetResourceReference(Border.BackgroundProperty,"SettingsNavSelection");
        AutomationProperties.SetAutomationId(_categorySelection,"settings-navigation-selection");
        Grid.SetRowSpan(_categorySelection,2);
        _categoryHost.Children.Add(_categorySelection);

        var topRows=new StackPanel{VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(10,4,10,8)};
        var bottomRows=new StackPanel{Margin=new Thickness(10,6,10,12)};

        for(int i=0;i<Tabs.Length;i++)
        {
            var tab=Tabs[i];
            int index=i;
            var target=tab.PinBottom?bottomRows:topRows;
            if(tab.SeparatorBefore)
            {
                var line=new Border{Height=1,Margin=new Thickness(8,8,8,8),SnapsToDevicePixels=true};
                line.SetResourceReference(Border.BackgroundProperty,"SettingsLine");
                target.Children.Add(line);
            }
            if(!string.IsNullOrEmpty(tab.GroupHeader))
            {
                var groupLabel=new TextBlock{Text=LocalizedText.Get(tab.GroupHeader),FontSize=11.5,FontWeight=FontWeights.SemiBold,Margin=new Thickness(10,i==0?4:12,8,4)};
                groupLabel.SetResourceReference(TextBlock.ForegroundProperty,"SettingsTertiary");
                target.Children.Add(groupLabel);
            }

            var itemGrid=new Grid{VerticalAlignment=VerticalAlignment.Center};
            itemGrid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            itemGrid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});

            var tile=new ControlCenterIcon(tab.Glyph){Width=16,Height=16,Margin=new Thickness(2,0,11,0),VerticalAlignment=VerticalAlignment.Center};
            tile.SetResourceReference(ControlCenterIcon.BrushProperty,"SettingsAccent");
            itemGrid.Children.Add(tile);

            var text=new TextBlock{Text=LocalizedText.Get(tab.Title),FontSize=13,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
            text.SetResourceReference(TextBlock.ForegroundProperty,"SettingsNavInk");
            Grid.SetColumn(text,1);
            itemGrid.Children.Add(text);

            var button=new Button
            {
                Content=itemGrid,
                Height=36,
                Padding=new Thickness(9,0,10,0),
                Margin=new Thickness(0,1,0,1),
                HorizontalContentAlignment=HorizontalAlignment.Stretch,
                VerticalContentAlignment=VerticalAlignment.Center,
                Template=SidebarRowTemplate(),
                ToolTip=LocalizedText.Get(tab.Title),
                Cursor=System.Windows.Input.Cursors.Hand
            };
            AutomationProperties.SetAutomationId(button,"settings-tab-"+tab.Key);
            AutomationProperties.SetName(button,LocalizedText.Get(tab.Title));
            button.Click+=(_,_)=>NavigateTab(index);
            target.Children.Add(button);
            _tabs.Add((button,text));
        }

        var topScroll=new ScrollViewer{Content=topRows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        topScroll.ScrollChanged+=(_,_)=>MoveCategorySelection(false);
        Grid.SetRow(topScroll,0);
        _categoryHost.Children.Add(topScroll);
        _categoryHost.Children.Add(BuildHolidayRail(topScroll,topRows));
        _frogRail.VerticalAlignment = VerticalAlignment.Bottom;
        _frogRail.Margin = new Thickness(0, 0, 0, 10);
        _categoryHost.Children.Add(_frogRail);

        var bottomWrap=new Border{BorderThickness=new Thickness(0,1,0,0),Child=bottomRows};
        bottomWrap.SetResourceReference(Border.BorderBrushProperty,"SettingsLine");
        Grid.SetRow(bottomWrap,1);
        _categoryHost.Children.Add(bottomWrap);

        _categoryHost.Loaded+=(_,_)=>MoveCategorySelection(false);
        _categoryHost.SizeChanged+=(_,_)=>MoveCategorySelection(false);
        _categoryHost.Unloaded+=(_,_)=>{var shift=(TranslateTransform)_categorySelection.RenderTransform;SettingsSwitchMotion.Move(shift,TranslateTransform.YProperty,shift.Y,0);_categorySelection.Visibility=Visibility.Hidden;};

        Grid.SetRow(_categoryHost,1);
        sidebar.Children.Add(_categoryHost);
        return sidebar;
    }
    private static ControlTemplate SidebarRowTemplate()
    {
        var root=new FrameworkElementFactory(typeof(Border)){Name="RowBg"};
        root.SetValue(Border.CornerRadiusProperty,new CornerRadius(9));
        root.SetValue(Border.BackgroundProperty,Brushes.Transparent);
        root.SetBinding(Border.PaddingProperty,new System.Windows.Data.Binding("Padding"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});
        var content=new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        content.SetBinding(FrameworkElement.HorizontalAlignmentProperty,new System.Windows.Data.Binding("HorizontalContentAlignment"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});
        root.AppendChild(content);
        var template=new ControlTemplate(typeof(Button)){VisualTree=root};
        var hover=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};
        hover.Setters.Add(new Setter(Border.BackgroundProperty,new DynamicResourceExtension("SettingsHover"),"RowBg"));
        template.Triggers.Add(hover);
        return template;
    }
    protected static ControlTemplate SidebarTemplate(double? radius=null,double exponent=2.5)
    {
        var border=new FrameworkElementFactory(radius.HasValue?typeof(SquircleBorder):typeof(Border)){Name="Selection"};border.SetValue(Border.CornerRadiusProperty,new CornerRadius(radius??Math.Max(0,SidebarRadius-6)));if(radius.HasValue)border.SetValue(SquircleBorder.ExponentProperty,exponent);
        border.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});
        border.SetBinding(Border.PaddingProperty,new System.Windows.Data.Binding("Padding"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);presenter.SetBinding(FrameworkElement.HorizontalAlignmentProperty,new System.Windows.Data.Binding("HorizontalContentAlignment"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});border.AppendChild(presenter);
        var template=new ControlTemplate(typeof(Button)){VisualTree=border};
        if(radius.HasValue){var selected=new Trigger{Property=FrameworkElement.TagProperty,Value=true};selected.Setters.Add(new Setter(UIElement.EffectProperty,new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=6,ShadowDepth=1,Direction=270,Opacity=.18},"Selection"));template.Triggers.Add(selected);}return template;
    }
    private Button Traffic(string name,string id,string glyph,string fill,string edge,Action action)
    {
        var button=new Button{Style=(Style)FindResource("SettingsTrafficButton"),Background=DesignSystem.Brush(DesignSystem.Hex(fill)),BorderBrush=DesignSystem.Brush(DesignSystem.Hex(edge)),Content=new WindowControlGlyph(glyph,DesignSystem.Brush(DesignSystem.Hex(edge)),DesignSystem.Brush(DesignSystem.Hex(fill))),ToolTip=name,Margin=new Thickness(2,0,2,0)};
        AutomationProperties.SetAutomationId(button,"settings-shell-window-"+id);AutomationProperties.SetName(button,name);WindowChrome.SetIsHitTestVisibleInChrome(button,true);var scale=new ScaleTransform(1,1);button.RenderTransform=scale;button.RenderTransformOrigin=new Point(.5,.5);
        void Hover(double target){double seconds=_draft.Animations&&SystemParameters.ClientAreaAnimation ? .12 : 0;foreach(var property in new[]{ScaleTransform.ScaleXProperty,ScaleTransform.ScaleYProperty})SettingsSwitchMotion.Move(scale,property,target,seconds);}
        button.MouseEnter+=(_,_)=>Hover(1.12);button.MouseLeave+=(_,_)=>Hover(1);button.Click+=(_,_)=>action();return button;
    }
    internal void HideToTray(){if(WindowState!=WindowState.Minimized)_restoreState=WindowState;Hide();}
    internal void RestoreFromTray(){var state=_restoreState;WindowState=state;Show();DockForWindows.Services.NativeMethods.ShowWindowAsync(new System.Windows.Interop.WindowInteropHelper(this).Handle,state==WindowState.Maximized?3:9);Activate();Focus();}
    internal void ClosePermanently(){_permanentClose=true;Close();}
    private void NavigateTab(int index){if(_pages.CurrentKey!=Tabs[index].Key)_pages.Navigate(Tabs[index].Key);}
    private void SelectTab(int index,bool animate)
    {
        _selectedTab=index;
        UpdateFrogPose();
        for(int i=0;i<_tabs.Count;i++){
            var (button,text)=_tabs[i];bool selected=i==index;button.Tag=selected;
            text.SetResourceReference(TextBlock.ForegroundProperty,"SettingsNavInk");
            text.FontWeight=selected?FontWeights.SemiBold:FontWeights.Normal;
        }
        MoveCategorySelection(animate);
    }
    private void MoveCategorySelection(bool animate)
    {
        if(_categoryHost is null||!_categoryHost.IsLoaded||_selectedTab<0||_selectedTab>=_tabs.Count)return;
        var button=_tabs[_selectedTab].Button;if(button.ActualWidth<=0||button.ActualHeight<=0)return;
        var origin=button.TranslatePoint(new Point(0,0),_categoryHost);
        _categorySelection.Height=button.ActualHeight;
        _categorySelection.Margin=new Thickness(origin.X,0,Math.Max(0,_categoryHost.ActualWidth-origin.X-button.ActualWidth),0);
        var shift=(TranslateTransform)_categorySelection.RenderTransform;
        bool motion=animate&&_categorySelection.Visibility==Visibility.Visible&&_draft.Animations&&SystemParameters.ClientAreaAnimation&&!SystemParameters.HighContrast;
        SettingsSwitchMotion.Move(shift,TranslateTransform.YProperty,origin.Y,motion?.18:0);
        _categorySelection.Visibility=Visibility.Visible;
    }
    private void UpdateTabLine(bool animate){_pages.OpacityMask=null;}
}
