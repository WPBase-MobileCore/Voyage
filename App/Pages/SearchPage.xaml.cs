using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Voyage
{
    public sealed partial class SearchPage : Page, IChannel
    {
        sealed class Kind
        {
            public string Id,Title,Loaded;
            public ChannelView Results=new ChannelView();
        }
        readonly MainPage shell;
        readonly Kind[] kinds=new[]{
            new Kind{Id="video",Title="视频"},new Kind{Id="bili_user",Title="用户"},new Kind{Id="live_room",Title="直播"},
            new Kind{Id="article",Title="图文"},new Kind{Id="dynamic",Title="动态"},new Kind{Id="media_bangumi",Title="番剧"}
        };
        static readonly string[][] Orders={
            new[]{"totalrank","综合排序"},new[]{"click","最多播放"},new[]{"pubdate","最新发布"},new[]{"dm","最多弹幕"},new[]{"stow","最多收藏"}
        };
        readonly ComboBox order=new ComboBox{HorizontalAlignment=HorizontalAlignment.Left,MinWidth=130,Margin=new Thickness(15,6,0,2)};
        string word="";
        internal SearchPage(MainPage host)
        {
            InitializeComponent();
            shell=host;
            order.ItemsSource=Orders.Select(o=>o[1]).ToArray();order.SelectedIndex=0;
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(order,"视频结果排序");
            order.SelectionChanged+=async(s,e)=>{kinds[0].Loaded=null;await Load();};
            foreach(var kind in kinds)
            {
                UIElement body=kind.Results;
                if(kind.Id=="video")
                {
                    var panel=new Grid();
                    panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                    panel.RowDefinitions.Add(new RowDefinition());
                    panel.Children.Add(order);
                    Grid.SetRow(kind.Results,1);panel.Children.Add(kind.Results);
                    body=panel;
                }
                Kinds.Items.Add(new PivotItem{Header=kind.Title,Margin=new Thickness(0),Content=body});
            }
        }
        public void Stop()
        {
            foreach(var kind in kinds)kind.Results.Stop();
        }
        public ChannelView View=>word!="" && Kinds.SelectedIndex>=0?kinds[Kinds.SelectedIndex].Results:null;
        async void Submit(AutoSuggestBox sender,AutoSuggestBoxQuerySubmittedEventArgs e)
        {
            var text=(e.QueryText??"").Trim();
            if(text=="")return;
            var bv=Regex.Match(text,@"BV[0-9A-Za-z]{10}");
            if(bv.Success){await shell.Guard(()=>shell.Video(bv.Value));return;}
            Stop();
            word=text;
            foreach(var kind in kinds)kind.Loaded=null;
            Hint.Visibility=Visibility.Collapsed;Kinds.Visibility=Visibility.Visible;
            shell.ArrangeBar();
            await Load();
        }
        async void KindChanged(object sender,SelectionChangedEventArgs e){shell?.ArrangeBar();await Load();}
        async Task Load()
        {
            if(word=="" || Kinds.SelectedIndex<0)return;
            var kind=kinds[Kinds.SelectedIndex];
            if(kind.Loaded==word)return;
            kind.Loaded=word;
            string text=word,sort=Orders[Math.Max(0,order.SelectedIndex)][0];
            if(kind.Id=="dynamic")
            {
                await kind.Results.Start(shell,true,false,(n,ct)=>Dynamics(text,n,ct));
                return;
            }
            await kind.Results.Start(shell,true,kind.Id=="video" || kind.Id=="live_room",async(n,ct)=>{
                var data=await shell.Api.Search(kind.Id,text,n,ct,sort);
                ct.ThrowIfCancellationRequested();
                var rows=shell.Cards(data,kind.Id);
                long room;
                if(kind.Id=="live_room" && n==1 && long.TryParse(text,out room) && room>0)
                    rows=new[]{shell.Make("进入直播间 "+room,"按房间号直达",()=>shell.OpenRoom(room))}.Concat(rows).ToArray();
                return rows;
            });
        }
        // The service has no keyword search across dynamics, so each result page walks one matching topic.
        async Task<Entry[]> Dynamics(string text,int page,CancellationToken ct)
        {
            var topics=(await shell.Api.Topics(text,1,ct))["topic_items"] as JArray??new JArray();
            ct.ThrowIfCancellationRequested();
            if(page>topics.Count)return new Entry[0];
            var topic=topics[page-1];
            long id=(long)topic["id"];
            string name="#"+MainPage.Field(topic,"name")+"#";
            var feed=await shell.Api.TopicFeed(id,"",ct);
            ct.ThrowIfCancellationRequested();
            var head=shell.Make(name,MainPage.Field(topic,"stat_desc")+"  ·  查看整个话题",()=>shell.Topic(id,name));
            return new[]{head}.Concat(shell.Posts(MainPage.TopicItems(feed))).ToArray();
        }
    }
}
