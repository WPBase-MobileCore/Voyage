using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Voyage
{
    internal sealed class LivePage : FeedPage
    {
        internal LivePage(MainPage shell):base(shell,"直播",true){}
        protected override async Task<Entry[]> Fetch(int page,CancellationToken ct)
        {
            var rooms=new List<JToken>();
            if(page==1)rooms.AddRange((await Shell.Api.Feed("直播",1,"",ct))["recommend_room_list"] as JArray??new JArray());
            var picked=new HashSet<string>(rooms.Select(r=>MainPage.Field(r,"roomid")));
            rooms.AddRange(((await Shell.Api.LiveRooms(page,ct))["list"] as JArray??new JArray()).Where(r=>!picked.Contains(MainPage.Field(r,"roomid"))));
            return Shell.Cards(new JArray(rooms),"live_room");
        }
    }

    internal sealed class LiveFollowingPage : FeedPage
    {
        internal LiveFollowingPage(MainPage shell):base(shell,"关注直播",false,account:true){}
        protected override async Task<Entry[]> Fetch(int page,CancellationToken ct)
        {
            var rooms=new List<JToken>();
            // Streamers on air are listed first, so the first page without any ends the search.
            for(int n=1;n<=30;n++)
            {
                var data=await Shell.Api.LiveFollowings(n,ct);
                var batch=data["list"] as JArray??new JArray();
                var active=batch.Where(r=>MainPage.Field(r,"live_status")=="1").ToArray();
                rooms.AddRange(active);
                if(active.Length==0 || n>=((int?)data["totalPage"]??1))break;
            }
            return Shell.Cards(new JArray(rooms),"live_room");
        }
        protected override string Empty=>"关注的主播现在都没有开播";
    }
}
