using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Xaml.Controls;
using Newtonsoft.Json.Linq;

namespace Voyage
{
    internal interface IChannel
    {
        void Stop();
        void SetHomeRefresh(bool visible);
    }

    internal abstract class FeedPage : Page, IChannel
    {
        protected readonly ChannelView Feed=new ChannelView();
        protected readonly MainPage Shell;
        readonly string channel;
        readonly bool personal;

        protected FeedPage(MainPage shell,string name,string description,bool more=false,bool grid=true,bool account=false)
        {
            Shell=shell;channel=name;personal=account;
            Content=Feed;
            _=Feed.Start(shell,description,more,grid,Load);
        }
        public void Stop()=>Feed.Stop();
        public void SetHomeRefresh(bool visible)=>Feed.SetRefreshVisible(visible);
        async Task<Entry[]> Load(int page,CancellationToken ct)
        {
            if(personal && Shell.Api.Account=="")throw new Fault(Failure.Auth,"请先登录");
            var data=channel=="收藏夹"?await Shell.Api.Folders(Shell.Api.Account,ct)
                :await Shell.Api.Feed(channel,page,Feed.Offset,ct);
            ct.ThrowIfCancellationRequested();
            var rows=Parse(data);
            if(page==1)Shell.PublishTile(channel,rows);
            return rows;
        }
        protected virtual Entry[] Parse(JToken data)=>Shell.Cards(data["list"]);
    }
}
