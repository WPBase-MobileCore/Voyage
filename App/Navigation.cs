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
        internal readonly Section[] Sections;
        internal Destination(string title,string icon,params Section[] sections)
        {
            Title=title;Icon=icon;Sections=sections;
        }
        internal bool Holds(string section)=>Sections.Any(s=>s.Id==section);
        internal Page Create(MainPage shell,string section)=>
            Sections.Length==1?Sections[0].Create(shell):new HubPage(shell,Sections,section);
    }

    public sealed class Section
    {
        internal readonly string Id;
        internal readonly Func<MainPage,Page> Create;
        public string Title {get;}
        public string Label {get;}
        internal Section(string id,string title,Func<MainPage,Page> create,string label=null){Id=id;Title=title;Create=create;Label=label??title;}
    }

    public sealed partial class MainPage
    {
        // Section ids are stored as the chosen start page, so they must stay stable.
        readonly Destination[] Routes={
            new Destination("首页","\uE80F",
                new Section("recommendations","推荐",s=>new RecommendationsPage(s)),
                new Section("popular","热门",s=>new PopularPage(s)),
                new Section("ranking","排行",s=>new RankingPage(s))),
            new Destination("直播","\uE714",
                new Section("liveFollowing","关注",s=>new LiveFollowingPage(s),"关注的直播"),
                new Section("live","推荐",s=>new LivePage(s),"推荐直播")),
            new Destination("动态","\uE8F2",new Section("activity","动态",s=>new ActivityPage(s))),
            new Destination("历史与收藏","\uE734",
                new Section("history","历史",s=>new HistoryPage(s)),
                new Section("later","稍后再看",s=>new WatchLaterPage(s)),
                new Section("favorites","收藏夹",s=>new FavoritesPage(s))),
            new Destination("搜索","\uE721",new Section("search","搜索",s=>new SearchPage(s)))
        };
        Destination SearchRoute=>Routes[Routes.Length-1];
        Destination current;
        string HomeSection=>settings["homePage"] as string??"recommendations";
        Destination Home=>Routes.FirstOrDefault(r=>r.Holds(HomeSection))??Routes[0];
        int navigation;
        bool? expanded;
        bool homeRefresh=true;
        bool DrawerOpen=>Shell.IsPaneOpen && Shell.DisplayMode!=SplitViewDisplayMode.CompactInline;
        void InitNavigation()
        {
            homeRefresh=Setting("homeRefresh",1)!=0;
            HomeRefresh.IsChecked=homeRefresh;
            GesturePreference.IsChecked=Setting("videoGesture",1)!=0;
            Menu.ItemsSource=Routes.Where(r=>r!=SearchRoute).ToArray();
            InitTiles();
            var choices=Routes.SelectMany(r=>r.Sections).ToArray();
            HomeChoice.ItemsSource=choices;
            HomeChoice.SelectedItem=choices.FirstOrDefault(c=>c.Id==HomeSection)??choices[0];
            HomeChoice.SelectionChanged+=(s,e)=>{
                var selected=HomeChoice.SelectedItem as Section;
                if(selected==null)return;
                settings["homePage"]=selected.Id;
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
            DetailHost.Visibility=details?On:Off;
            if(!details)PageTitle.Text=current?.Title??"bilibili re:uwp";
            Back.Visibility=details?On:Off;
            FindButton.Visibility=!details && current==SearchRoute?Off:On;
            ArrangeBar();
            Layout();
        }
        internal void ArrangeBar()
        {
            if(RefreshButton==null)return;
            HomeButton.Visibility=view!=null || current!=Home || current==SearchRoute || (ChannelHost.Content as HubPage)?.SelectedOther(HomeSection)==true?On:Off;
            var feed=view==null?(ChannelHost.Content as IChannel)?.View:null;
            RefreshButton.Visibility=feed!=null && (current!=Home || homeRefresh)?On:Off;
            ViewButton.Visibility=feed!=null && feed.AllowTiles?On:Off;
        }
        async void RefreshChannel(object sender,RoutedEventArgs e)
        {
            var feed=(ChannelHost.Content as IChannel)?.View;
            if(feed!=null)await feed.Refresh();
        }
        void ToggleView(object sender,RoutedEventArgs e)=>(ChannelHost.Content as IChannel)?.View?.ToggleViewMode();
        async Task Navigate(Destination destination,bool force=false,string section=null)
        {
            if(DrawerOpen)Shell.IsPaneOpen=false;
            if(section==null && destination.Holds("live") && api.Account=="")section="live";
            if(!force && section!=null && current==destination)(ChannelHost.Content as HubPage)?.Select(section);
            if(!force && current==destination && view==null)return;
            int ticket=++navigation;
            page.Cancel();
            if(force)(ChannelHost.Content as IChannel)?.Stop();
            if(Stage.Visibility==On)await StopMedia();
            if(ticket!=navigation)return;
            ResetTabs();history.Clear();view=null;CurrentVideoShare=null;
            Items.ItemsSource=null;Actions.Children.Clear();ShowBusy(false);
            if(force || current!=destination)
            {
                (ChannelHost.Content as IChannel)?.Stop();
                ChannelHost.Content=destination.Create(this,section);
                current=destination;
            }
            foreach(var route in Routes)route.Mark(route==current);
            ShowSection();
        }
        void RefreshPreference(object sender,RoutedEventArgs e)
        {
            if(HomeRefresh==null)return;
            homeRefresh=HomeRefresh.IsChecked==true;
            settings["homeRefresh"]=homeRefresh?1d:0d;
            ArrangeBar();
        }
        void GesturePreferenceChanged(object sender,RoutedEventArgs e)
        {
            if(GesturePreference==null)return;
            settings["videoGesture"]=GesturePreference.IsChecked==true?1d:0d;
            UpdateGestures();
        }
        async void PickPage(object sender,ItemClickEventArgs e)=>await Guard(()=>Navigate((Destination)e.ClickedItem));
        async void GoHome(object sender,RoutedEventArgs e)
        {
            if(Viewer.Visibility==On)ClosePhotos();
            if(Prefs.Visibility==On)CloseSettings();
            await Guard(()=>Navigate(Home,false,HomeSection));
        }
        async void Find(object sender,RoutedEventArgs e)=>await Guard(()=>Navigate(SearchRoute));
        async void GoBack(object sender,RoutedEventArgs e)
        {
            if(Viewer.Visibility==On){ClosePhotos();return;}
            if(Prefs.Visibility==On)
            {
                if(BarragePrefs.Visibility==On)CloseBarrage();
                else if(SocialPrefs.Visibility==On)CloseSocialAccountPage();
                else CloseSettings();
                return;
            }
            if(full){Full(null,null);return;}
            if(DrawerOpen){Shell.IsPaneOpen=false;return;}
            await Guard(async()=>{
                if(view!=null && CommentFeed.ShowingReplies && view.Tab==1 && view.VideoId!=0){CommentFeed.CloseReplies(null,null);return;}
                if(view==null){await Navigate(Home,false,HomeSection);return;}
                if(history.Count==0){await Navigate(current);return;}
                int ticket=++navigation;
                page.Cancel();await StopMedia();
                if(ticket!=navigation || history.Count==0)return;
                var previous=history.Pop();
                Display(previous);
                if(view.Restart!=null)await view.Restart();
            });
        }
    }
}

