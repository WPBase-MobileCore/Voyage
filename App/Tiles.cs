using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Voyage
{
    public sealed partial class MainPage
    {
        // Persisted indices. Never use the visible page as the source: requests can finish after navigation.
        static readonly string[] TileChannels={"","推荐","直播","动态","热门","排行"};
        readonly Dictionary<string,string[][]> summaries=new Dictionary<string,string[][]>();
        void InitTiles()
        {
            var saved=(int)Setting("tileTheme",4);
            TileTheme.SelectedIndex=saved>=0 && saved<TileChannels.Length?saved:0;
            TileTheme.SelectionChanged+=(s,e)=>{
                int index=TileTheme.SelectedIndex;
                if(index<0)return;
                settings["tileTheme"]=(double)index;
                UpdateTile(true);
            };
            UpdateTile(false);
        }
        void ResetAccountTiles()
        {
            summaries.Clear();
            UpdateTile(true);
        }
        internal void PublishTile(string channel,Entry[] rows)
        {
            if(!TileChannels.Contains(channel))return;
            // Keep only short text, never the navigation closures or image objects.
            summaries[channel]=rows.Where(x=>!string.IsNullOrWhiteSpace(x.Title)).Take(3)
                .Select(x=>new[]{TrimTile(x.Title),TrimTile(x.Detail)}).ToArray();
            if(TileTheme.SelectedIndex>=0 && channel==TileChannels[TileTheme.SelectedIndex])UpdateTile(true);
        }
        static string TrimTile(string value)
        {
            var text=(value??"").Replace('\n',' ').Replace('\r',' ').Trim();
            if(text.Length<=90)return text;
            return text.Substring(0,char.IsHighSurrogate(text[89])?89:90)+"…";
        }
        void UpdateTile(bool clear)
        {
            int index=TileTheme.SelectedIndex;
            if(index<0)return;
            string channel=TileChannels[index];
            try
            {
                var updater=TileUpdateManager.CreateTileUpdaterForApplication();
                if(clear || index==0 || (index==3 && api.Account==""))updater.Clear();
                if(index==0){TileStatus.Text="已关闭，使用静态图标。";return;}
                if(index==3 && api.Account==""){TileStatus.Text="请先登录，再打开动态页。";return;}
                string[][] rows;
                if(!summaries.TryGetValue(channel,out rows) || rows.Length==0)
                {
                    TileStatus.Text="打开或刷新「"+channel+"」后更新。请将本应用固定到开始屏幕。";
                    return;
                }
                if(updater.Setting!=NotificationSetting.Enabled)
                {
                    TileStatus.Text="系统未启用此应用的磁贴通知。";return;
                }
                var xml=new XmlDocument();
                xml.LoadXml("<tile><visual branding='none'/></tile>");
                var visual=xml.SelectSingleNode("/tile/visual");
                foreach(var size in new[]{"TileMedium","TileWide","TileLarge"})
                {
                    var binding=xml.CreateElement("binding");
                    binding.SetAttribute("template",size);
                    visual.AppendChild(binding);
                    TileLine(xml,binding,TileTheme.SelectedItem.ToString(),"captionSubtle",1);
                    TileLine(xml,binding,rows[0][0],"body",size=="TileMedium"?3:2);
                    if(size!="TileMedium")
                    {
                        TileLine(xml,binding,rows[0][1],"captionSubtle",1);
                        if(size=="TileLarge")
                            foreach(var next in rows.Skip(1))
                            {
                                TileLine(xml,binding,next[0],"body",2);
                                TileLine(xml,binding,next[1],"captionSubtle",1);
                            }
                    }
                }
                updater.Update(new TileNotification(xml){
                    ExpirationTime=DateTimeOffset.Now.AddHours(index==2?1:6)
                });
                TileStatus.Text="已提交更新 · "+DateTime.Now.ToString("HH:mm")+"，刷新「"+channel+"」可更新内容。";
            }
            catch(Exception ex){TileStatus.Text="磁贴更新失败："+ex.Message;}
        }
        static void TileLine(XmlDocument xml,XmlElement parent,string text,string style,int lines)
        {
            if(string.IsNullOrEmpty(text))return;
            var node=xml.CreateElement("text");
            node.SetAttribute("hint-style",style);
            node.SetAttribute("hint-wrap","true");
            node.SetAttribute("hint-maxLines",lines.ToString());
            node.AppendChild(xml.CreateTextNode(text));
            parent.AppendChild(node);
        }
    }
}
