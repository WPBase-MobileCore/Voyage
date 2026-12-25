using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Voyage
{
    public sealed class WatchPoint
    {
        public long Aid,Cid,Episode,Updated;
        public int Page,Seconds,Duration;
        public string Title,Part,Cover;
        public bool Pending,Finished;
        public int Retries;
        public static WatchPoint Parse(JToken row)
        {
            var h=row["history"] as JObject;
            if(h==null || ((string)h["business"]!="archive" && (string)h["business"]!="pgc"))return null;
            var item=new WatchPoint{
                Aid=(long?)h["oid"]??0,Cid=(long?)h["cid"]??0,Episode=(long?)h["epid"]??0,
                Updated=(long?)row["view_at"]??0,Page=(int?)h["page"]??0,Part=(string)h["part"],
                Title=(string)row["title"],Cover=(string)row["cover"],
                Seconds=(int?)row["progress"]??-2,Duration=(int?)row["duration"]??0};
            if(item.Aid<=0 || item.Cid<=0 || item.Updated<=0 || item.Seconds< -1)return null;
            item.Finished=item.Seconds==-1 || (item.Duration>0 && item.Seconds>=item.Duration);
            return item;
        }
        public double Resume=>Finished?0:Math.Max(0,Seconds);
        public static WatchPoint Newer(WatchPoint local,WatchPoint cloud)
        {
            if(local==null)return cloud;
            if(cloud==null || local.Aid!=cloud.Aid || local.Cid!=cloud.Cid)return local;
            return cloud.Updated>=local.Updated?cloud:local;
        }
        public static string Prefix(string account)=>"history."+(account==""?"guest":account)+".";
    }
    public sealed partial class Bili
    {
        public Task<JToken> Report(WatchPoint item,CancellationToken ct)
        {
            if(Account=="" || item.Aid<=0 || item.Cid<=0 || item.Seconds<=0 || item.Updated<=0)
                throw new Fault(Failure.Contract,"没有可同步的播放记录");
            return Post("/x/v2/history/report","aid="+item.Aid+"&cid="+item.Cid+"&progress="+item.Seconds,ct,Watch(item.Aid));
        }
        // The cursor is ordered by view_at. Before replaying an offline write, cover the
        // entire interval in which a different device could have written a newer part.
        public async Task<WatchPoint> Recent(long aid,long since,CancellationToken ct)
        {
            string offset="";
            for(int i=0;i<(since>0?5:1);i++)
            {
                var data=await Get("/x/web-interface/history/cursor?ps=30"+offset,ct);
                var rows=data["list"] as JArray;
                if(rows==null)throw new Fault(Failure.Contract,"历史记录格式异常");
                foreach(var row in rows)
                {
                    if((long?)row.SelectToken("history.oid")==aid)
                    {
                        var point=WatchPoint.Parse(row);
                        if(point!=null)return point;
                        if((string)row.SelectToken("history.business")=="archive")throw new Fault(Failure.Contract,"无法确认云端进度");
                    }
                }
                var cursor=data["cursor"];
                if(rows.Count==0 || since==0 || (long?)cursor?["max"]==0 || (long?)cursor?["view_at"]<since)return null;
                if(cursor==null || cursor["view_at"]==null)break;
                offset="&max="+cursor["max"]+"&view_at="+cursor["view_at"]+"&business="+Uri.EscapeDataString((string)cursor["business"]??"");
            }
            throw new Fault(Failure.Contract,"未能确认云端历史时间范围");
        }
    }
}
