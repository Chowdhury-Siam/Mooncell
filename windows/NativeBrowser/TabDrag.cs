using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace NativeBrowser;

internal sealed partial class BrowserWindow
{
    private bool CanReorderTab(WorkspaceTab source,WorkspaceTab target) =>
        source.Id!=target.Id&&source.Private==target.Private&&source.Pinned==target.Pinned&&(!source.Private||source.Owner==target.Owner);

    private void ReorderWorkspaceTab(WorkspaceTab source,WorkspaceTab target){
        var current=WorkspaceTabs();
        var from=current.FirstOrDefault(t=>t.Id==source.Id&&t.Owner==source.Owner);
        var to=current.FirstOrDefault(t=>t.Id==target.Id&&t.Owner==target.Owner);
        if(from==null||to==null||!CanReorderTab(from,to))return;
        // Use the COMPLETE current workspace, even if the overview is filtered.
        // Private IDs never enter the persistent Rust call.
        var order=current.Where(t=>t.Private==from.Private).Select(t=>t.Id).ToList();
        if(!ProfileDragOrder.Move(order,from.Id,order.IndexOf(to.Id)))return;
        if(!from.Private)Core.Call("reorder_tabs",("ids",order.ToArray()));
        var ranks=order.Select((id,index)=>(id,index)).ToDictionary(x=>x.id,x=>x.index);
        void SortLocal(List<Tab> local){
            var sorted=local.OrderBy(t=>t.Private?1:0).ThenBy(t=>ranks.TryGetValue(t.Id,out var rank)?rank:int.MaxValue).ToList();
            local.Clear();local.AddRange(sorted);
        }
        SortLocal(tabs);
        if(!from.Private)foreach(var local in parkedProfiles.Values)SortLocal(local);
        RefreshTabs();
    }

