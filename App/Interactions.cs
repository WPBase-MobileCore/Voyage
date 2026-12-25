using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Voyage
{
    public sealed partial class MainPage
    {
        // Each binding belongs to the page token and client that created it.
        sealed class PersonalAction
        {
            readonly MainPage shell;
            readonly string name;
            readonly string display;
            readonly CancellationToken token;
            readonly Func<Task<int>> read;
            readonly Func<int,Task<int>> write;
            readonly Func<int,string> label;
            readonly Button button;
            readonly bool guest;
            int? value;
            int version;
            public PersonalAction(MainPage shell,string name,Func<Task<int>> read,Func<int,Task<int>> write,Func<int,string> label,string display=null,Panel host=null)
            {
                this.shell=shell;this.name=name;this.display=display??name;this.read=read;this.write=write;this.label=label;
                token=shell.page.Token;guest=shell.api.Account=="";
                // The icon is keyed by the action, never by its numeric count.
                button=shell.Link(name,Click,this.display,host);
                if(!guest)_=Refresh();
            }
            public void Show(int state)
            {
                if(token.IsCancellationRequested)return;
                version++;value=state;
                string text=state==0?display:label(state);
                ((TextBlock)((StackPanel)button.Content).Children.Last()).Text=text;
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(button,state==0 && display!=name?name+" "+display:text);
                if(state>0)button.Foreground=new SolidColorBrush(new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Accent));
                else button.ClearValue(Control.ForegroundProperty);
            }
            public async Task Refresh()
            {
                int expected=++version;
                try
                {
                    int result=await read();
                    if(expected==version)Show(result);
                }
                catch(Exception){if(!token.IsCancellationRequested && expected==version && value.HasValue)shell.Toast(name+"状态暂未能重新校验");}
            }
            async Task Click()
            {
                if(guest){shell.Toast("请先在「我的」中登录");return;}
                if(!value.HasValue)
                {
                    await Refresh();
                    if(!token.IsCancellationRequested)shell.Toast(value.HasValue?"已更新状态，请确认后操作":"未能读取"+name+"状态");
                    return;
                }
                token.ThrowIfCancellationRequested();
                int before=value.Value;
                version++;
                int result=await write(before);
                token.ThrowIfCancellationRequested();
                Show(result);
                await Refresh();
            }
        }
        PersonalAction ToggleLink(string name,string selected,Func<Task<bool>> read,Func<bool,Task<JToken>> change,string display=null,Panel host=null)
        {
            return new PersonalAction(this,name,async()=>await read()?1:0,async old=>{
                await change(old==0);return old==0?1:0;
            },state=>state==0?name:selected,display,host);
        }
        void FollowLink(long mid,Panel host=null)
        {
            var client=api;var ct=page.Token;
            if(mid>0 && client.Account!=mid.ToString())
                ToggleLink("关注","已关注",()=>client.Following(mid,ct),on=>client.Follow(mid,ct,on),host:host);
        }
        void VideoActions(long video,int limit,string likes,string coins,string favorites)
        {
            var client=api;var ct=page.Token;
            var like=ToggleLink("点赞","已点赞",()=>client.Liked(video,ct),on=>client.Like(video,ct,on),likes);
            new PersonalAction(this,"投币",()=>client.Coined(video,ct),
                count=>GiveCoins(video,limit,count,ct,()=>{like.Show(1);_=like.Refresh();}),
                count=>count>0?"已投 "+count:"投币",coins);
            new PersonalAction(this,"收藏",async()=>await client.Saved(video,ct)?1:0,
                before=>ChooseFolder(client,video,before,ct),n=>n>0?"已收藏":"收藏",favorites);
            ToggleLink("稍后再看","已加稍后",()=>client.Queued(video,ct),on=>client.Later(video,ct,on));
        }
        async Task<int> ChooseFolder(Bili client,long video,int before,CancellationToken ct)
        {
            var data=await client.VideoFolders(video,ct);
            ct.ThrowIfCancellationRequested();
            var folders=data["list"] as JArray;
            if(folders==null || folders.Count==0 || folders.Any(x=>x["fav_state"]==null))
                throw new Fault(Failure.Contract,"没有可用的收藏夹信息");
            var selected=folders.Where(x=>(int)x["fav_state"]==1).ToList();
            var choices=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,
                ItemsSource=folders.Select(x=>((int)x["fav_state"]==1?"移出 · ":"加入 · ")+Field(x,"title")).ToArray(),
                SelectedIndex=selected.Count>0?folders.IndexOf(selected[0]):0};
            var dialog=new ContentDialog{Title="管理收藏",Content=choices,PrimaryButtonText="确认",SecondaryButtonText="取消"};
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary || choices.SelectedIndex<0)return before;
            ct.ThrowIfCancellationRequested();
            var folder=folders[choices.SelectedIndex];
            bool add=(int)folder["fav_state"]==0;
            await client.Favorite(video,(long)folder["id"],ct,add);
            return add || selected.Count>1?1:0;
        }
    }
}

