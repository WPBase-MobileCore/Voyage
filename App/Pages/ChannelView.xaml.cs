using System;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.Storage;

namespace Voyage
{
    public sealed partial class ChannelView : UserControl
    {
        const Visibility On=Visibility.Visible, Off=Visibility.Collapsed;
        readonly ObservableCollection<Entry> entries=new ObservableCollection<Entry>();
        CancellationTokenSource request;
        MainPage shell;
        Func<int,CancellationToken,Task<Entry[]>> fetch, parentFetch;
        ItemsWrapGrid wrap;
        bool allowTiles, tiled, busy, auth, pageable, parentPageable, failed;
        int viewPreference=-1;
        int number;
        internal bool More;
        internal string Offset="";
        internal bool AllowTiles=>allowTiles;
        internal bool Tiled=>tiled;
        internal bool ShowingReplies=>parentFetch!=null;

        public ChannelView()
        {
            InitializeComponent();
            Rows.ItemsSource=entries;
            RowMore.Visibility=TileMore.Visibility=Off;
            Rows.Loaded+=(s,e)=>ConnectPull(Rows);
            Tiles.Loaded+=(s,e)=>ConnectPull(Tiles);
            Unloaded+=(s,e)=>StopPull();
        }
        internal void ClearPage()
        {
            Stop();StopPull();entries.Clear();
            fetch=parentFetch=null;sortPicked=null;
            More=false;Offset="";ReplyBar.Visibility=Sort.Visibility=Off;
        }
        internal void Stop()
        {
            var previous=request;
            request=null;busy=false;
            previous?.Cancel();
            previous?.Dispose();
        }
        internal Task Start(MainPage host,bool pages,bool grid,Func<int,CancellationToken,Task<Entry[]>> load)
        {
            shell=host;allowTiles=grid;fetch=load;parentFetch=null;pageable=pages;
            var saved=ApplicationData.Current.LocalSettings.Values;
            viewPreference=saved.ContainsKey("channelCardView")?Convert.ToInt32(saved["channelCardView"]):-1;
            ReplyBar.Visibility=Off;
            Fit(ActualWidth-24);
            return Read(true,false);
        }
        internal string EmptyText="暂无内容";
        internal Task Refresh()=>Read(true,true);
        internal Task Restart()=>Read(true,false);
        internal Task ShowReplies(string label,Func<int,CancellationToken,Task<Entry[]>> load)
        {
            if(parentFetch==null){parentFetch=fetch;parentPageable=pageable;}
            fetch=load;pageable=true;
            ReplyTitle.Text=label;ReplyBar.Visibility=On;Sort.Visibility=Off;
            return Read(true,false);
        }
        internal async void CloseReplies(object sender,RoutedEventArgs e)
        {
            if(parentFetch==null)return;
            fetch=parentFetch;parentFetch=null;pageable=parentPageable;
            ReplyBar.Visibility=Off;if(sortPicked!=null)Sort.Visibility=On;
            await Read(true,false);
        }
        Func<int,Task> sortPicked;
        internal void OfferSort(string[] names,int selected,Func<int,Task> picked)
        {
            sortPicked=null;
            Sort.ItemsSource=names;Sort.SelectedIndex=selected;Sort.Visibility=On;
            sortPicked=picked;
        }
        async void SortChanged(object sender,SelectionChangedEventArgs e)
        {
            if(sortPicked!=null && Sort.SelectedIndex>=0)await sortPicked(Sort.SelectedIndex);
        }
        void PanelReady(object sender,RoutedEventArgs e)
        {
            // Search results may first become visible after the page is loaded.
            wrap=(ItemsWrapGrid)sender;
            Fit(ActualWidth-24);
        }
        void Resize(object sender,SizeChangedEventArgs e)=>Fit(e.NewSize.Width);
        void Fit(double width)
        {
            if(Rows==null || Tiles==null || width<=0)return;
            bool useTiles=allowTiles && (viewPreference<0?width>=490:viewPreference==1);
            if(useTiles!=tiled)
            {
                tiled=useTiles;
                Rows.Visibility=tiled?Off:On;
                Tiles.Visibility=tiled?On:Off;
                Rows.ItemsSource=tiled?null:entries;
                Tiles.ItemsSource=tiled?entries:null;
            }
            ConnectPull(tiled?(ListViewBase)Tiles:Rows);
            if(!tiled || wrap==null)return;
            int columns=Math.Max(2,(int)(width/248));
            wrap.ItemWidth=Math.Floor((width-16)/columns);
            wrap.ItemHeight=Math.Round((wrap.ItemWidth-12)*.5625)+90;
        }
        internal void ToggleViewMode()
        {
            if(!allowTiles)return;
            viewPreference=tiled?0:1;
            ApplicationData.Current.LocalSettings.Values["channelCardView"]=viewPreference;
            Fit(ActualWidth-24);
        }

