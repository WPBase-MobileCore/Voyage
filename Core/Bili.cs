using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Voyage
{
    public sealed partial class Bili
    {
        public Task<JToken> Qr(CancellationToken ct) => Get(Passport+"/x/passport-login/web/qrcode/generate",ct);
        public Task<JToken> Poll(string key,CancellationToken ct) => Get(Passport+"/x/passport-login/web/qrcode/poll?qrcode_key="+Uri.EscapeDataString(key),ct);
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
        public async Task<Uri[]> LiveUrls(long id,int quality,CancellationToken ct)
        {
            var list=new System.Collections.Generic.List<string>();
            try
            {
                var root=await Streams(id,quality,ct);
                foreach(var codec in root.SelectTokens("playurl_info.playurl.stream[*].format[*].codec[*]"))
                {
                    if((string)codec["codec_name"]!="avc") continue;
                    foreach(var line in codec["url_info"])
                        list.Add((string)line["host"]+(string)codec["base_url"]+(string)line["extra"]);
                }
            }
            catch(Fault) { }
            try
            {
                foreach(var line in (await Stream(id,quality,ct))["durl"]) list.Add((string)line["url"]);
            }
            catch(Fault) when(list.Count>0) { }
            return Cdn.Order(list).OrderBy(u=>u.AbsolutePath.EndsWith(".flv")?1:0).ToArray();
        }
        public Task<JToken> Streams(long id,int quality,CancellationToken ct) => Get(Live+"/xlive/web-room/v2/index/getRoomPlayInfo?room_id="+id+"&protocol=0,1&format=0,1,2&codec=0&qn="+quality+"&platform=web&ptype=8",ct,true);
        public Task<JToken> Comments(long id,long root,int page,CancellationToken ct) =>
            Get("/x/v2/reply"+(root==0?"?":"/reply?root="+root+"&")+"type=1&sort=2&oid="+id+"&pn="+page+"&ps=20",ct);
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
                case "动态": return Get("/x/polymer/web-dynamic/v1/feed/all?timezone_offset=-480&type=all&offset="+Uri.EscapeDataString(offset??""),ct);
                case "历史": return Get("/x/web-interface/history/cursor?ps=20"+offset,ct);
                case "稍后再看": return Get("/x/v2/history/toview",ct);
                default: throw new ArgumentException(type);
            }
        }

        public async Task<JArray> Search(string kind,string word,int page,CancellationToken ct,string order="totalrank")
        {
            if (Cookie("buvid3")=="") await Device(ct);
            // These values mirror the video-search modes offered by the web client.
            // Non-video categories ignore the video-only order selector.
            string query="?search_type="+kind+"&keyword="+Uri.EscapeDataString(word)+"&page="+page;
            if(kind=="video" && new[]{"totalrank","click","pubdate","dm","stow"}.Contains(order))
                query+="&order="+order;
            var data=await Get("/x/web-interface/wbi/search/type"+query,ct,true,45);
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
                if((string)device["b_3"]!=null)
                    lock(sync) jar.Add(new Uri(Api),new System.Net.Cookie("buvid3",(string)device["b_3"],"/",".bilibili.com"));
            }
            return Cookie("buvid3");
        }
        public Task<JToken> Like(long aid,CancellationToken ct) => Post("/x/web-interface/archive/like","aid="+aid+"&like=1",ct);
        public Task<JToken> Coin(long aid,CancellationToken ct) => Post("/x/web-interface/coin/add","aid="+aid+"&multiply=1&select_like=0",ct);
        public Task<JToken> Later(long aid,CancellationToken ct) => Post("/x/v2/history/toview/add","aid="+aid,ct);
        public Task<JToken> Favorite(long aid,long fid,CancellationToken ct) => Post("/x/v3/fav/resource/deal","rid="+aid+"&type=2&add_media_ids="+fid,ct);
        public Task<JToken> Follow(long mid,CancellationToken ct) => Post("/x/relation/modify","fid="+mid+"&act=1&re_src=11",ct);
        public Task<JToken> Say(long id,string msg,CancellationToken ct) => Post(Live+"/msg/send","roomid="+id+"&msg="+Uri.EscapeDataString(msg)+"&rnd="+Now+"&color=16777215&fontsize=25&mode=1&bubble=0",ct);
    }
}
