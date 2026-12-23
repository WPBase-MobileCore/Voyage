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
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Core;
using Windows.System;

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
        public Visibility ShowImage => string.IsNullOrEmpty(Image)?Visibility.Collapsed:Visibility.Visible;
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
        CancellationTokenSource page=new CancellationTokenSource();
        sealed class Listing
        {
            public string Name,Offset="";
            public int Page;
            public bool More;
            public Func<int,CancellationToken,Task> Load;
            public ObservableCollection<Entry> Rows=new ObservableCollection<Entry>();
            public Entry Focus;
            public Action Tools;
            public Func<Task> Restart;
        }
        readonly Stack<Listing> history=new Stack<Listing>();
        Listing view;
        public MainPage()
        {
            InitializeComponent();
            InitAccounts();
            InitPlayback();
            foreach(var name in new[]{"热门","推荐","排行","直播","动态","历史","稍后再看","收藏夹"})
                Link(Tabs,name,()=>Channel(name));
            SystemNavigationManager.GetForCurrentView().BackRequested+=(s,e)=>{
                if(full || Prefs.Visibility==On || history.Count>0){e.Handled=true;GoBack(null,null);}
            };
            Loaded+=async(s,e)=>{
#if VOYAGE_TEST
                Stage.Visibility=On; Layout();
                if(await Smoke.Run(Player))return;
                Stage.Visibility=Off;
#endif
                await Guard(()=>Channel("热门"));
            };
        }
        async Task Guard(Func<Task> action)
        {
            try {await action();}
            catch(OperationCanceledException) { }
            catch(Exception e){Status.Text=e.Message;}
        }
        void Link(StackPanel panel,string name,Func<Task> run)
        {
            var btn=new Button{Content=name,Style=(Style)Resources["Link"]};
            panel.Children.Add(btn);
            btn.Click+=async(s,e)=>{btn.IsEnabled=false;try{await Guard(run);}finally{btn.IsEnabled=true;}};
        }
        static string Clean(string s)=>WebUtility.HtmlDecode(Regex.Replace(s??"","<[^>]*>","")).Trim();
        static string Field(JToken row,params string[] keys)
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
        void Add(string title,string detail,Func<Task> run=null,string image="",string badge="",int lines=2)
        {
            view.Rows.Add(new Entry{Title=Clean(title),Detail=Clean(detail),Open=run,Image=Url(image),Badge=badge,Lines=lines,Width=ActualWidth>=760?168:112});
        }
        void Cards(JToken rows,string kind="video")
        {
            if(!(rows is JArray))throw new Fault(Failure.Contract,"缺少列表字段");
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
                        Add(title,desc,()=>OpenRoom(room),img,"直播");
                }
                else if(kind=="bili_user")
                    Add(title,Field(r,"usign","fans"),()=>User((long)r["mid"]),img,"UP");
                else if(kind=="media_bangumi")
                    Add(title,Field(r,"index_show","areas"),()=>Season((long)r["season_id"]),img,"番剧");
                else
                {
                    var bv=Field(r,"bvid","bv_id","history.bvid","aid","id");
                    if(bv=="")continue;
                    var duration=Field(r,"duration");double sec;
                    if(double.TryParse(duration,out sec))duration=Clock(sec);
                    Add(title,desc,()=>Video(bv),img,duration);
                }
            }
        }
        void Display(Listing list)
        {
            page.Cancel();page=new CancellationTokenSource();
            view=list;Items.ItemsSource=list.Rows;
            Heading.Text=list.Name;Actions.Children.Clear();list.Tools?.Invoke();
            Back.Visibility=history.Count>0?On:Off;Nav.Visibility=history.Count==0?On:Off;
            More.Visibility=list.More?On:Off;
            Busy.IsIndeterminate=false; Status.Text="";
            if(list.Focus!=null)Items.ScrollIntoView(list.Focus);
            Layout();
        }
        async Task Browse(string name,Func<int,CancellationToken,Task> fetch,bool more=false,bool root=false,Action tools=null)
        {
            if(root)history.Clear();
            else if(view!=null)
            {
                if(history.Count>=8)history.Clear();
                history.Push(view);
            }
            if(root || Stage.Visibility==On) await StopMedia();
            Display(new Listing{Name=name,Load=fetch,More=more,Tools=tools});
            await Load();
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
        async void GoBack(object sender,RoutedEventArgs e)
        {
            if(Prefs.Visibility==On){CloseSettings();return;}
            if(full){Full(null,null);return;}
            await Guard(async()=>{
                await StopMedia();
                if(history.Count>0){Display(history.Pop());if(view.Restart!=null)await view.Restart();}else await Channel("热门");
            });
        }
        async void Search(object sender,RoutedEventArgs e)
        {
            string word=Query.Text.Trim(); if(word.Length==0)return;
            string kind=new[]{"video","media_bangumi","live_room","bili_user"}[Kind.SelectedIndex];
            var bv=Regex.Match(word,@"BV[0-9A-Za-z]{10}");
            long id;
            if(bv.Success){await Guard(()=>Video(bv.Value));return;}
            if(kind=="live_room" && long.TryParse(word,out id)){await Guard(()=>OpenRoom(id));return;}
            await Guard(()=>Browse("搜索 · "+word,async(n,ct)=>{
                var data=await api.Search(kind,word,n,ct);ct.ThrowIfCancellationRequested();Cards(data,kind);
            },true));
        }
        void QueryKey(object sender,KeyRoutedEventArgs e){if(e.Key==VirtualKey.Enter)Search(null,null);}
        Task Channel(string name)
        {
            if(name=="收藏夹")return Folders(0);
            return Browse(name,async(n,ct)=>{
                var d=await api.Feed(name,n,view.Offset,ct);ct.ThrowIfCancellationRequested();
                if(name=="动态")
                {
                    view.Offset=Field(d,"offset");view.More=(bool?)d["has_more"]==true;
                    foreach(var r in d["items"])
                    {
                        var archive=r.SelectToken("modules.module_dynamic.major.archive");
                        var author=Field(r,"modules.module_author.name");
                        var title=Field(r,"modules.module_dynamic.desc.text","modules.module_dynamic.major.archive.title");
                        if(archive!=null) Add(title,author,()=>Video(Field(archive,"bvid")),Field(archive,"cover"));
                        else if(title!="")Add(title,author,()=>User((long)r.SelectToken("modules.module_author.mid")),"","",12);
                    }
                }
                else
                {
                    if(name=="历史")
                    {
                        var c=d["cursor"];view.Offset="&max="+c["max"]+"&view_at="+c["view_at"]+"&business="+c["business"];
                    }
                    Cards(d[name=="推荐"?"item":name=="直播"?"recommend_room_list":"list"],name=="直播"?"live_room":"video");
                }
            },new[]{"推荐","热门","历史","动态"}.Contains(name),true);
        }
        Task User(long mid)=>Browse("个人主页",async(n,ct)=>{
            if(n==1)
            {
                var p=await api.Profile(mid,ct);ct.ThrowIfCancellationRequested();
                Add(Field(p,"name"),Field(p,"sign"),null,Field(p,"face"),"UP");
            }
            var videos=await api.Uploads(mid,n,ct);ct.ThrowIfCancellationRequested();Cards(videos.SelectToken("list.vlist"));
        },true,false,()=>{Link(Actions,"关注",()=>Change("关注",()=>api.Follow(mid,page.Token)));});
        Task Season(long id)=>Browse("番剧选集",async(n,ct)=>{
            var d=await api.Season(id,ct);ct.ThrowIfCancellationRequested();
            foreach(var ep in d["episodes"])
                Add(Field(ep,"title")+"  "+Field(ep,"long_title"),Field(d,"title"),()=>Video(Field(ep,"bvid","aid"),(long)ep["id"],(long)ep["cid"]),Field(ep,"cover"));
        });
        Task Folders(long aid)=>Browse(aid==0?"我的收藏夹":"收藏到",async(n,ct)=>{
            if(api.Account=="")throw new Fault(Failure.Auth,"请先在「我的」中登录");
            var folders=await api.Folders(api.Account,ct);ct.ThrowIfCancellationRequested();
            foreach(var f in folders["list"])
            {
                var id=(long)f["id"];
                Add(Field(f,"title"),Field(f,"media_count")+" 个视频",()=>aid==0?
                    Browse(Field(f,"title"),async(i,t)=>{var data=await api.Favorites(id,i,t);t.ThrowIfCancellationRequested();Cards(data["medias"]);},true)
                    :Change("收藏",()=>api.Favorite(aid,id,page.Token)));
            }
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
