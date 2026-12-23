using Newtonsoft.Json.Linq;

namespace Voyage
{
    internal sealed class RankingPage : FeedPage
    {
        internal RankingPage(MainPage shell):base(shell,"排行","全站排行榜"){}
        protected override Entry[] Parse(JToken data)
        {
            var rows=base.Parse(data);
            for(int i=0;i<rows.Length;i++)rows[i].Title=(i+1).ToString("00")+"   "+rows[i].Title;
            return rows;
        }
    }
}
