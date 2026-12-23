using System;
using System.Linq;
using System.Threading.Tasks;
using Voyage.Background;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Background;
using Windows.UI.Notifications;

namespace Voyage
{
    public sealed partial class MainPage
    {
        const string TileTaskName="tile";
        const uint TileMinutes=30;
        void InitTiles()
        {
            var saved=(int)Setting("tileTheme",TileFeed.Default);
            TileTheme.SelectedIndex=saved>=0 && saved<TileFeed.Names.Length?saved:0;
            TileTheme.SelectionChanged+=async(s,e)=>{
                int index=TileTheme.SelectedIndex;
                if(index<0)return;
                settings["tileTheme"]=(double)index;
                await Guard(RefreshTile);
            };
            _=Guard(RefreshTile);
        }
        async Task RefreshTile()
        {
            string schedule=await ScheduleTile();
            var client=api;
            TileStatus.Text="正在更新磁贴…";
            await TileFeed.Refresh(TileTheme.SelectedIndex,client.Account==""?"":client.Session,settings["device"] as string,false);
            tileSchedule=schedule;
            ShowTileState();
        }
        string tileSchedule="";
        void ShowTileState()
        {
            var state=settings["tileState"] as string??"";
            if(TileTheme.SelectedIndex>0 && TileUpdateManager.CreateTileUpdaterForApplication().Setting!=NotificationSetting.Enabled)
                state="系统关闭了本应用的磁贴通知，请先在系统设置中开启。";
            TileStatus.Text=(state+" "+tileSchedule).Trim();
        }
        // Returns what to tell the user about background updates.
        async Task<string> ScheduleTile()
        {
            var version=Package.Current.Id.Version;
            string stamp=version.Major+"."+version.Minor+"."+version.Build+"."+version.Revision;
            var existing=BackgroundTaskRegistration.AllTasks.Values.Where(t=>t.Name==TileTaskName).ToArray();
            bool wanted=TileTheme.SelectedIndex>0;
            if(wanted && existing.Length==1 && settings["tileTask"] as string==stamp)return "每 "+TileMinutes+" 分钟在后台更新一次。";
            foreach(var task in existing)task.Unregister(true);
            settings.Remove("tileTask");
            if(!wanted)return "";
            try
            {
                // Access granted to an earlier version does not carry over to an updated package on phones.
                BackgroundExecutionManager.RemoveAccess();
                await BackgroundExecutionManager.RequestAccessAsync();
                var builder=new BackgroundTaskBuilder{Name=TileTaskName,TaskEntryPoint="Voyage.Background.TileTask"};
                builder.SetTrigger(new TimeTrigger(TileMinutes,false));
                builder.AddCondition(new SystemCondition(SystemConditionType.InternetAvailable));
                builder.Register();
                settings["tileTask"]=stamp;
                return "每 "+TileMinutes+" 分钟在后台更新一次。";
            }
            catch(Exception){return "系统不允许后台运行，只在打开应用时更新。";}
        }
    }
}
