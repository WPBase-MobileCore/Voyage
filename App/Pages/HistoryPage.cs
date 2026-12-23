using Newtonsoft.Json.Linq;

namespace Voyage
{
    internal sealed class HistoryPage : FeedPage
    {
        internal HistoryPage(MainPage shell):base(shell,"历史","观看历史",true,account:true){}
        protected override Entry[] Parse(JToken data)
        {
            var rows=base.Parse(data);
            var c=data["cursor"];
            if(c==null || (long?)c["max"]==0)Feed.More=false;
            else Feed.Offset="&max="+c["max"]+"&view_at="+c["view_at"]+"&business="+System.Uri.EscapeDataString((string)c["business"]??"");
            return rows;
        }
    }
}
