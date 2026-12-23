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

namespace Voyage
{
    public sealed class Entry
    {
        internal Func<Task> Open;
        internal string Image;
        public string Title {get;set;}
        public string Detail {get;set;}
        public string Badge {get;set;}
        public int Lines {get;set;}
        public double Width {get;set;}
        public double Height => Width*.5625;
        public Visibility ShowImage => Badge=="UP" || string.IsNullOrEmpty(Image)?Visibility.Collapsed:Visibility.Visible;
        public Visibility ShowAvatar => Badge=="UP"?Visibility.Visible:Visibility.Collapsed;
        static readonly Dictionary<string,BitmapImage> cache=new Dictionary<string,BitmapImage>();
        public BitmapImage Cover
        {
            get
            {
                Uri uri;
                if(!Uri.TryCreate(Image,UriKind.Absolute,out uri) || uri.Scheme!="https") return null;
                BitmapImage image;
                if(!cache.TryGetValue(Image,out image))
                {
                    if(cache.Count>=36) cache.Remove(cache.Keys.First());
                    image=new BitmapImage {DecodePixelWidth=300,UriSource=uri};
                    cache.Add(Image,image);
                }
                return image;
            }
        }
    }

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
            public Entry Focus,Person;
            public Action Tools;
            public Func<Task> Restart;
        }
        readonly Stack<Listing> history=new Stack<Listing>();
        Listing view;
        bool commentsLoaded, relatedLoaded;
        public MainPage()
        {
            InitializeComponent();
            InitAccounts();
            InitPlayback();
            InitNavigation();
            SystemNavigationManager.GetForCurrentView().BackRequested+=(s,e)=>{
                if(full || Prefs.Visibility==On || DrawerOpen || view!=null || current!=Home){e.Handled=true;GoBack(null,null);}
            };
            Loaded+=async(s,e)=>{
#if VOYAGE_TEST
                Body.Visibility=Stage.Visibility=On; Layout();
                if(await Smoke.Run(Player))return;
                Stage.Visibility=Off;
#endif
                if(current==null)await Guard(()=>Navigate(Home));
            };
        }
        internal async Task Guard(Func<Task> action)
        {
            try {await action();}
            catch(OperationCanceledException) { }
            catch(Exception e)
            {
                Status.Text=e.Message;
                if(!full)Notice.Visibility=On;
            }
        }
        void Link(StackPanel panel,string name,Func<Task> run)
        {
            var content=new StackPanel{Orientation=Orientation.Horizontal};
            Symbol symbol;
            if(name=="投币")
            {
                var coin=new Grid{Width=21,Height=21,Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center};
                coin.Children.Add(new Windows.UI.Xaml.Shapes.Ellipse{Stroke=new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.Goldenrod),StrokeThickness=1.6});
                coin.Children.Add(new TextBlock{Text="币",FontSize=12,FontWeight=Windows.UI.Text.FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
                content.Children.Add(coin);
            }
            else if(ActionIcons.TryGetValue(name,out symbol))
                content.Children.Add(new SymbolIcon(symbol){Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center});
            content.Children.Add(new TextBlock{Text=name,FontSize=15,VerticalAlignment=VerticalAlignment.Center});
            var btn=new Button{Content=content,Style=(Style)Resources["Link"]};
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(btn,name);
            panel.Children.Add(btn);
            btn.Click+=async(s,e)=>{btn.IsEnabled=false;try{await Guard(run);}finally{btn.IsEnabled=true;}};
        }
        static readonly Dictionary<string,Symbol> ActionIcons=new Dictionary<string,Symbol>{
            {"选集",Symbol.List},{"评论",Symbol.Comment},{"相关推荐",Symbol.Video},{"点赞",Symbol.Like},
            {"投币",Symbol.Shop},{"收藏",Symbol.Favorite},{"稍后再看",Symbol.Clock},{"关注",Symbol.AddFriend}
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
        static string Url(string s)=>s.StartsWith("//")?"https:"+s:s.Replace("http://","https://");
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
                var img=Field(r,"pic","cover","user_cover","face","keyframe");
                var title=Field(r,"title","uname","name");
                var author=Field(r,"owner.name","author","uname","upper.name","author_name","areas");
                var views=Field(r,"stat.view","play","cnt_info.play","online");
                var desc=author+(views!=""?"   ·   "+views+(kind=="live_room"?" 人气":" 播放"):"");
                if(kind=="live_room")
                {
                    long room;
                    if(long.TryParse(Field(r,"roomid","room_id"),out room))
                        add(title,desc,()=>OpenRoom(room),img,"直播");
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
            Heading.Text=list.Name;Actions.Children.Clear();list.Tools?.Invoke();
            Profile.DataContext=list.Person;Profile.Visibility=list.Person==null?Off:On;
            ShowSection();
            ArrangeTabs();
            More.Visibility=list.More?On:Off;
            Busy.IsIndeterminate=false; Status.Text="";
            if(list.Focus!=null)Items.ScrollIntoView(list.Focus);
            Layout();
        }
        async Task Browse(string name,Func<int,CancellationToken,Task> fetch,bool more=false,Action tools=null)
        {
            if(view!=null)
            {
                if(history.Count>=8)history.Clear();
                history.Push(view);
            }
            var ticket=++navigation;
            page.Cancel();
            if(Stage.Visibility==On) await StopMedia();
            if(ticket!=navigation)return;
            Display(new Listing{Name=name,Load=fetch,More=more,Tools=tools});
            await Load();
        }
        void ResetTabs()
        {
            CommentFeed.Stop();RelatedFeed.Stop();
            commentsLoaded=relatedLoaded=false;
        }
        void ArrangeTabs()
        {
            bool video=view.VideoId!=0;
            if(video && VideoTab.Content==null)
            {
                PlainDetail.Children.Remove(Shelf);
                VideoTab.Content=Shelf;
            }
            else if(!video && VideoTab.Content!=null)
            {
                VideoTab.Content=null;
                PlainDetail.Children.Add(Shelf);
            }
            PlainDetail.Visibility=video?Off:On;
            DetailPivot.Visibility=video?On:Off;
            if(!video)return;
            DetailPivot.SelectedIndex=view.Tab;
            DetailTab(null,null);
        }
        async void DetailTab(object sender,SelectionChangedEventArgs e)
        {
            if(view==null || view.VideoId==0 || DetailPivot.SelectedIndex<0)return;
            long pivotAid=view.VideoId;
            int selected=DetailPivot.SelectedIndex;
            view.Tab=selected;
            if(selected==0 || (selected==1?commentsLoaded:relatedLoaded))return;
            try
            {
                if(selected==1)
                {
                    commentsLoaded=true;
                    await CommentFeed.Start(this,"视频评论",true,false,async(n,ct)=>{
                        var result=await api.Comments(pivotAid,0,n,ct);ct.ThrowIfCancellationRequested();
                        var replies=result["replies"];
                        if(replies==null)throw new Fault(Failure.Contract,"缺少评论字段");
                        if(replies.Type==JTokenType.Null)return new Entry[0];
                        var rows=new List<Entry>();
                        foreach(var r in replies)
                        {
                            var count=(long?)r["rcount"]??0;var mid=(long)r["mid"];var rid=(long)r["rpid"];
                            rows.Add(Make(Field(r,"content.message"),Field(r,"member.uname")+"  ·  "+r["like"]+" 赞"+(count>0?"  ·  "+count+" 条回复":""),
                                ()=>count>0?OpenReplies(pivotAid,rid):User(mid),"","",30));
                        }
                        return rows.ToArray();
                    });
                }
                else
                {
                    relatedLoaded=true;
                    await RelatedFeed.Start(this,"相关推荐",false,true,async(n,ct)=>{
                        var rows=await api.Related(pivotAid,ct);ct.ThrowIfCancellationRequested();return Cards(rows);
                    });
                }
            }
            catch(Exception ex){Status.Text=ex.Message;}
        }
        Task OpenReplies(long video,long root)
        {
            return CommentFeed.ShowReplies("楼中楼 · 播放不中断",async(n,ct)=>{
                var result=await api.Comments(video,root,n,ct);ct.ThrowIfCancellationRequested();
                var replies=result["replies"];
                if(replies==null)throw new Fault(Failure.Contract,"缺少楼中楼字段");
                if(replies.Type==JTokenType.Null)return new Entry[0];
                var rows=new List<Entry>();
                foreach(var reply in replies)
                {
                    long mid=(long?)reply["mid"]??0;
                    rows.Add(Make(Field(reply,"content.message"),Field(reply,"member.uname")+"  ·  "+reply["like"]+" 赞",
                        ()=>User(mid),"","",30));
                }
                return rows.ToArray();
            });
        }
        async Task Load()
        {
            var list=view;var ct=page.Token;
            More.Visibility=Off; Busy.IsIndeterminate=true;Status.Text="正在加载…";
            int before=list.Rows.Count;
            try
            {
                await list.Load(list.Page+1,ct);
                ct.ThrowIfCancellationRequested();
                list.Page++;
                if(list.Rows.Count==before)
                {
                    list.More=false;
                    Status.Text=before==0?"暂无内容":"已到最后一页";
                }
                else Status.Text=list.Rows.Count+" 项";
            }
            catch(Exception) when(ct.IsCancellationRequested){ }
            catch(Exception ex)
            {
                Status.Text=ex.Message;list.More=true;
                while(list.Rows.Count>before)list.Rows.RemoveAt(before);
            }
            finally
            {
                if(!ct.IsCancellationRequested){Busy.IsIndeterminate=false;More.Content=list.Page==0?"重新加载":"加载更多"; More.Visibility=list.More?On:Off;}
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
            if(api.Account!=mid.ToString())Link(Actions,"关注",()=>Change("关注",()=>api.Follow(mid,page.Token)));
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
        Task Folders(long aid)=>Browse("收藏到",async(n,ct)=>{
            if(api.Account=="")throw new Fault(Failure.Auth,"请先在「我的」中登录");
            var folders=await api.Folders(api.Account,ct);ct.ThrowIfCancellationRequested();
            foreach(var row in FolderRows(folders,aid))view.Rows.Add(row);
        });
        async Task Change(string label,Func<Task<JToken>> call)
        {
            if(label=="投币")
            {
                var dialog=new ContentDialog{Title="投出 1 枚硬币？",Content=Heading.Text,PrimaryButtonText="投币",SecondaryButtonText="取消"};
                if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
            }
            await call();Status.Text=label+"成功";
        }
    }
}
