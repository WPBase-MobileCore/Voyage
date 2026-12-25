using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Voyage
{
    public sealed partial class Bili
    {
        public Task<JToken> Me(CancellationToken ct) => Get("/x/web-interface/nav",ct);
        public Task<JToken> View(string bv,CancellationToken ct) => Get("/x/web-interface/view?"+(bv.StartsWith("BV")?"bvid=":"aid=")+Uri.EscapeDataString(bv),ct,false,90);
        public Task<JToken> Season(long season,CancellationToken ct) => Get("/pgc/view/web/season?season_id="+season,ct,false,90);
        public Task<JToken> Related(long aid,CancellationToken ct) => Get("/x/web-interface/archive/related?aid="+aid,ct,false,90);
        public Task<JToken> Player(long aid,long cid,int quality,bool dash,CancellationToken ct,long ep=0) =>
            Get((ep==0?"/x/player/wbi/playurl?avid=":"/pgc/player/web/playurl?ep_id="+ep+"&avid=")+aid+"&cid="+cid+"&qn="+quality+"&fnver=0&fnval="+(dash?"16":"1&platform=html5")+"&fourk=0",ct,ep==0);
        public Task<JToken> Subtitles(long aid,long cid,CancellationToken ct) => Get("/x/player/wbi/v2?aid="+aid+"&cid="+cid,ct,true);
        public Task<JToken> Room(long id,CancellationToken ct) => Get(Live+"/room/v1/Room/get_info?room_id="+id,ct);
        public Task<JToken> Resolve(long id,CancellationToken ct) => Get(Live+"/room/v1/Room/room_init?id="+id,ct);
        public Task<JToken> Servers(long id,CancellationToken ct) => Get(Live+"/xlive/web-room/v1/index/getDanmuInfo?id="+id+"&type=0",ct,true);
        public Task<JToken> Stream(long id,int quality,CancellationToken ct) => Get(Live+"/room/v1/Room/playUrl?cid="+id+"&platform=h5&quality="+quality,ct);
        public async Task<Uri[]> LiveUrls(long id,int quality,CancellationToken ct,Action<int,int[]> options=null)
        {
            var list=new System.Collections.Generic.List<string>();
            try
            {
                var root=await Streams(id,quality,ct);
                foreach(var codec in root.SelectTokens("playurl_info.playurl.stream[*].format[*].codec[*]"))
                {
                    if((string)codec["codec_name"]!="avc") continue;
                    options?.Invoke((int?)codec["current_qn"]??0,(codec["accept_qn"] as JArray??new JArray()).Values<int>().ToArray());
                    foreach(var line in codec["url_info"])
                        list.Add((string)line["host"]+(string)codec["base_url"]+(string)line["extra"]);
                }
            }
            catch(Fault) { }
            try
            {
                var legacy=await Stream(id,quality,ct);
                if(list.Count==0)options?.Invoke((int?)legacy["current_quality"]??0,(legacy["accept_quality"] as JArray??new JArray()).Values<int>().ToArray());
                foreach(var line in legacy["durl"] as JArray??new JArray())list.Add((string)line["url"]);
            }
            catch(Fault) when(list.Count>0) { }
            return Cdn.Order(list).OrderBy(u=>u.AbsolutePath.EndsWith(".flv")?1:0).ToArray();
        }
        public Task<JToken> Streams(long id,int quality,CancellationToken ct) => Get(Live+"/xlive/web-room/v2/index/getRoomPlayInfo?room_id="+id+"&protocol=0,1&format=0,1,2&codec=0&qn="+quality+"&platform=web&ptype=8",ct,true);
        // mode: 3 popular, 2 newest. Pages follow data.cursor.pagination_reply.next_offset.
        // type: 1 video, 11 picture post, 12 column, 17 text post.
        public Task<JToken> Comments(string id,int type,int mode,string offset,CancellationToken ct) =>
            Get("/x/v2/reply/wbi/main?oid="+id+"&type="+type+"&mode="+mode+"&plat=1&web_location=1315875&pagination_str="+
                Uri.EscapeDataString(new JObject{["offset"]=offset??""}.ToString(Newtonsoft.Json.Formatting.None)),ct,true,0,type==1?Watch(long.Parse(id)):"https://t.bilibili.com/");
        public Task<JToken> Replies(string id,int type,long root,int page,CancellationToken ct) =>
            Get("/x/v2/reply/reply?root="+root+"&type="+type+"&oid="+id+"&pn="+page+"&ps=20",ct);
        public Task<JToken> Profile(long mid,CancellationToken ct) => Get("/x/space/wbi/acc/info?mid="+mid,ct,true,90);
        public Task<JToken> Uploads(long mid,int page,CancellationToken ct) => Get("/x/space/wbi/arc/search?mid="+mid+"&pn="+page+"&ps=30&order=pubdate",ct,true,60);
        public Task<JToken> Folders(string mid,CancellationToken ct) => Get("/x/v3/fav/folder/created/list-all?up_mid="+Uri.EscapeDataString(mid),ct);
        public Task<JToken> Favorites(long fid,int page,CancellationToken ct) => Get("/x/v3/fav/resource/list?media_id="+fid+"&pn="+page+"&ps=20",ct);
        public Task<JToken> Feed(string type,int page,string offset,CancellationToken ct)
        {
            switch(type)
            {
                case "推荐": return Get("/x/web-interface/wbi/index/top/feed/rcmd?fresh_type=3&fresh_idx="+page+"&ps=20&feed_version=V8",ct,true,20);
                case "热门": return Get("/x/web-interface/popular?pn="+page+"&ps=20",ct,false,60);
                case "排行": return Get("/x/web-interface/ranking/v2?rid=0&type=all",ct,false,120);
                case "直播": return Get(Live+"/xlive/web-interface/v1/index/getList?platform=web",ct,false,30);
                case "动态": return Dynamics(0,offset,ct);
                case "历史": return Get("/x/web-interface/history/cursor?ps=20"+offset,ct);
                case "稍后再看": return Get("/x/v2/history/toview",ct);
                default: throw new ArgumentException(type);
            }
        }

        const string Posts="?timezone_offset=-480&features=itemOpusStyle&offset=";
        // Everything the account follows, or only one of the followed people.
        public Task<JToken> Dynamics(long person,string offset,CancellationToken ct) =>
            Get("/x/polymer/web-dynamic/v1/feed/all"+Posts+Uri.EscapeDataString(offset??"")+"&type=all"+(person==0?"":"&host_mid="+person),ct,false,0,"https://t.bilibili.com/");
        public Task<JToken> Space(long person,string offset,CancellationToken ct) =>
            Get("/x/polymer/web-dynamic/v1/feed/space"+Posts+Uri.EscapeDataString(offset??"")+"&host_mid="+person,ct,true,0,"https://space.bilibili.com/"+person+"/dynamic");
        // People with recent posts, in the order the web client shows them.
        public Task<JToken> Portal(CancellationToken ct) => Get("/x/polymer/web-dynamic/v1/portal",ct,false,60,"https://t.bilibili.com/");
        public Task<JToken> Followings(int page,CancellationToken ct) =>
            Get("/x/relation/followings?vmid="+Account+"&pn="+page+"&ps=50&order=desc&order_type=attention",ct,false,60,"https://space.bilibili.com/"+Account+"/fans/follow");
        public Task<JToken> LiveRooms(int page,CancellationToken ct) =>
            Get(Live+"/room/v3/area/getRoomList?platform=web&parent_area_id=0&area_id=0&sort_type=online&page="+page+"&page_size=30",ct,false,30,"https://live.bilibili.com/");
        // Followed streamers, those on air first.
        public Task<JToken> LiveFollowings(int page,CancellationToken ct) =>
            Get(Live+"/xlive/web-ucenter/user/following?page="+page+"&page_size=10&ignoreRecord=1&hit_ab=true",ct,false,0,"https://live.bilibili.com/");

        public async Task<JArray> Search(string kind,string word,int page,CancellationToken ct,string order="totalrank")
        {
            if (Cookie("buvid3")=="") await Device(ct);
            // These values mirror the video-search modes offered by the web client.
            // Non-video categories ignore the video-only order selector.
            string query="?search_type="+kind+"&keyword="+Uri.EscapeDataString(word)+"&page="+page;
            if(kind=="video" && new[]{"totalrank","click","pubdate","dm","stow"}.Contains(order))
                query+="&order="+order;
            var data=await Get("/x/web-interface/wbi/search/type"+query,ct,true,45);
            // Past the last page the service leaves the result list out.
            if(page>1 && (int?)data["numPages"]<page)return new JArray();
            var hits=data["result"] as JArray;
            if(hits==null || (hits.Count==0 && data["numResults"]==null))
                throw new Fault(Failure.Contract,"搜索返回格式异常");
            if(hits.Count==0 && (int?)data["numResults"]>0 && page<=(int?)data["numPages"])
                throw new Fault(Failure.Contract,"搜索结果不完整");
            return hits;
        }
        public async Task<string> Device(CancellationToken ct)
        {
            if(Cookie("buvid3")=="")
            {
                var device=await Get("/x/frontend/finger/spi",ct);
                Identify("buvid3",(string)device["b_3"]);
                Identify("buvid4",Uri.EscapeDataString((string)device["b_4"]??""));
                Identify("b_nut",Now.ToString());
            }
            return Cookie("buvid3");
        }
        // Field sets follow what the web player and the web live room submit.
        const string Web="&from_spmid=333.788.0.0&spmid=333.788.0.0&statistics=%7B%22appId%22%3A100%2C%22platform%22%3A5%7D&eab_x=2&ramval=0&source=web_normal&ga=1";
        static string Watch(long aid) => "https://www.bilibili.com/video/av"+aid+"/";
        public Task<JToken> Like(long aid,CancellationToken ct,bool on=true) =>
            Post("/x/web-interface/archive/like","aid="+aid+"&like="+(on?1:2)+Web,ct,Watch(aid));
        public async Task<bool> Liked(long aid,CancellationToken ct)
        {
            var n=(int?)await Get("/x/web-interface/archive/has/like?aid="+aid,ct);
            if(n!=0 && n!=1)throw new Fault(Failure.Contract,"点赞状态未知");
            return n==1;
        }
        public async Task<bool> Following(long mid,CancellationToken ct)
        {
            var n=(int?)(await Get("/x/relation?fid="+mid,ct))["attribute"];
            if(n!=0 && n!=1 && n!=2 && n!=6 && n!=128)throw new Fault(Failure.Contract,"关注状态未知");
            return n==1 || n==2 || n==6;
        }
        public async Task<bool> Saved(long aid,CancellationToken ct) =>
            (bool?)(await Get("/x/v2/fav/video/favoured?aid="+aid,ct))["favoured"]??throw new Fault(Failure.Contract,"收藏状态未知");
        public Task<JToken> VideoFolders(long aid,CancellationToken ct) =>
            Get("/x/v3/fav/folder/created/list-all?up_mid="+Account+"&type=2&rid="+aid,ct);
        public async Task<bool> Queued(long aid,CancellationToken ct)
        {
            var data=await Feed("稍后再看",1,"",ct);
            var list=data["list"] as JArray;
            if(list!=null && list.Any(x=>(long?)x["aid"]==aid))return true;
            if((int?)data["count"]==0 || (list!=null && list.Count==(int?)data["count"] && list.All(x=>(long?)x["aid"]>0)))return false;
            throw new Fault(Failure.Contract,"稍后再看列表不完整");
        }
        Task<JToken> WebCoin(long aid,int count,bool like,CancellationToken ct) =>
            Post("/x/web-interface/coin/add","aid="+aid+"&multiply="+count+"&select_like="+(like?1:0)+"&cross_domain=true"+Web,ct,Watch(aid));
        // How many coins this account already gave the video.
        public async Task<int> Coined(long aid,CancellationToken ct) =>
            (int?)(await Get("/x/web-interface/archive/coins?aid="+aid,ct,false,0,Watch(aid)))["multiply"]??throw new Fault(Failure.Contract,"投币状态未知");
        public Task<JToken> Later(long aid,CancellationToken ct,bool on=true) => Post("/x/v2/history/toview/"+(on?"add":"del"),"aid="+aid,ct,Watch(aid));
        public Task<JToken> Favorite(long aid,long fid,CancellationToken ct,bool on=true) =>
            Post("/x/v3/fav/resource/deal","rid="+aid+"&type=2&add_media_ids="+(on?fid.ToString():"")+"&del_media_ids="+(on?"":fid.ToString())+"&platform=web"+Web,ct,Watch(aid));
        public Task<JToken> Follow(long mid,CancellationToken ct,bool on=true) => Post("/x/relation/modify","fid="+mid+"&act="+(on?1:2)+"&re_src=11"+Web,ct,"https://space.bilibili.com/"+mid);
        public Task<JToken> LikePost(string id,CancellationToken ct) => Post("/x/dynamic/feed/dyn/thumb",
            new JObject{["dyn_id_str"]=id,["up"]=1,["spmid"]="333.1369.0.0",["from_spmid"]="333.999.0.0"}.ToString(Newtonsoft.Json.Formatting.None),ct,"https://t.bilibili.com/");
        public Task<JToken> Danmaku(long aid,long cid,double seconds,string text,CancellationToken ct) => Post("/x/v2/dm/post?web_location=1315873",
            "type=1&oid="+cid+"&msg="+Uri.EscapeDataString(text)+"&aid="+aid+"&progress="+(long)(seconds*1000)+"&color=16777215&fontsize=25&pool=0&mode=1&rnd="+Now*1000000,ct,Watch(aid),true);
        public Task<JToken> Say(long id,string msg,CancellationToken ct) => Post(Live+"/msg/send?web_location=444.8",
            "bubble=0&msg="+Uri.EscapeDataString(msg)+"&color=16777215&mode=1&room_type=0&jumpfrom=0&reply_mid=0&reply_attr=0&replay_dmid=&statistics=%7B%22appId%22%3A100%2C%22platform%22%3A5%7D&fontsize=25&rnd="+Now+"&roomid="+id,
            ct,"https://live.bilibili.com/"+id,true);
        // The column endpoint is throttled hard, so prefer the post that every column is also published as.
        public async Task<JToken> Article(long id,CancellationToken ct)
        {
            await Device(ct);
            try
            {
                var post=await Get("/x/polymer/web-dynamic/v1/detail?rid="+id+"&type=64&features=itemOpusStyle",ct,false,90,"https://t.bilibili.com/");
                var full=await Opus((string)post.SelectToken("item.id_str"),ct);
                if(Voyage.Article.Read(full).Count>0)return full;
            }
            catch(Fault) when(!ct.IsCancellationRequested) { }
            return await Get("/x/article/view?id="+id,ct,false,90,"https://www.bilibili.com/read/cv"+id+"/");
        }
        public async Task<JToken> Opus(string id,CancellationToken ct)
        {
            await Device(ct);
            return await Get("/x/polymer/web-dynamic/v1/opus/detail?id="+id+"&timezone_offset=-480&features=htmlNewStyle",ct,false,90,"https://www.bilibili.com/opus/"+id);
        }
        public Task<JToken> Topics(string word,int page,CancellationToken ct) => Get("/x/topic/pub/search?keywords="+Uri.EscapeDataString(word)+"&page_num="+page+"&page_size=20",ct,false,60);
        public Task<JToken> TopicFeed(long id,string offset,CancellationToken ct) =>
            Get("/x/polymer/web-dynamic/v1/feed/topic?topic_id="+id+"&sort_by=0&page_size=20&source=Web&features=itemOpusStyle&offset="+Uri.EscapeDataString(offset??""),ct);
    }
}