        // Touch panning belongs to the ScrollViewer: it swallows pointer events once a drag starts, so the pull
        // distance is read from how far the content has been dragged past its top edge.
        const double PullLimit=36;
        ScrollViewer pullViewer;
        UIElement pullContent;
        bool pulling;
        double pullRest;
        DateTime pullReady;
        internal static ScrollViewer FindScrollViewer(DependencyObject root)
        {
            if(root is ScrollViewer)return (ScrollViewer)root;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            {
                var found=FindScrollViewer(VisualTreeHelper.GetChild(root,i));
                if(found!=null)return found;
            }
            return null;
        }
        void ConnectPull(ListViewBase list)
        {
            if(list.Visibility!=On)return;
            var viewer=FindScrollViewer(list);
            if(viewer==null || viewer==pullViewer)return;
            StopPull();
            if(pullViewer!=null)
            {
                pullViewer.DirectManipulationStarted-=PullStarted;
                pullViewer.DirectManipulationCompleted-=PullCompleted;
                pullViewer.ViewChanged-=Scrolled;
            }
            pullViewer=viewer;
            viewer.DirectManipulationStarted+=PullStarted;
            viewer.DirectManipulationCompleted+=PullCompleted;
            viewer.ViewChanged+=Scrolled;
        }
        internal static bool NearEnd(ScrollViewer viewer)=>
            viewer!=null && viewer.ViewportHeight>0 && viewer.ScrollableHeight-viewer.VerticalOffset<viewer.ViewportHeight;
        async void Scrolled(object sender,ScrollViewerViewChangedEventArgs e)=>await Continue();
        // Fetches ahead once less than a screen is left. After a failure only the retry button continues.
        async Task Continue()
        {
            if(!busy && !failed && More && entries.Count>0 && NearEnd(pullViewer))await Read(false);
        }
        double PullPosition()=>pullContent.TransformToVisual(pullViewer).TransformPoint(new Point()).Y;
        void PullStarted(object sender,object e)
        {
            StopPull();
            pullContent=pullViewer.Content as UIElement;
            if(busy || pullContent==null || pullViewer.VerticalOffset>1)return;
            pullRest=PullPosition()+pullViewer.VerticalOffset;pullReady=DateTime.MinValue;
            pulling=true;
            CompositionTarget.Rendering+=PullFrame;
        }
        void PullFrame(object sender,object e)
        {
            double distance=PullPosition()-pullRest;
            bool ready=distance>=PullLimit;
            if(ready)pullReady=DateTime.UtcNow;
            PullHint.Opacity=Math.Max(0,Math.Min(1,distance/PullLimit));
            PullTurn.Angle=ready?180:0;
            PullText.Text=ready?"松开刷新":"下拉刷新";
        }
        async void PullCompleted(object sender,object e)
        {
            // The content springs back before this event, so "released while ready" means it was ready a moment ago.
            bool refresh=pulling && (DateTime.UtcNow-pullReady).TotalMilliseconds<700;
            StopPull();
            if(refresh)await Refresh();
        }
        void StopPull()
        {
            if(pulling)CompositionTarget.Rendering-=PullFrame;
            pulling=false;
            PullHint.Opacity=0;
        }

        async Task Read(bool reset,bool keep=false)
        {
            if(fetch==null)return;
            if(reset)
            {
                Stop();request=new CancellationTokenSource();
                if(!keep)entries.Clear();
            }
            else if(busy || request==null || !More)return;
            var ct=request.Token;
            var cursor=Offset;var more=More;
            if(reset){Offset="";More=pageable;}
            busy=true;auth=failed=false;
            FetchProgress.Visibility=reset?On:Off;FetchProgress.IsIndeterminate=reset;
            Prompt.Visibility=Error.Visibility=Off;
            TileMore.Visibility=RowMore.Visibility=reset?Off:On;
            TileMore.IsEnabled=RowMore.IsEnabled=false;TileMore.Content=RowMore.Content="正在加载…";
            try
            {
                var batch=await fetch(reset?1:number+1,ct);
                ct.ThrowIfCancellationRequested();
                number=reset?1:number+1;
                if(reset)entries.Clear();
                foreach(var row in batch)entries.Add(row);
                if(batch.Length==0)More=false;
                if(entries.Count==0)ShowMessage(EmptyText,false);
                else if(reset)pullViewer?.ChangeView(null,0,null,true);
            }
            catch(Exception) when(ct.IsCancellationRequested){}
            catch(Exception ex)
            {
                Offset=cursor;
                auth=(ex as Fault)?.Kind==Failure.Auth && shell.Api.Account=="";
                if(entries.Count==0)ShowMessage(auth?"登录后即可查看此页":ex.Message,true);
                else
                {
                    More=!reset || more;failed=!reset;
                    Error.Text=ex.Message;Error.Visibility=On;
                }
            }
            finally
            {
                if(!ct.IsCancellationRequested)
                {
                    busy=false;
                    FetchProgress.IsIndeterminate=false;FetchProgress.Visibility=Off;
                    TileMore.IsEnabled=RowMore.IsEnabled=true;TileMore.Content=RowMore.Content=failed?"重试加载":"加载更多";
                    TileMore.Visibility=RowMore.Visibility=More && entries.Count>0?On:Off;
                    // A short page may leave the view unfilled, in which case no scroll event would follow.
                    if(More && !failed)_=Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low,async()=>await Continue());
                }
            }
        }
        void ShowMessage(string text,bool action)
        {
            Message.Text=text;Prompt.Visibility=On;
            Resolve.Visibility=action?On:Off;
            Resolve.Content=auth?"前往登录":"重新加载";
        }
        async void ResolveClick(object sender,RoutedEventArgs e)
        {
            if(auth)shell.Settings(sender,e);else await Read(true);
        }
        async void Next(object sender,RoutedEventArgs e)=>await Read(false);
        async void Open(object sender,ItemClickEventArgs e)
        {
            var entry=(Entry)e.ClickedItem;
            if(entry.Open!=null)await shell.Guard(entry.Open);
        }
    }
}
