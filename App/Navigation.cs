using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Voyage
{
    public sealed class Destination : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        public Visibility Highlight {get;private set;}=Visibility.Collapsed;
        internal void Mark(bool selected)
        {
            Highlight=selected?Visibility.Visible:Visibility.Collapsed;
            PropertyChanged?.Invoke(this,new System.ComponentModel.PropertyChangedEventArgs(nameof(Highlight)));
        }
        public string Title {get;}
        public string Icon {get;}
        internal readonly string Id;
        internal readonly Func<MainPage,Page> Create;
        internal Destination(string id,string title,string icon,Func<MainPage,Page> create)
        {
            Id=id;Title=title;Icon=icon;Create=create;
        }
    }

    public sealed partial class MainPage
    {
        readonly Destination[] Routes={
            new Destination("popular","热门","\uE7C1",s=>new PopularPage(s)),
            new Destination("recommendations","推荐","\uE8F1",s=>new RecommendationsPage(s)),
            new Destination("ranking","排行","\uE9D2",s=>new RankingPage(s)),
            new Destination("live","直播","\uE714",s=>new LivePage(s)),
            new Destination("activity","动态","\uE8F2",s=>new ActivityPage(s)),
            new Destination("search","搜索","\uE721",s=>new SearchPage(s)),
            new Destination("history","历史","\uE81C",s=>new HistoryPage(s)),
            new Destination("later","稍后再看","\uE823",s=>new WatchLaterPage(s)),
            new Destination("favorites","收藏夹","\uE734",s=>new FavoritesPage(s))
        };
        Destination current;
        Destination Home=>Routes.FirstOrDefault(r=>r.Id==settings["homePage"] as string)??Routes[0];
        int navigation;
        bool? expanded;
        bool homeRefresh=true;
        bool DrawerOpen=>Shell.IsPaneOpen && Shell.DisplayMode!=SplitViewDisplayMode.CompactInline;
        void InitNavigation()
        {
            homeRefresh=Setting("homeRefresh",1)!=0;
            HomeRefresh.IsChecked=homeRefresh;
            GesturePreference.IsChecked=Setting("videoGesture",1)!=0;
            Menu.ItemsSource=Routes;
            InitTiles();
            HomeChoice.ItemsSource=Routes;
            HomeChoice.SelectedItem=Home;
            HomeChoice.SelectionChanged+=(s,e)=>{
                var selected=HomeChoice.SelectedItem as Destination;
                if(selected==null)return;
                settings["homePage"]=selected.Id;
                (ChannelHost.Content as IChannel)?.SetHomeRefresh(current!=Home || homeRefresh);
                ShowSection();
            };
        }
        void ArrangeShell()
        {
            if(Shell==null || Header==null)return;
            bool wide=ActualWidth>=780;
            bool compact=ActualWidth>=610;
            var mode=full || view!=null || !compact?SplitViewDisplayMode.Overlay:
                     wide?SplitViewDisplayMode.CompactInline:SplitViewDisplayMode.CompactOverlay;
            if(Shell.DisplayMode!=mode)
            {
                Shell.IsPaneOpen=false;
                Shell.DisplayMode=mode;
                Shell.IsPaneOpen=mode==SplitViewDisplayMode.CompactInline && (expanded??true);
            }
            Hamburger.Visibility=mode==SplitViewDisplayMode.Overlay && view==null?On:Off;
            PageTitle.Margin=new Thickness(mode!=SplitViewDisplayMode.Overlay?18:0,0,0,0);
        }
        void ToggleMenu(object sender,RoutedEventArgs e)
        {
            Shell.IsPaneOpen=!Shell.IsPaneOpen;
            if(Shell.DisplayMode==SplitViewDisplayMode.CompactInline)expanded=Shell.IsPaneOpen;
        }
        void ShowSection()
        {
            bool details=view!=null;
            ChannelHost.Visibility=details?Off:On;
            Body.Visibility=details?On:Off;
            Notice.Visibility=details && !full?On:Off;
            PageTitle.Text=details?"视频详情":current?.Title??"bilibili re:uwp";
            Back.Visibility=details?On:Off;
            HomeButton.Visibility=details || current!=Home?On:Off;
            FindButton.Visibility=!details && current?.Id=="search"?Off:On;
            Layout();
        }
        async Task Navigate(Destination destination,bool force=false)
        {
            if(DrawerOpen)Shell.IsPaneOpen=false;
            if(!force && current==destination && view==null)return;
            int ticket=++navigation;
            page.Cancel();
            if(Stage.Visibility==On)await StopMedia();
            if(ticket!=navigation)return;
            ResetTabs();history.Clear();view=null;
            Items.ItemsSource=null;Actions.Children.Clear();Status.Text="";Busy.IsIndeterminate=false;
            if(force || current!=destination)
            {
                (ChannelHost.Content as IChannel)?.Stop();
                ChannelHost.Content=destination.Create(this);
                current=destination;
            }
            (ChannelHost.Content as IChannel)?.SetHomeRefresh(current!=Home || homeRefresh);
            foreach(var route in Routes)route.Mark(route==current);
            ShowSection();
        }
        void RefreshPreference(object sender,RoutedEventArgs e)
        {
            if(HomeRefresh==null)return;
            homeRefresh=HomeRefresh.IsChecked==true;
            settings["homeRefresh"]=homeRefresh?1d:0d;
            (ChannelHost.Content as IChannel)?.SetHomeRefresh(current!=Home || homeRefresh);
        }
        void GesturePreferenceChanged(object sender,RoutedEventArgs e)
        {
            if(GesturePreference!=null)settings["videoGesture"]=GesturePreference.IsChecked==true?1d:0d;
        }
        async void PickPage(object sender,ItemClickEventArgs e)=>await Guard(()=>Navigate((Destination)e.ClickedItem));
        async void GoHome(object sender,RoutedEventArgs e)=>await Guard(()=>Navigate(Home));
        async void Find(object sender,RoutedEventArgs e)=>await Guard(()=>Navigate(Routes.First(r=>r.Id=="search")));
        async void GoBack(object sender,RoutedEventArgs e)
        {
            if(Prefs.Visibility==On){CloseSettings();return;}
            if(full){Full(null,null);return;}
            if(DrawerOpen){Shell.IsPaneOpen=false;return;}
            await Guard(async()=>{
                if(view==null){await Navigate(Home);return;}
                if(history.Count==0){await Navigate(current);return;}
                int ticket=++navigation;
                page.Cancel();await StopMedia();
                if(ticket!=navigation)return;
                Display(history.Pop());
                if(view.Restart!=null)await view.Restart();
            });
        }
    }
}
