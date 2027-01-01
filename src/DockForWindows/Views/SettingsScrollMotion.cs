using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DockForWindows.Views;

internal static class SettingsScrollMotion
{
    private sealed class State
    {
        internal required ListScrollMotion Motion;
        internal required TranslateTransform Overscroll;
        internal double TopInset;
        internal bool FadeEdges;
        internal bool SuppressMask;
        internal LinearGradientBrush? Mask;
        internal GradientStop? TopStop;
        internal GradientStop? TopSolid;
        internal GradientStop? BottomSolid;
        internal GradientStop? BottomStop;
    }
    private static readonly ConditionalWeakTable<ScrollViewer,State> States=new();
    internal static void Attach(ScrollViewer viewer,Func<bool> enabled,double topInset=0,bool fadeEdges=true)
    {
        if(States.TryGetValue(viewer,out var existing)){existing.TopInset=topInset;UpdateViewport(viewer,existing);return;}
        var shift=new TranslateTransform();
        var state=new State{Motion=new ListScrollMotion(viewer,shift),Overscroll=shift,TopInset=topInset,FadeEdges=fadeEdges};
        States.Add(viewer,state);
        viewer.ClipToBounds=true;
        viewer.PreviewMouseWheel+=(_,e)=>{
            if(e.Handled||e.Delta==0)return;
            for(DependencyObject? child=e.OriginalSource as DependencyObject;child is not null&&child!=viewer;child=child is FrameworkContentElement content?content.Parent:VisualTreeHelper.GetParent(child))
                if(child is ComboBox||child is TextBox {AcceptsReturn:true}||child is ScrollViewer)return;
            if(viewer.ScrollableHeight<=0)return;
            if(enabled())state.Motion.Scroll(e.Delta);else {state.Motion.Stop();viewer.ScrollToVerticalOffset(viewer.VerticalOffset-e.Delta*.65);}
            e.Handled=true;
        };
        viewer.PreviewMouseDown+=(_,_)=>state.Motion.Stop();
        viewer.PreviewKeyDown+=(_,_)=>state.Motion.Stop();
        viewer.ScrollChanged+=(_,_)=>UpdateFadeStops(viewer,state);
        shift.Changed+=(_,_)=>UpdateFadeStops(viewer,state);
        viewer.Loaded+=(_,_)=>UpdateViewport(viewer,state);
        viewer.SizeChanged+=(_,_)=>{state.Motion.Stop();UpdateViewport(viewer,state);};
        viewer.IsVisibleChanged+=(_,_)=>{if(!viewer.IsVisible)state.Motion.Stop();else UpdateViewport(viewer,state);};
        viewer.Unloaded+=(_,_)=>state.Motion.Stop();
        if(viewer.IsLoaded)UpdateViewport(viewer,state);
    }
    internal static void SetMaskSuppressed(ScrollViewer viewer,bool suppressed)
    {
        if(!States.TryGetValue(viewer,out var state)||state.SuppressMask==suppressed)return;
        state.SuppressMask=suppressed;
        if(suppressed)viewer.OpacityMask=null;
        else UpdateFadeStops(viewer,state);
    }
    private static void UpdateViewport(ScrollViewer viewer,State state)
    {
        viewer.ApplyTemplate();
        if(viewer.Template?.FindName("PART_ScrollContentPresenter",viewer) is not ScrollContentPresenter presenter)return;
        presenter.RenderTransform=state.Overscroll;
        presenter.ClipToBounds=true;
        presenter.OpacityMask=null;
        if(!state.FadeEdges){viewer.OpacityMask=null;return;}
        double h=viewer.ActualHeight;if(h<=1)return;
        if(state.Mask is null)
        {
            state.TopStop=new GradientStop(Colors.Black,0);
            state.TopSolid=new GradientStop(Colors.Black,0);
            state.BottomSolid=new GradientStop(Colors.Black,1);
            state.BottomStop=new GradientStop(Colors.Black,1);
            state.Mask=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,h),MappingMode=BrushMappingMode.Absolute};
            state.Mask.GradientStops.Add(state.TopStop);
            state.Mask.GradientStops.Add(state.TopSolid);
            state.Mask.GradientStops.Add(state.BottomSolid);
            state.Mask.GradientStops.Add(state.BottomStop);
        }
        state.Mask.EndPoint=new Point(0,h);
        double start=Math.Clamp(state.TopInset/h,0,.85);
        double fade=Math.Min(18/h,(1-start)/3);
        state.TopStop!.Offset=start;
        state.TopSolid!.Offset=start+fade;
        state.BottomSolid!.Offset=1-fade;
        state.BottomStop!.Offset=1;
        UpdateFadeStops(viewer,state);
    }
    private static void UpdateFadeStops(ScrollViewer viewer,State state)
    {
        if(!state.FadeEdges||state.TopStop is null||state.BottomStop is null)return;
        if(state.SuppressMask){if(viewer.OpacityMask is not null)viewer.OpacityMask=null;return;}
        // Fade only when content is actually scrolled past the top/bottom edge; detach OpacityMask when fully opaque
        // so WPF skips allocating an expensive full-viewport intermediate render target on static/non-scrolling pages.
        double topScrolled=Math.Max(0,viewer.VerticalOffset-Math.Max(0,state.Overscroll.Y));
        double bottomRemaining=Math.Max(0,(viewer.ScrollableHeight-viewer.VerticalOffset)-Math.Max(0,-state.Overscroll.Y));
        double topFade=Math.Clamp(topScrolled/28d,0,1);
        double bottomFade=viewer.ScrollableHeight>1?Math.Clamp(bottomRemaining/28d,0,1):0;
        byte topAlpha=(byte)Math.Round(255*(1-topFade));
        byte bottomAlpha=(byte)Math.Round(255*(1-bottomFade));
        if(topAlpha==255&&bottomAlpha==255)
        {
            if(viewer.OpacityMask is not null)viewer.OpacityMask=null;
            return;
        }
        var topColor=Color.FromArgb(topAlpha,0,0,0);
        var bottomColor=Color.FromArgb(bottomAlpha,0,0,0);
        if(state.TopStop.Color!=topColor)state.TopStop.Color=topColor;
        if(state.BottomStop.Color!=bottomColor)state.BottomStop.Color=bottomColor;
        if(!ReferenceEquals(viewer.OpacityMask,state.Mask))viewer.OpacityMask=state.Mask;
    }
}
