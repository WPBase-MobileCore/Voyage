using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Xaml.Controls;
using Windows.Storage;
using Newtonsoft.Json.Linq;

namespace Voyage
{
    internal interface IChannel
    {
        void Stop();
        ChannelView View {get;}
    }

    internal abstract class FeedPage : Page, IChannel
    {
        protected readonly ChannelView Feed=new ChannelView();
        protected readonly MainPage Shell;
        readonly string channel;
        readonly bool personal;
        int recommendationBase;

        protected FeedPage(MainPage shell,string name,bool more=false,bool grid=true,bool account=false)
        {
            Shell=shell;channel=name;personal=account;
            Content=Feed;Feed.EmptyText=Empty;
            _=Feed.Start(shell,more,grid,Load);
        }
        public void Stop()=>Feed.Stop();
        public ChannelView View=>Feed;
        protected virtual string Empty=>"暂无内容";
        Task<Entry[]> Load(int page,CancellationToken ct)
        {
            if(personal && Shell.Api.Account=="")throw new Fault(Failure.Auth,"请先登录");
            return Fetch(page,ct);
        }
        protected virtual async Task<Entry[]> Fetch(int page,CancellationToken ct)
        {
            var data=await Request(page,ct);
            ct.ThrowIfCancellationRequested();
            return Parse(data);
        }
        protected virtual Task<JToken> Request(int page,CancellationToken ct)
        {
            int requestPage=page;
            if(channel=="推荐")
            {
                if(page==1)
                {
                    var values=ApplicationData.Current.LocalSettings.Values;
                    recommendationBase=values.ContainsKey("recommendationFreshIndex")
                        ? Convert.ToInt32(values["recommendationFreshIndex"]):1;
                    if(recommendationBase<1)recommendationBase=1;
                    values["recommendationFreshIndex"]=recommendationBase+20;
                }
                requestPage=recommendationBase+page-1;
            }
            return channel=="收藏夹"?Shell.Api.Folders(Shell.Api.Account,ct):Shell.Api.Feed(channel,requestPage,Feed.Offset,ct);
        }
        protected virtual Entry[] Parse(JToken data)=>Shell.Cards(data["list"]);
    }
}
