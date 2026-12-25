using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Core;
using Windows.Foundation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;

namespace Voyage
{
    public sealed partial class MainPage : Page
    {
        const Visibility Off=Visibility.Collapsed,On=Visibility.Visible;
        readonly Windows.Foundation.Collections.IPropertySet settings=ApplicationData.Current.LocalSettings.Values;
        Bili api;
        internal Bili Api=>api;
        CancellationTokenSource page=new CancellationTokenSource();
        sealed class Listing
        {
            public string Name;
            public int Page;
            public long VideoId;
            public int Tab;
            public bool More;
            public Func<int,CancellationToken,Task> Load;
            public ObservableCollection<Entry> Rows=new ObservableCollection<Entry>();
            public Entry Focus,Person,Uploader;
            public long UploaderId;
            public VideoShare Share;
            public bool Watch;
            public string Facts="",Comments="";
            public Action Tools;
            public Func<Task> Restart;
        }
        readonly Stack<Listing> history=new Stack<Listing>();
        Listing view;
        internal VideoShare CurrentVideoShare { get; private set; }
        internal WatchingVideo Watching { get; private set; }
        TypedEventHandler<DataTransferManager, DataRequestedEventArgs> videoShareHandler;
        bool commentsLoaded, relatedLoaded;
        public MainPage()
        {
            InitializeComponent();
            bubbleTimer.Tick+=(s,e)=>{bubbleTimer.Stop();Bubble.Visibility=Off;};
#if VOYAGE_TEST
            if(Smoke.Automated)api=new Bili();else
#endif
            InitAccounts();
            InitPlayback();InitWatching();
            InitNavigation();
            SystemNavigationManager.GetForCurrentView().BackRequested+=(s,e)=>{
                if(Viewer.Visibility==On || full || Prefs.Visibility==On || DrawerOpen || view!=null || current!=Home){e.Handled=true;GoBack(null,null);}
            };
            Loaded+=async(s,e)=>{
#if VOYAGE_TEST
                Body.Visibility=Stage.Visibility=On; Layout();
                if(await Smoke.Run(Player,this))return;
                Body.Visibility=Off;
                Stage.Visibility=Off;
#endif
                if(current==null)await Guard(()=>Navigate(Home,false,HomeSection));
            };
        }
        internal async Task Guard(Func<Task> action)
        {
            try {await action();}
            catch(OperationCanceledException) { }
            catch(Exception e)
            {
                Toast(e.Message);
            }
        }
        readonly DispatcherTimer bubbleTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3.5)};
        internal void Toast(string text)
        {
            if(string.IsNullOrWhiteSpace(text))return;
            BubbleText.Text=text;Bubble.Visibility=On;
            bubbleTimer.Stop();bubbleTimer.Start();
        }
        Button Link(string name,Func<Task> run,string label=null,Panel host=null)
        {
            bool inline=host!=null;
            var content=new StackPanel();
            if(!inline && name=="投币")
            {
                var coin=new Grid{Width=20,Height=20,HorizontalAlignment=HorizontalAlignment.Center};
                var face=new TextBlock{Text="币",FontSize=11,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
                var ring=new Windows.UI.Xaml.Shapes.Ellipse{StrokeThickness=1.4};
                ring.SetBinding(Windows.UI.Xaml.Shapes.Shape.StrokeProperty,new Windows.UI.Xaml.Data.Binding{Source=face,Path=new PropertyPath("Foreground")});
                coin.Children.Add(ring);
                coin.Children.Add(face);
                content.Children.Add(coin);
            }
            else if(!inline) content.Children.Add(new FontIcon{Glyph=ActionIcons[name],FontSize=20});
            content.Children.Add(new TextBlock{Text=label??name,FontSize=inline?14:12,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,inline?0:4,0,0)});
            var btn=new Button{Content=content,Style=(Style)Resources["Link"],MinWidth=inline?72:(view!=null && view.VideoId!=0?56:64),Padding=inline?new Thickness(8,4,8,4):new Thickness(4,7,4,7)};
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(btn,name);
            (host??Actions).Children.Add(btn);
            if(run!=null)btn.Click+=async(o,e)=>{btn.IsEnabled=false;try{await Guard(run);}finally{btn.IsEnabled=true;}};
            return btn;
        }

        void ShareMenu()
        {
            var token=page.Token;
            var menu=new MenuFlyout();
            Action<string,Func<Task>> add=(title,run)=>{
                var item=new MenuFlyoutItem{Text=title};
                item.Click+=async(s,e)=>{if(!token.IsCancellationRequested)await Guard(run);};
                menu.Items.Add(item);
            };
            add("系统分享",()=>ShareVideoAsync(CurrentVideoShare,false));
            add("分享到 Social",()=>ShareVideoAsync(CurrentVideoShare,true));
            add("复制链接",()=>CopyVideoLinkAsync(CurrentVideoShare));
            menu.Items.Add(new MenuFlyoutSeparator());
            add("观看状态共享设置",ConfigureWatching);
            Link("分享",null).Flyout=menu;
        }

        void ShowVideoOwner()
        {
            UploaderFollow.Children.Clear();
            VideoOwner.DataContext=view.Uploader;
            VideoOwner.Visibility=view.Uploader==null?Off:On;
            if(view.Uploader!=null)FollowLink(view.UploaderId,UploaderFollow);
        }
        async void OpenVideoOwner(object sender,RoutedEventArgs e)
        {
            long mid=view?.UploaderId??0;
            if(mid>0)await Guard(()=>User(mid));
        }

        internal async Task ShareVideoAsync(VideoShare share, bool social)
        {
            if (share == null) return;
            var token=page.Token;
            string envelope=null;
            if(social){
                using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8)))
                    try{envelope=await MegaApp.Sdk.Uwp.CardDraft.CreateAsync(this.social,share.Card,timeout.Token);}
                    catch{Toast("未能创建私有分享草稿，将使用本地卡片");}
            }
            token.ThrowIfCancellationRequested();
            if(share!=CurrentVideoShare)return;
            var manager = DataTransferManager.GetForCurrentView();
            if (videoShareHandler != null) manager.DataRequested -= videoShareHandler;
            videoShareHandler = (sender, args) =>
            {
                args.Request.Data.Properties.Title = share.Summary;
                args.Request.Data.SetText(social ? share.Card : share.Summary + "\n" + share.Url);
                args.Request.Data.SetWebLink(new Uri(share.Url));
                if(envelope!=null)args.Request.Data.SetData(MegaApp.Sdk.Uwp.MegaSystemShare.CustomFormat,envelope);
                else if (social) args.Request.Data.SetData(MegaApp.Sdk.Uwp.PortableCard.Format, share.Card);
                manager.DataRequested -= videoShareHandler;
                videoShareHandler = null;
            };
            manager.DataRequested += videoShareHandler;
            DataTransferManager.ShowShareUI();
            await Task.CompletedTask;
        }

        internal Task CopyVideoLinkAsync(VideoShare share)
        {
            if (share == null) return Task.CompletedTask;
            var data = new DataPackage();
            data.SetText(share.Url);
            Clipboard.SetContent(data);
            Toast("已复制视频链接");
            return Task.CompletedTask;
        }
        internal void SetWatchingVideo(VideoShare share, string state)
        {
            Watching = share == null ? null : new WatchingVideo
            {
                Title = share.Title,
                Part = share.Part,
                Url = share.Url,
                State = state,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            settings.Remove("Voyage.WatchingVideo.v1");
        }
        static readonly Dictionary<string,string> ActionIcons=new Dictionary<string,string>{
            {"点赞","\uE8E1"},{"收藏","\uE734"},{"稍后再看","\uE823"},{"关注","\uE8FA"},{"动态","\uE8F2"},
            {"观看状态","\uE7B3"},{"分享","\uE72D"},{"链接","\uE71B"},{"Social","\uE8F2"}
        };
        static string Clean(string s)=>WebUtility.HtmlDecode(Regex.Replace(s??"","<[^>]*>","")).Trim();
        internal static string Field(JToken row,params string[] keys)
        {
            foreach(var k in keys)
            {
                var token=row?.SelectToken(k);
                if(token!=null && token.Type!=JTokenType.Null && token.ToString()!="")return token.ToString();
            }
            return "";
        }
        internal static string When(JToken seconds)
        {
            long value;
            if(!long.TryParse(seconds?.ToString(),out value) || value<=0)return "";
            var at=DateTimeOffset.FromUnixTimeSeconds(value).ToLocalTime();
            var gone=DateTimeOffset.Now-at;
            if(gone.TotalMinutes<1)return "刚刚";
            if(gone.TotalHours<1)return (int)gone.TotalMinutes+" 分钟前";
            if(gone.TotalDays<1)return (int)gone.TotalHours+" 小时前";
            return at.ToString(at.Year==DateTimeOffset.Now.Year?"M-d HH:mm":"yyyy-M-d");
        }
        static string Url(string s)=>string.IsNullOrEmpty(s)?"":s.StartsWith("//")?"https:"+s:s.Replace("http://","https://");
        static string Clock(double seconds)=>TimeSpan.FromSeconds(Math.Max(0,seconds)).ToString(seconds>=3600?@"h\:mm\:ss":@"mm\:ss");
        internal Entry Make(string title,string detail,Func<Task> run=null,string image="",string badge="",int lines=2)
        {
            return new Entry{Title=Clean(title),Detail=Clean(detail),Open=run,Image=Url(image),Badge=badge,Lines=lines,Width=ActualWidth>=760?156:112};
        }
        internal Entry[] Cards(JToken rows,string kind="video")
        {
            if(!(rows is JArray))throw new Fault(Failure.Contract,"缺少列表字段");
            var result=new List<Entry>();
            Action<string,string,Func<Task>,string,string> add=(a,b,c,d,e)=>result.Add(Make(a,b,c,d,e));
            foreach(var r in rows)
            {
                if(Field(r,"goto")!="" && Field(r,"goto")!="av")continue;
                var img=Field(r,"pic","cover","user_cover","room_cover","keyframe","system_cover","face","upic");
                var title=Field(r,"title","uname","name");
                var author=Field(r,"owner.name","author","uname","upper.name","author_name","areas");
                var views=Field(r,"stat.view","play","cnt_info.play","online","text_small");
                var desc=author+(views!=""?"   ·   "+Count(views)+(kind=="live_room"?" 人气":" 播放"):"");
                if(kind=="live_room")
                {
                    long room;
                    if(long.TryParse(Field(r,"roomid","room_id"),out room))
                        add(title,desc,()=>OpenRoom(room),img,"直播");
                }
                else if(kind=="article")
                {
                    long id;
                    if(!long.TryParse(Field(r,"id"),out id))continue;
                    var cover=(string)(r["image_urls"] as JArray)?.FirstOrDefault()??"";
                    add(title,(author==""?"":author+"   ·   ")+Count(r["view"])+" 阅读",()=>OpenArticle(id),cover,"图文");
                }
                else if(kind=="bili_user")
                    add(title,Field(r,"usign","fans"),()=>User((long)r["mid"]),img,"UP");
                else if(kind=="media_bangumi")
                    add(title,Field(r,"index_show","areas"),()=>Season((long)r["season_id"]),img,"番剧");
                else
                {
                    var bv=Field(r,"bvid","bv_id","history.bvid","aid","id");
                    if(bv=="")continue;
                    var duration=Field(r,"duration");double sec;
                    if(double.TryParse(duration,out sec))duration=Clock(sec);
                    add(title,desc,()=>Video(bv),img,duration);
                }
            }
            return result.ToArray();
        }
        void Add(string title,string detail,Func<Task> run=null,string image="",string badge="",int lines=2)
            =>view.Rows.Add(Make(title,detail,run,image,badge,lines));
        void AddCards(JToken rows)
        {
            foreach(var item in Cards(rows))view.Rows.Add(item);
        }
        void Display(Listing list)
        {
            ResetTabs();
            page.Cancel();page=new CancellationTokenSource();
            view=list;Items.ItemsSource=list.Rows;
            CurrentVideoShare=list.Share;
            ShowHeading();Actions.Children.Clear();list.Tools?.Invoke();
            Profile.DataContext=list.Person;Profile.Visibility=list.Person==null?Off:On;
            ShowSection();
            ArrangeTabs();
            More.Visibility=list.More?On:Off;
            ShowBusy(false);loading=loadFailed=false;EmptyNote.Visibility=Off;
            if(list.Focus!=null)Items.ScrollIntoView(list.Focus);
            Layout();
        }
        void ShowHeading()
        {
            Heading.Text=view.Name;Facts.Text=view.Facts;
            Heading.Visibility=view.Watch?On:Off;
            Facts.Visibility=view.Facts==""?Off:On;
            ShowVideoOwner();
            StageTitle.Text=view.Name;
            PageTitle.Text=view.Watch?(view.VideoId!=0?"视频":"直播"):view.Name;
        }
        void ShowBusy(bool on){Busy.IsIndeterminate=on;Busy.Visibility=on?On:Off;}
        void ShowNote(string text,bool retry)
        {
            if(view.Rows.Count>0){Toast(text);return;}
            ListNote.Text=text;EmptyNote.Visibility=On;ListRetry.Visibility=retry?On:Off;
        }
        async Task Browse(string name,Func<int,CancellationToken,Task> fetch,bool more=false,Action tools=null,bool watch=false)
        {
            if(view!=null)
            {
                if(history.Count>=8)history.Clear();
                history.Push(view);
            }
            var ticket=++navigation;
            page.Cancel();ResetTabs();
            if(Stage.Visibility==On) await StopMedia();
            if(ticket!=navigation)return;
            Display(new Listing{Name=name,Load=fetch,More=more,Tools=tools,Watch=watch});
            await Load();
        }
        void ResetTabs()
        {
            StopStageSlide();
            CommentFeed.ClearPage();RelatedFeed.ClearPage();
            commentsLoaded=relatedLoaded=false;
        }
        void ArrangeTabs()
        {
            bool video=view.VideoId!=0;
            if(video && VideoTab.Content==null){PlainDetail.Children.Remove(Shelf);VideoTab.Content=Shelf;}
            else if(!video && VideoTab.Content!=null){VideoTab.Content=null;PlainDetail.Children.Add(Shelf);}
            PlainDetail.Visibility=video?Off:On;
            DetailPivot.Visibility=video?On:Off;
            if(!video)return;
            CommentTab.Header=view.Comments==""||view.Comments=="0"?"评论":"评论 "+view.Comments;
            if(DetailPivot.SelectedIndex!=view.Tab)DetailPivot.SelectedIndex=view.Tab;
            SelectTab(view.Tab);
        }
        void DetailTab(object sender,SelectionChangedEventArgs e)
        {
            if(view==null || view.VideoId==0 || DetailPivot.SelectedIndex<0)return;
            if(!full && view.Tab!=DetailPivot.SelectedIndex)SelectTab(DetailPivot.SelectedIndex);
        }
        async void SelectTab(int selected)
        {
            if(view==null || view.VideoId==0 || selected<0)return;
            long pivotAid=view.VideoId;
            if(!swiping)swipeOrigin=view.Tab;
            view.Tab=selected;
            if(mobile && Stage.Visibility==On)FollowOrientation();
            Layout();SlideStage();
            if(selected==0 || (selected==1?commentsLoaded:relatedLoaded))return;
            try
            {
                if(selected==1)
                {
                    commentsLoaded=true;
                    Func<Task> open=()=>{
                        int mode=CommentMode;
                        return CommentFeed.Start(this,true,false,(n,ct)=>TopComments(pivotAid,mode,n,ct));
                    };
                    CommentFeed.OfferSort(new[]{"最热","最新"},CommentMode==2?1:0,i=>{settings["commentMode"]=i==1?2d:3d;return open();});
                    await open();
                }
                else
                {
                    relatedLoaded=true;
                    await RelatedFeed.Start(this,false,true,async(n,ct)=>{
                        var rows=await api.Related(pivotAid,ct);ct.ThrowIfCancellationRequested();return Cards(rows);
                    });
                }
            }
            catch(Exception ex){Toast(ex.Message);}
        }
        int CommentMode=>Setting("commentMode",3)==2?2:3;
        async Task<Entry[]> TopComments(long video,int mode,int page,CancellationToken ct)
        {
            var result=await api.Comments(video.ToString(),1,mode,page==1?"":CommentFeed.Offset,ct);ct.ThrowIfCancellationRequested();
            var cursor=result["cursor"];
            if(cursor==null)throw new Fault(Failure.Contract,"缺少评论字段");
            CommentFeed.Offset=Field(cursor,"pagination_reply.next_offset");
            CommentFeed.More=(bool?)cursor["is_end"]!=true && CommentFeed.Offset!="";
            var rows=(result["replies"] as JArray??new JArray()).AsEnumerable();
            if(page==1)rows=(result["top_replies"] as JArray??new JArray()).Concat(rows);
            return CommentRows(rows,root=>OpenReplies(video,root));
        }
        async Task<Entry[]> ThreadReplies(long video,long root,int page,CancellationToken ct)
        {
            var result=await api.Replies(video.ToString(),1,root,page,ct);ct.ThrowIfCancellationRequested();
            return CommentRows(result["replies"] as JArray??new JArray());
        }
        Entry[] CommentRows(IEnumerable<JToken> replies,Func<long,Task> open=null)
        {            return replies.Select(r=>{
                long count=open==null?0:(long?)r["rcount"]??0,mid=(long?)r["mid"]??0,id=(long)r["rpid"];
                var row=Make(Field(r,"content.message"),When(r["ctime"])+"   ·   "+Field(r,"like")+" 赞",null,"",count>0?"查看 "+count+" 条回复":"");
                row.Kind=EntryKind.Comment;
                row.Author=Field(r,"member.uname");row.Avatar=Url(Field(r,"member.avatar"));
                var pictures=r.SelectTokens("content.pictures[*].img_src").Select(p=>Url((string)p)).ToArray();
                row.Images=pictures;row.OpenImage=i=>ShowPhotos(pictures,i);
                row.ViewAuthor=new Tap(async()=>await Guard(()=>User(mid)));
                if(count>0)row.Open=()=>open(id);
                return row;
            }).ToArray();
        }
        Task OpenReplies(long video,long root)
        {
            return CommentFeed.ShowReplies("全部回复",(n,ct)=>ThreadReplies(video,root,n,ct));
        }
        bool loading,loadFailed;
        ScrollViewer itemScroller;
        async void ItemsScrolled(object sender,ScrollViewerViewChangedEventArgs e)=>await ContinueItems();
        async Task ContinueItems()
        {
            // The list has no visual tree until the details are first shown.
            if(itemScroller==null && (itemScroller=ChannelView.FindScrollViewer(Items))!=null)itemScroller.ViewChanged+=ItemsScrolled;
            if(!loading && !loadFailed && view!=null && view.More && view.Rows.Count>0 && ChannelView.NearEnd(itemScroller))await Guard(Load);
        }
        async Task Load()
        {
            var list=view;var ct=page.Token;
            loading=true;loadFailed=false;
            More.Visibility=EmptyNote.Visibility=Off;ShowBusy(true);
            int before=list.Rows.Count;
            try
            {
                await list.Load(list.Page+1,ct);
                ct.ThrowIfCancellationRequested();
                list.Page++;
                if(list.Rows.Count==before)
                {
                    list.More=false;
                    if(before==0)ShowNote("暂无内容",false);
                }
            }
            catch(Exception) when(ct.IsCancellationRequested){ }
            catch(Exception ex)
            {
                list.More=true;loadFailed=true;
                while(list.Rows.Count>before)list.Rows.RemoveAt(before);
                ShowNote(ex.Message,true);
            }
            finally
            {
                if(!ct.IsCancellationRequested)
                {
                    loading=false;ShowBusy(false);
                    More.Content=loadFailed?"重试加载":"加载更多";
                    More.Visibility=list.More && list.Rows.Count>0?On:Off;
                    if(list.More && !loadFailed)_=Dispatcher.RunAsync(CoreDispatcherPriority.Low,async()=>await ContinueItems());
                }
            }
        }
        async void Next(object sender,RoutedEventArgs e){await Guard(Load);}
        async void OpenItem(object sender,ItemClickEventArgs e)
        {
            var row=(Entry)e.ClickedItem;view.Focus=row;if(row.Open!=null)await Guard(row.Open);
        }
        internal Task User(long mid)=>Browse(api.Account==mid.ToString()?"我的主页":"个人主页",async(n,ct)=>{
            if(n==1)
            {
                JToken p;
                try { p=await api.Profile(mid,ct); }
                catch(Fault) when(api.Account==mid.ToString() && !ct.IsCancellationRequested)
                {
                    p=await api.Me(ct);
                }
                ct.ThrowIfCancellationRequested();
                var level=Field(p,"level","level_info.current_level");
                view.Person=Make(Field(p,"name","uname"),Field(p,"sign"),null,Field(p,"face"),
                    "UID "+mid+(level==""?"":"    ·    LV "+level));
                Profile.DataContext=view.Person;Profile.Visibility=On;
            }
            var videos=await api.Uploads(mid,n,ct);ct.ThrowIfCancellationRequested();
            AddCards(videos.SelectToken("list.vlist"));
            view.More=(int?)videos.SelectToken("page.count")>view.Rows.Count;
        },true,()=>{
            FollowLink(mid);
            Link("动态",()=>Space(mid));
        });
        internal Task Season(long id)=>Browse("番剧选集",async(n,ct)=>{
            var d=await api.Season(id,ct);ct.ThrowIfCancellationRequested();
            foreach(var ep in d["episodes"])
                Add(Field(ep,"title")+"  "+Field(ep,"long_title"),Field(d,"title"),()=>Video(Field(ep,"bvid","aid"),(long)ep["id"],(long)ep["cid"]),Field(ep,"cover"));
        });
        internal Entry[] FolderRows(JToken folders,long aid)
        {
            var rows=new List<Entry>();
            foreach(var f in folders["list"] as JArray ?? new JArray())
            {
                var id=(long)f["id"];
                var name=Field(f,"title");
                rows.Add(Make(name,Field(f,"media_count")+" 个视频",()=>aid==0?
                    Browse(name,async(i,t)=>{var data=await api.Favorites(id,i,t);t.ThrowIfCancellationRequested();AddCards(data["medias"]);},true)
                    :Change("收藏",()=>api.Favorite(aid,id,page.Token))));
            }
            return rows.ToArray();
        }
        async Task Change(string label,Func<Task<JToken>> call)
        {
            await call();Toast(label=="稍后再看"?"已加入稍后再看":label+"成功");
        }
    }

    internal sealed class WatchingVideo
    {
        internal string Title { get; set; }
        internal string Part { get; set; }
        internal string Url { get; set; }
        internal string State { get; set; }
        internal DateTimeOffset UpdatedAt { get; set; }
    }
}

