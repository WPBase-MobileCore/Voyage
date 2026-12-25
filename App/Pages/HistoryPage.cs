using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Voyage
{
    internal sealed class HistoryPage : FeedPage
    {
        internal HistoryPage(MainPage shell):base(shell,"历史",true){}
        protected override async Task<Entry[]> Fetch(int page,CancellationToken ct)
        {
            if(Shell.Api.Account=="")
            {
                Feed.More=false;
                return Shell.LocalHistory.Select(Shell.HistoryRow).ToArray();
            }
            try
            {
                // A cursor page may contain only live rooms or articles.
                for(int n=0;n<5;n++)
                {
                    var rows=await base.Fetch(page,ct);
                    if(rows.Length>0 || !Feed.More)return rows;
                }
                return new Entry[0];
            }
            catch(Fault) when(page==1 && !ct.IsCancellationRequested && Shell.LocalHistory.Any())
            {
                Shell.Toast("暂时显示本机历史");Feed.More=false;
                return Shell.LocalHistory.Select(Shell.HistoryRow).ToArray();
            }
        }
        protected override Entry[] Parse(JToken data)
        {
            var rows=(data["list"] as JArray??new JArray()).Select(WatchPoint.Parse)
                .Where(x=>x!=null).Select(Shell.Merge).ToList();
            if(Feed.Offset=="")rows.AddRange(Shell.LocalHistory.Where(x=>x.Pending && rows.All(r=>r.Cid!=x.Cid)));
            var c=data["cursor"];
            if(c==null || (long?)c["max"]==0)Feed.More=false;
            else Feed.Offset="&max="+c["max"]+"&view_at="+c["view_at"]+"&business="+Uri.EscapeDataString((string)c["business"]??"");
            return rows.OrderByDescending(x=>x.Updated).Select(Shell.HistoryRow).ToArray();
        }
    }
    public sealed partial class MainPage
    {
        internal Entry HistoryRow(WatchPoint row)
        {
            string stamp=DateTimeOffset.FromUnixTimeSeconds(row.Updated).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            string part=(row.Page>0?"P"+row.Page+" ":"")+row.Part;
            string progress=row.Finished?"已看完":Clock(row.Seconds)+(row.Duration>0?" / "+Clock(row.Duration):"");
            return Make(row.Title,stamp+"  "+part,()=>Video(row.Aid.ToString(),row.Episode,row.Cid,row.Page),row.Cover,progress);
        }
    }
}
