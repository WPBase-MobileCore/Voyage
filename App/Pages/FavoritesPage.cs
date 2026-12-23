using Newtonsoft.Json.Linq;

namespace Voyage
{
    internal sealed class FavoritesPage : FeedPage
    {
        internal FavoritesPage(MainPage shell):base(shell,"收藏夹","我的收藏夹",grid:false,account:true){}
        protected override Entry[] Parse(JToken data)=>Shell.FolderRows(data,0);
    }
}
