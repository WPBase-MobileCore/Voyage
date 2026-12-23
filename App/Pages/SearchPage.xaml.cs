using System;
using System.Text.RegularExpressions;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace Voyage
{
    public sealed partial class SearchPage : Page, IChannel
    {
        readonly MainPage shell;
        static readonly string[] Kinds={"video","media_bangumi","live_room","bili_user"};
        internal SearchPage(MainPage host)
        {
            InitializeComponent();
            shell=host;
            Kind.SelectionChanged+=(s,e)=>
            {
                Query.PlaceholderText=Kind.SelectedIndex==2?"主播或房间号":"关键词或 BV 号";
                VideoSortPanel.Visibility=Kind.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;
            };
        }
        public void Stop()=>Results.Stop();
        public void SetHomeRefresh(bool visible)=>Results.SetRefreshVisible(visible);
        void QueryKey(object sender,KeyRoutedEventArgs e)
        {
            if(e.Key==VirtualKey.Enter){e.Handled=true;Search(sender,e);}
        }
        async void Search(object sender,RoutedEventArgs e)
        {
            string word=Query.Text.Trim();
            if(word=="" || Kind.SelectedIndex<0)
            {
                Stop();Results.Visibility=Visibility.Collapsed;Hint.Visibility=Visibility.Visible;
                Tip.Text="请输入搜索内容";Query.Focus(FocusState.Programmatic);return;
            }
            var kind=Kinds[Kind.SelectedIndex];
            var order=(Order.SelectedItem as ComboBoxItem)?.Tag?.ToString()??"totalrank";
            var orderLabel=(Order.SelectedItem as ComboBoxItem)?.Content?.ToString()??"综合排序";
            var bv=Regex.Match(word,@"BV[0-9A-Za-z]{10}");
            long id;
            if(bv.Success){await shell.Guard(()=>shell.Video(bv.Value));return;}
            if(kind=="live_room" && long.TryParse(word,out id) && id>0){await shell.Guard(()=>shell.OpenRoom(id));return;}
            Hint.Visibility=Visibility.Collapsed;Results.Visibility=Visibility.Visible;
            string label="“"+word+"” 的"+Kind.SelectedItem+"结果"+(kind=="video"?" · "+orderLabel:"");
            await Results.Start(shell,label,true,kind=="video" || kind=="live_room",async(n,ct)=>{
                var data=await shell.Api.Search(kind,word,n,ct,order);
                ct.ThrowIfCancellationRequested();
                return shell.Cards(data,kind);
            });
        }
    }
}