    // The normal Button click stays intact until a real mouse/pen drag crosses
    // the threshold. Then transfer pointer capture to the surrounding card so
    // releasing it cannot activate or close a tab. No WebView is touched.
    private void WireTabDrag(Button handle,Button close,Border card,ScrollViewer viewport,
        Func<WorkspaceTab> model,Func<IEnumerable<(WorkspaceTab Model,Border Card)>> slots,
        Action<WorkspaceTab,WorkspaceTab> drop,bool horizontal){
        var translation=new TranslateTransform();card.RenderTransform=translation;
        uint? pointer=null;bool dragging=false,transferring=false;
        Windows.Foundation.Point start=default,last=default;
        double startOffset=0,originalOpacity=1,targetOpacity=1;
        int originalZ=0;
        (WorkspaceTab Model,Border Card)? target=null;
        Microsoft.UI.Xaml.DispatcherTimer? timer=null;

        void ClearTarget(){
            if(target is { } previous)previous.Card.Opacity=targetOpacity;
            target=null;
        }
        void Track(){
            if(!dragging)return;
            translation.X=last.X-start.X+(horizontal?viewport.HorizontalOffset-startOffset:0);
            translation.Y=horizontal?0:last.Y-start.Y+viewport.VerticalOffset-startOffset;
            // Use the original slot for the held card (subtract its translation)
            // and the actual viewport coordinates for all other candidates.
            double best=double.PositiveInfinity;
            (WorkspaceTab Model,Border Card)? nearest=null;
            var source=model();
            foreach(var item in slots()){
                if(item.Model.Id!=source.Id&&!CanReorderTab(source,item.Model))continue;
                var box=item.Card;
                if(box.ActualWidth<=0||box.ActualHeight<=0)continue;
                var center=box.TransformToVisual(viewport).TransformPoint(new Windows.Foundation.Point(box.ActualWidth/2,box.ActualHeight/2));
                bool held=ReferenceEquals(box,card);
                var dx=center.X-(held?translation.X:0)-last.X;var dy=horizontal?0:center.Y-(held?translation.Y:0)-last.Y;
                double distance=dx*dx+dy*dy;
                if(distance<best){best=distance;nearest=item;}
            }
            if(nearest is { } n&&ReferenceEquals(n.Card,card))nearest=null;
            if(target?.Card==nearest?.Card)return;
            ClearTarget();
            if(nearest is { } next){target=next;targetOpacity=next.Card.Opacity;next.Card.Opacity=.60;}
        }
        void Finish(bool commit){
            var destination=target?.Model;var source=model();bool wasDragging=dragging;
            pointer=null;dragging=false;transferring=false;
            if(timer!=null){timer.Stop();timer=null;}
            ClearTarget();
            if(wasDragging){translation.X=translation.Y=0;card.Opacity=originalOpacity;Canvas.SetZIndex(card,originalZ);}
            if(commit&&wasDragging&&destination!=null){
                try{drop(source,destination);}catch(Exception error){status.Text=error.Message;}
            }
        }
        card.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,e)=>{
            // The entire card can be grabbed except the independent close button.
            for(var node=e.OriginalSource as DependencyObject;node!=null&&node!=card;node=VisualTreeHelper.GetParent(node))
                if(ReferenceEquals(node,close))return;
            var point=e.GetCurrentPoint(viewport);
            if(pointer.HasValue||e.Pointer.PointerDeviceType==Microsoft.UI.Input.PointerDeviceType.Touch||!point.Properties.IsLeftButtonPressed)return;
            pointer=e.Pointer.PointerId;start=last=point.Position;startOffset=horizontal?viewport.HorizontalOffset:viewport.VerticalOffset;
            // A header/padding press has no Button to capture it; keep tracking
            // that pointer as well, without changing the ordinary open action.
            bool overHandle=false;
            for(var node=e.OriginalSource as DependencyObject;node!=null&&node!=card;node=VisualTreeHelper.GetParent(node))
                if(ReferenceEquals(node,handle)){overHandle=true;break;}
            if(!overHandle&&!card.CapturePointer(e.Pointer))pointer=null;
        }),true);
        card.AddHandler(UIElement.PointerMovedEvent,new PointerEventHandler((_,e)=>{
            if(pointer!=e.Pointer.PointerId)return;
            var point=e.GetCurrentPoint(viewport);last=point.Position;
            if(!point.Properties.IsLeftButtonPressed){Finish(false);return;}
            if(!dragging){
                double dx=last.X-start.X,dy=last.Y-start.Y;
                if((horizontal?Math.Abs(dx):Math.Sqrt(dx*dx+dy*dy))<6)return;
                transferring=true;
                handle.ReleasePointerCapture(e.Pointer);
                bool captured=card.CapturePointer(e.Pointer);
                transferring=false;
                if(!captured){Finish(false);return;}
                dragging=true;originalOpacity=card.Opacity;originalZ=Canvas.GetZIndex(card);
                card.Opacity=.85;Canvas.SetZIndex(card,100);
                timer=new Microsoft.UI.Xaml.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
                timer.Tick+=(_,_)=>{
                    if(!dragging)return;
                    double pos=horizontal?last.X:last.Y,size=horizontal?viewport.ViewportWidth:viewport.ViewportHeight;
                    double amount=pos<36?-12*Math.Clamp((36-pos)/36,0,1):pos>size-36?12*Math.Clamp((pos-size+36)/36,0,1):0;
                    if(amount==0)return;
                    if(horizontal)viewport.ChangeView(Math.Clamp(viewport.HorizontalOffset+amount,0,viewport.ScrollableWidth),null,null,true);
                    else viewport.ChangeView(null,Math.Clamp(viewport.VerticalOffset+amount,0,viewport.ScrollableHeight),null,true);
                    Track();
                };
                timer.Start();
            }
            Track();e.Handled=true;
        }),true);
        card.AddHandler(UIElement.PointerReleasedEvent,new PointerEventHandler((_,e)=>{
            if(pointer!=e.Pointer.PointerId)return;
            if(dragging){last=e.GetCurrentPoint(viewport).Position;Track();Finish(true);card.ReleasePointerCapture(e.Pointer);e.Handled=true;}
            else {Finish(false);card.ReleasePointerCapture(e.Pointer);}
        }),true);
        card.PointerCanceled+=(_,e)=>{if(pointer==e.Pointer.PointerId)Finish(false);};
        card.PointerCaptureLost+=(_,e)=>{if(!transferring&&pointer==e.Pointer.PointerId&&(!dragging||ReferenceEquals(e.OriginalSource,card)))Finish(false);};
        card.Unloaded+=(_,_)=>{if(pointer.HasValue)Finish(false);};
    }
}
