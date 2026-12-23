using Newtonsoft.Json.Linq;

namespace Voyage
{
    internal sealed class RecommendationsPage : FeedPage
    {
        internal RecommendationsPage(MainPage shell):base(shell,"推荐","为你推荐",true){}
        protected override Entry[] Parse(JToken data)=>Shell.Cards(data["item"]);
    }
}
