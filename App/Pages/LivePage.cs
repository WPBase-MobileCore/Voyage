using Newtonsoft.Json.Linq;

namespace Voyage
{
    internal sealed class LivePage : FeedPage
    {
        internal LivePage(MainPage shell):base(shell,"直播","正在直播"){}
        protected override Entry[] Parse(JToken data)=>Shell.Cards(data["recommend_room_list"],"live_room");
    }
}
