using System;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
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
        Func<int,CancellationToken,Task<Entry[]>> fetch;
        ItemsWrapGrid wrap;
        ScrollViewer pullViewer;
        uint pullPointer;
        double pullStart;
        bool pullArmed;
        bool allowTiles, tiled, busy, auth;
        int viewPreference=-1;
        int number;
        string description;
        Func<int,CancellationToken,Task<Entry[]>> parentFetch;
        internal bool More;
        internal string Offset="";
        internal void SetRefreshVisible(bool visible)=>Refresh.Visibility=visible?On:Off;

        public ChannelView()
        {
            InitializeComponent();
            Rows.ItemsSource=entries;
            RowMore.Visibility=TileMore.Visibility=Off;
            Rows.Loaded+=(s,e)=>ConnectPull(Rows);
            Tiles.Loaded+=(s,e)=>ConnectPull(Tiles);
        }
        internal void Stop()
        {
            var previous=request;
            request=null;
            previous?.Cancel();
            previous?.Dispose();
        }
        internal Task Start(MainPage host,string label,bool pages,bool grid,Func<int,CancellationToken,Task<Entry[]>> load)
        {
            shell=host;description=label;allowTiles=grid;fetch=load;parentFetch=null;
            ViewMode.Visibility=grid?On:Off;
            viewPreference=ApplicationData.Current.LocalSettings.Values.ContainsKey("channelCardView")
                ? Convert.ToInt32(ApplicationData.Current.LocalSettings.Values["channelCardView"]):-1;
            ReturnLabel.Visibility=Off;RefreshGlyph.Visibility=On;
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(Refresh,"刷新");
            pageable=pages;
            Fit(ActualWidth-24);
            return Read(true);
        }
        internal Task ShowReplies(string label,Func<int,CancellationToken,Task<Entry[]>> load)
        {
            parentFetch=fetch;description=label;allowTiles=false;fetch=load;pageable=false;
            ReturnLabel.Visibility=On;RefreshGlyph.Visibility=Off;
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(Refresh,"返回评论");
            return Read(true);
        }
        bool pageable;
        void PanelReady(object sender,RoutedEventArgs e)
        {
            // Search results may first become visible after the page is loaded.
            wrap=(ItemsWrapGrid)sender;
            Fit(ActualWidth-24);
        }
        void Resize(object sender,SizeChangedEventArgs e)=>Fit(e.NewSize.Width);
        void Fit(double width)
        {
            if(Rows==null || Tiles==null)return;
            bool useTiles=allowTiles && (viewPreference<0?width>=490:viewPreference==1);
            if(useTiles!=tiled)
            {
                tiled=useTiles;
                Rows.Visibility=tiled?Off:On;
                Tiles.Visibility=tiled?On:Off;
                Rows.ItemsSource=tiled?null:entries;
                Tiles.ItemsSource=tiled?entries:null;
            }
            ConnectPull(tiled?(DependencyObject)Tiles:Rows);
            if(!tiled)return;
            if(wrap==null)return;
            int columns=Math.Max(2,(int)(width/248));
            wrap.ItemWidth=Math.Floor((width-16)/columns);
            wrap.ItemHeight=Math.Round((wrap.ItemWidth-12)*.5625)+90;
        }
        void ToggleViewMode(object sender,RoutedEventArgs e)
        {
            if(!allowTiles)return;
            viewPreference=tiled?0:1;
            ApplicationData.Current.LocalSettings.Values["channelCardView"]=viewPreference;
            Fit(ActualWidth-24);
        }
        static ScrollViewer FindScrollViewer(DependencyObject root)
        {
            if(root is ScrollViewer)return (ScrollViewer)root;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            {
                var found=FindScrollViewer(VisualTreeHelper.GetChild(root,i));
                if(found!=null)return found;
            }
            return null;
        }
        void ConnectPull(DependencyObject list)
        {
            if(list is FrameworkElement && ((FrameworkElement)list).Visibility!=On)return;
            var viewer=FindScrollViewer(list);
            if(viewer==null || viewer==pullViewer)return;
            pullViewer=viewer;
            viewer.AddHandler(PointerPressedEvent,new PointerEventHandler(PullPressed),true);
            viewer.AddHandler(PointerMovedEvent,new PointerEventHandler(PullMoved),true);
            viewer.AddHandler(PointerReleasedEvent,new PointerEventHandler(PullReleased),true);
            viewer.AddHandler(PointerCanceledEvent,new PointerEventHandler(PullCanceled),true);
        }
        void PullPressed(object sender,PointerRoutedEventArgs e)
        {
            pullArmed=e.Pointer.PointerDeviceType==Windows.Devices.Input.PointerDeviceType.Touch && pullViewer!=null && pullViewer.VerticalOffset<=1;
            if(!pullArmed)return;
            pullPointer=e.Pointer.PointerId;
            pullStart=e.GetCurrentPoint(pullViewer).Position.Y;
        }
        void PullMoved(object sender,PointerRoutedEventArgs e)
        {
            if(!pullArmed || e.Pointer.PointerId!=pullPointer)return;
            var point=e.GetCurrentPoint(pullViewer);
            if(point.Position.Y-pullStart>=72 && pullViewer.VerticalOffset<=1)Summary.Text=description+"  ·  松开刷新";
        }
        async void PullReleased(object sender,PointerRoutedEventArgs e)
        {
            if(!pullArmed || e.Pointer.PointerId!=pullPointer)return;
            var point=e.GetCurrentPoint(pullViewer);
            bool refresh=point.Position.Y-pullStart>=72 && pullViewer.VerticalOffset<=1;
            pullArmed=false;Summary.Text=description;
            if(refresh)await Read(true);
        }
        void PullCanceled(object sender,PointerRoutedEventArgs e)
        {
            if(e.Pointer.PointerId!=pullPointer)return;
            pullArmed=false;Summary.Text=description;
        }
        async Task Read(bool reset)
        {
            if(reset)
            {
                Stop();request=new CancellationTokenSource();
                number=0;Offset="";More=pageable;entries.Clear();
            }
            else if(busy || request==null || !More)return;
            var ct=request.Token;
            busy=true;auth=false;
            Summary.Text=description;
            Refresh.IsEnabled=false;
            FetchProgress.Visibility=On;FetchProgress.IsIndeterminate=true;
            Prompt.Visibility=Error.Visibility=TileMore.Visibility=RowMore.Visibility=Off;
            var cursor=Offset;
            try
            {
                var batch=await fetch(number+1,ct);
                ct.ThrowIfCancellationRequested();
                number++;
                foreach(var row in batch)entries.Add(row);
                if(batch.Length==0)More=false;
                if(entries.Count==0)ShowMessage("暂无内容",false);
                else Summary.Text=description+"  ·  "+entries.Count+" 项";
                TileMore.Content=RowMore.Content="加载更多";
            }
            catch(Exception) when(ct.IsCancellationRequested){}
            catch(Exception ex)
            {
                Offset=cursor;
                auth=(ex as Fault)?.Kind==Failure.Auth && shell.Api.Account=="";
                if(entries.Count==0)ShowMessage(auth?"登录后即可查看此页":ex.Message,true);
                else
                {
                    More=true;
                    Error.Text=ex.Message;Error.Visibility=On;
                    TileMore.Content=RowMore.Content="重试加载";
                }
            }
            finally
            {
                if(!ct.IsCancellationRequested)
                {
                    busy=false;Refresh.IsEnabled=true;
                    FetchProgress.IsIndeterminate=false;FetchProgress.Visibility=Off;
                    TileMore.Visibility=RowMore.Visibility=More && entries.Count>0?On:Off;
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
        async void Reload(object sender,RoutedEventArgs e)
        {
            if(parentFetch!=null)
            {
                fetch=parentFetch;parentFetch=null;description="视频评论";
                ReturnLabel.Visibility=Off;RefreshGlyph.Visibility=On;
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(Refresh,"刷新");
            }
            await Read(true);
        }
        async void Open(object sender,ItemClickEventArgs e)
        {
            var entry=(Entry)e.ClickedItem;
            if(entry.Open!=null)await shell.Guard(entry.Open);
        }
    }
}
