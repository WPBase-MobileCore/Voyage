using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Voyage
{
    public sealed partial class MainPage
    {
        internal async Task Video(string id,long episode=0,long part=0,int selectedPage=0)
        {
            await Browse("视频",async(n,ct)=>{
                var info=await api.View(id,ct);
                ct.ThrowIfCancellationRequested();
                long a=(long)info["aid"],c=part==0?(long)info["cid"]:part,owner=(long)info["owner"]["mid"];
                var bvid=Field(info,"bvid");
                var partTitle="正片";
                int pageNo=1;
                double hint=0;
                var pages=info["pages"] as JArray??new JArray();
                if(api.Account!="")
                {
                    try
                    {
                        using(var limit=System.Threading.CancellationTokenSource.CreateLinkedTokenSource(ct))
                        {
                            limit.CancelAfter(2500);
                            var local=LocalHistory.FirstOrDefault(x=>x.Aid==a);
                            var remote=await api.Recent(a,local?.Updated??0,limit.Token);
                            ct.ThrowIfCancellationRequested();
                            if(remote!=null)Merge(remote);
                            else if(local==null && part==0 && selectedPage==0)
                            {
                                // Older rows can fall outside the first history page. The player
                                // exposes milliseconds but no timestamp, so never replace local data.
                                var player=await api.Subtitles(a,c,limit.Token);
                                ct.ThrowIfCancellationRequested();
                                long last=(long?)player["last_play_cid"]??0;
                                long ms=(long?)player["last_play_time"]??0;
                                if(ms>0 && pages.Any(p=>(long?)p["cid"]==last && (long?)p["duration"]*1000>ms))
                                {
                                    c=last;hint=ms/1000.0;
                                }
                            }
                        }
                    }
                    catch(Exception) when(!ct.IsCancellationRequested){}
                }
                if(part==0 && selectedPage==0)
                {
                    var recent=LocalHistory.FirstOrDefault(x=>x.Aid==a && pages.Any(p=>(long?)p["cid"]==x.Cid));
                    if(recent!=null)c=recent.Cid;
                }
                if(part>0 && pages.Count>0 && !pages.Any(x=>(long?)x["cid"]==part))
                {
                    Toast("该分 P 已失效");return;
                }
                if(selectedPage>0 && part==0){
                    var selected=(info["pages"] as JArray)?.FirstOrDefault(x=>(int?)x["page"]==selectedPage);
                    if(selected==null){Toast("分集已失效");return;}
                    c=(long)selected["cid"];
                }
                foreach(var pageInfo in (info["pages"] as JArray??new JArray()))
                    if((long?)pageInfo["cid"]==c){ pageNo=(int?)pageInfo["page"]??1;partTitle=Clean(Field(pageInfo,"part")); break; }
                CurrentVideoShare=VideoShare.Create(Clean((string)info["title"]),bvid,a,pageNo,partTitle,episode,Field(info,"pic"));
                var detail=view;
                detail.VideoId=a;
                detail.Name=Clean((string)info["title"]);
                detail.Facts=Count(info.SelectToken("stat.view"))+" 播放   "+Count(info.SelectToken("stat.danmaku"))+" 弹幕   "+When(info["pubdate"])+"   "+Field(info,"bvid");
                detail.Comments=Count(info.SelectToken("stat.reply"));
                ShowHeading();ArrangeTabs();
                detail.Share=CurrentVideoShare;
                detail.Restart=()=>Begin(a,c,episode,0,pageNo,partTitle,Field(info,"pic"),hint);
                detail.Tools=()=>{
                    VideoActions(a,owner,(int?)info["copyright"]==2?1:2,Tally(info.SelectToken("stat.like"),"点赞"),Tally(info.SelectToken("stat.coin"),"投币"),Tally(info.SelectToken("stat.favorite"),"收藏"));
                    Link("分享",()=>ShareVideoAsync(CurrentVideoShare,false));
                    Link("链接",()=>CopyVideoLinkAsync(CurrentVideoShare));
                    Link("Social",()=>ShareVideoAsync(CurrentVideoShare,true));Link("观看状态",ConfigureWatching);
                };
                detail.Tools();
                Add(Field(info,"owner.name"),"UP 主",()=>User(owner),Field(info,"owner.face"),"UP");
                var parts=info["pages"] as JArray??new JArray();
                if(parts.Count>1)
                    foreach(var p in parts)
                    {
                        long key=(long)p["cid"];
                        Add("P"+p["page"]+"   "+p["part"],Clock((double)p["duration"]),async()=>{
                            CurrentVideoShare=VideoShare.Create(detail.Name,bvid,a,(int)p["page"],Clean(Field(p,"part")),episode,Field(info,"pic"));
                            detail.Share=CurrentVideoShare;
                            hint=0;c=key;pageNo=(int)p["page"];partTitle=Clean(Field(p,"part"));
                            await detail.Restart();
                        });
                    }
                var about=Field(info,"desc").Trim();
                if(about!="" && about!="-")view.Rows.Add(new Entry{Kind=EntryKind.Text,Title=about});
                await detail.Restart();
            },watch:true);
        }
        async Task<int> GiveCoins(long video,int limit,int given,System.Threading.CancellationToken ct,Action liked)
        {
            if(given>=limit){Toast("已投满 "+limit+" 枚");return given;}
            var one=new RadioButton{Content="1 枚",GroupName="coins",IsChecked=true};
            var two=new RadioButton{Content="2 枚",GroupName="coins",IsEnabled=limit-given>=2};
            var like=new CheckBox{Content="同时点赞",IsChecked=true};
            var body=new StackPanel{Margin=new Thickness(0,12,0,0)};
            body.Children.Add(new TextBlock{Text=Heading.Text,TextWrapping=TextWrapping.Wrap,MaxLines=2,TextTrimming=TextTrimming.CharacterEllipsis,Opacity=.7,Margin=new Thickness(0,0,0,8)});
            body.Children.Add(one);body.Children.Add(two);body.Children.Add(like);
            if(!two.IsEnabled)
                body.Children.Add(new TextBlock{Text=limit==1?"转载视频最多投 1 枚":"已经投过 1 枚",FontSize=12,Opacity=.6});
            var dialog=new ContentDialog{Title="给视频投币",Content=body,PrimaryButtonText="投币",SecondaryButtonText="取消"};
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return given;
            ct.ThrowIfCancellationRequested();
            int count=two.IsChecked==true?2:1;
            await api.Coin(video,count,like.IsChecked==true,ct);
            ct.ThrowIfCancellationRequested();
            if(like.IsChecked==true)liked();
            Toast("已投 "+count+" 枚硬币");
            return given+count;
        }
        static string Tally(JToken value,string none)
        {
            var text=Count(value);
            return text=="0"?none:text;
        }
        static string Count(JToken value)
        {
            double n;
            if(!double.TryParse(value?.ToString(),out n))return value?.ToString()??"0";
            return n>=1e8?(n/1e8).ToString("0.#")+" 亿":n>=1e4?(n/1e4).ToString("0.#")+" 万":n.ToString("0");
        }
        internal Task OpenRoom(long id)=>Browse("直播间",async(n,ct)=>{
            var init=await api.Resolve(id,ct);
            long real=(long)init["room_id"];
            var info=await api.Room(real,ct);ct.ThrowIfCancellationRequested();
            view.Name=Clean(Field(info,"title"));ShowHeading();
            view.Share=CurrentVideoShare=VideoShare.Live(view.Name,real,Field(info,"user_cover","keyframe"));
            view.Tools=()=>{
                Link("分享",()=>ShareVideoAsync(CurrentVideoShare,false));
                Link("链接",()=>CopyVideoLinkAsync(CurrentVideoShare));
                Link("Social",()=>ShareVideoAsync(CurrentVideoShare,true));
                Link("观看状态",ConfigureWatching);
            };
            view.Tools();
            Add(Field(info,"area_name")+" · 房间 "+real,Field(info,"online")+" 人气",()=>User((long)info["uid"]),Field(info,"user_cover","keyframe"),"直播");
            if((int)init["live_status"]!=1){Add("主播暂未开播","");return;}
            view.Restart=()=>Begin(0,0,0,real);
            await view.Restart();
        },watch:true);

        internal Task OpenArticle(long id)=>OpenPost("图文",async ct=>{
            var data=await api.Article(id,ct);ct.ThrowIfCancellationRequested();
            var blocks=Article.Read(data);var head=Article.Head(data);
            if(blocks.Count==0)throw new Fault(Failure.Contract,"这篇图文暂时无法显示");
            ShowReading(head.Title,head.Author,head.Face,head.Mid,When(head.Time),blocks);
            return new Discussion{Id=id.ToString(),Type=12,Post=Field(data,"item.id_str"),Likes=Stat(data,"like"),Comments=Stat(data,"comment")};
        });
        sealed class Discussion
        {
            public string Id="",Post="",Likes="",Comments="";
            public int Type;
        }
        static string Stat(JToken data,string kind)=>
            Tally(data.SelectTokens("item.modules[*].module_stat."+kind+".count").FirstOrDefault(),"");
        // Shows a text or picture post first, then its comments below, loading more of them on scroll.
        Task OpenPost(string name,Func<System.Threading.CancellationToken,Task<Discussion>> show)
        {
            Discussion talk=null;string offset="";
            return Browse(name,async(n,ct)=>{
                if(n==1)
                {
                    talk=await show(ct);ct.ThrowIfCancellationRequested();
                    if(talk.Post!="")
                    {
                        view.Tools=()=>Link("点赞",()=>Change("点赞",()=>api.LikePost(talk.Post,page.Token)),talk.Likes==""?null:talk.Likes);
                        view.Tools();
                    }
                    if(talk.Id=="" || talk.Type==0){view.More=false;return;}
                    view.Rows.Add(new Entry{Kind=EntryKind.Heading,Title=talk.Comments==""?"评论":"评论 "+talk.Comments});
                }
                JToken result;
                try {result=await api.Comments(talk.Id,talk.Type,CommentMode,n==1?"":offset,ct);}
                catch(Fault e) when(n==1 && !ct.IsCancellationRequested){view.More=false;Toast("评论加载失败："+e.Message);return;}
                ct.ThrowIfCancellationRequested();
                offset=Field(result,"cursor.pagination_reply.next_offset");
                view.More=(bool?)result.SelectToken("cursor.is_end")!=true && offset!="";
                var rows=(result["replies"] as JArray??new JArray()).AsEnumerable();
                if(n==1)rows=(result["top_replies"] as JArray??new JArray()).Concat(rows);
                foreach(var row in CommentRows(rows,root=>Thread(talk,root)))view.Rows.Add(row);
            },true);
        }
        Task Thread(Discussion talk,long root)=>Browse("全部回复",async(n,ct)=>{
            var result=await api.Replies(talk.Id,talk.Type,root,n,ct);ct.ThrowIfCancellationRequested();
            var origin=result["root"];
            if(n==1 && origin is JObject)foreach(var row in CommentRows(new[]{origin}))view.Rows.Add(row);
            foreach(var row in CommentRows(result["replies"] as JArray??new JArray()))view.Rows.Add(row);
            view.More=(int?)result.SelectToken("page.count")>n*20;
        },true);
        Task Space(long mid)
        {
            string offset="";
            return Browse("TA 的动态",async(n,ct)=>{
                var data=await api.Space(mid,n==1?"":offset,ct);ct.ThrowIfCancellationRequested();
                foreach(var row in Posts(data["items"]))view.Rows.Add(row);
                offset=Field(data,"offset");
                view.More=(bool?)data["has_more"]==true && offset!="";
            },true);
        }
        internal Task Followings()=>Browse("全部关注",async(n,ct)=>{
            var data=await api.Followings(n,ct);ct.ThrowIfCancellationRequested();
            foreach(var up in data["list"] as JArray??new JArray())
            {
                long mid=(long)up["mid"];
                Add(Field(up,"uname"),Field(up,"sign"),()=>Space(mid),Field(up,"face"),"UP");
            }
            view.More=(int?)data["total"]>n*50;
        },true);
        void ShowReading(string title,string author,string face,long mid,string time,ICollection<Block> blocks)
        {
            if(!string.IsNullOrEmpty(title))
            {
                view.Watch=true;view.Name=Clean(title);ShowHeading();PageTitle.Text="图文";
            }
            Add(author,time,()=>User(mid),face,"UP");
            var pictures=blocks.Where(b=>b.Image!=null).Select(b=>Url(b.Image)).ToArray();
            int index=0;
            foreach(var block in blocks)
            {
                var row=new Entry{Kind=block.Image==null?EntryKind.Text:EntryKind.Picture,Title=block.Text,Image=Url(block.Image??"")};
                if(block.Image!=null)
                {
                    int at=index++;
                    row.Open=()=>{ShowPhotos(pictures,at);return Task.CompletedTask;};
                }
                view.Rows.Add(row);
            }
        }

        // ---- Dynamics
        internal static JToken TopicItems(JToken feed)
        {
            return new JArray((feed.SelectToken("topic_card_list.items") as JArray??new JArray())
                .Select(i=>i["dynamic_card_item"]).Where(i=>i is JObject));
        }
        internal Task Topic(long id,string name)
        {
            string offset="";
            return Browse(name,async(n,ct)=>{
                var feed=await api.TopicFeed(id,n==1?"":offset,ct);ct.ThrowIfCancellationRequested();
                foreach(var row in Posts(TopicItems(feed)))view.Rows.Add(row);
                offset=Field(feed,"topic_card_list.offset");
                view.More=(bool?)feed.SelectToken("topic_card_list.has_more")==true && offset!="";
            },true);
        }
        internal Entry[] Posts(JToken items)
        {
            if(!(items is JArray))throw new Fault(Failure.Contract,"缺少动态列表");
            return items.Select(Post).Where(p=>p!=null).ToArray();
        }
        Entry Post(JToken item)
        {
            var modules=item["modules"];
            var body=modules?["module_dynamic"];
            if(body==null || body.Type==JTokenType.Null)return null;
            var major=body["major"];
            var text=Field(body,"desc.text");
            var origin=item["orig"] is JObject?Post(item["orig"]):null;
            long mid;long.TryParse(Field(modules,"module_author.mid"),out mid);
            var row=new Entry{
                Kind=EntryKind.Post,Author=Field(modules,"module_author.name"),Avatar=Url(Field(modules,"module_author.face")),
                Badge="",Image="",ViewAuthor=new Tap(async()=>await Guard(()=>User(mid)))
            };
            var time=Field(modules,"module_author.pub_time");
            row.Detail=time!=""?time:When(modules.SelectToken("module_author.pub_ts"));

            string headline="",bv=Field(major,"archive.bvid","ugc_season.bvid");
            var pictures=new List<string>();
            long article;
            if(bv!="")
            {
                headline=Field(major,"archive.title","ugc_season.title");
                row.Image=Url(Field(major,"archive.cover","ugc_season.cover"));
                row.Badge=Field(major,"archive.duration_text","ugc_season.duration_text");
                row.Open=()=>Video(bv);
            }
            else if(Field(major,"live_rcmd.content")!="")
            {
                JToken play;
                try {play=JObject.Parse(Field(major,"live_rcmd.content"))["live_play_info"];}
                catch(Newtonsoft.Json.JsonException){return null;}
                long channel;
                if(!long.TryParse(Field(play,"room_id"),out channel))return null;
                headline=Field(play,"title");row.Image=Url(Field(play,"cover"));row.Badge="直播";
                row.Open=()=>OpenRoom(channel);
            }
            else
            {
                headline=Field(major,"opus.title","article.title","common.title");
                if(text=="")text=Field(major,"opus.summary.text","article.desc","common.desc");
                foreach(var pic in (major as JObject)?.SelectTokens("opus.pics[*].url")??new JToken[0])pictures.Add(Url((string)pic));
                foreach(var pic in (major as JObject)?.SelectTokens("draw.items[*].src")??new JToken[0])pictures.Add(Url((string)pic));
                foreach(var pic in (major as JObject)?.SelectTokens("article.covers[*]")??new JToken[0])pictures.Add(Url((string)pic));
                if(long.TryParse(Field(major,"article.id"),out article) ||
                    (Field(item,"type")=="DYNAMIC_TYPE_ARTICLE" && long.TryParse(Field(item,"basic.rid_str"),out article)))
                    row.Open=()=>OpenArticle(article);
            }
            if(origin!=null)
            {
                text+=(text==""?"":"\n")+"转发 @"+origin.Author+"："+origin.Title;
                if(pictures.Count==0)pictures.AddRange(origin.Images);
                if(row.Image==""){row.Image=origin.Image;row.Badge=origin.Badge;}
                if(row.Open==null && (origin.Image!="" || origin.Linked))row.Open=origin.Open;
            }
            text=Clean(text);headline=Clean(headline);
            row.Title=text==""?headline:headline==""||text.Contains(headline)?text:headline+"\n"+text;
            row.Images=pictures.ToArray();row.Linked=row.Open!=null;
            row.OpenImage=i=>ShowPhotos(row.Images,i);
            string likes=Tally(modules.SelectToken("module_stat.like.count"),""),talks=Tally(modules.SelectToken("module_stat.comment.count"),"");
            if(likes!="")row.Detail+="   ·   "+likes+" 赞";
            if(talks!="")row.Detail+="   ·   "+talks+" 评论";
            int kind;int.TryParse(Field(item,"basic.comment_type"),out kind);
            var talk=new Discussion{Id=Field(item,"basic.comment_id_str"),Type=kind,Post=Field(item,"id_str"),Likes=likes,Comments=talks};
            if(row.Title=="" && row.Images.Length==0 && row.Image=="")return null;
            var post=origin==null && (major as JObject)?["opus"] is JObject?Field(item,"id_str"):"";
            if(row.Open==null)
                row.Open=()=>OpenPost("动态",async ct=>{
                    var blocks=(text==""?new Block[0]:new[]{new Block{Text=text}}).Concat(row.Images.Select(i=>new Block{Image=i})).ToList();
                    if(post!="")
                    {
                        // Lists only carry a shortened text; fall back to it when the full post cannot be loaded.
                        try {var whole=Article.Read(await api.Opus(post,ct));if(whole.Count>0)blocks=whole;}
                        catch(Fault) when(!ct.IsCancellationRequested){}
                        ct.ThrowIfCancellationRequested();
                    }
                    ShowReading(headline,row.Author,row.Avatar,mid,time!=""?time:When(modules.SelectToken("module_author.pub_ts")),blocks);
                    return talk;
                });
            return row;
        }
    }
}

