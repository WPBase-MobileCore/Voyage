using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Data.Xml.Dom;
using Windows.Storage;
using Windows.UI.Notifications;

namespace Voyage.Background
{
    // Compiled into both the app and the background component. It avoids the app's libraries because
    // background tasks on phones run under a small memory limit.
    static class TileFeed
    {
        internal const int Default=4;
        internal static readonly string[] Names={"","推荐","直播","动态","热门","排行"};
        static readonly string[] Sources={"",
            "https://api.bilibili.com/x/web-interface/index/top/feed/rcmd?fresh_type=3&ps=12",
            "https://api.live.bilibili.com/xlive/web-interface/v1/index/getList?platform=web",
            "https://api.bilibili.com/x/polymer/web-dynamic/v1/feed/all?timezone_offset=-480&type=all",
            "https://api.bilibili.com/x/web-interface/popular?pn=1&ps=10",
            "https://api.bilibili.com/x/web-interface/ranking/v2?rid=0&type=all"};
        sealed class Story { public string Title="",Detail="",Image=""; }

        internal static async Task<string> Refresh(int channel,string session,string device,bool background)
        {
            string result;
            try
            {
                if(channel<=0 || channel>=Names.Length)
                {
                    TileUpdateManager.CreateTileUpdaterForApplication().Clear();
                    result="已关闭，使用静态图标。";
                }
                else if(channel==3 && string.IsNullOrEmpty(session))
                {
                    TileUpdateManager.CreateTileUpdaterForApplication().Clear();
                    result="关注动态需要先登录。";
                }
                else
                {
                    var stories=await Load(channel,session,device);
                    if(stories.Count==0)throw new Exception("没有可显示的内容");
                    Paint(Names[channel],stories);
                    result=DateTime.Now.ToString("M-d HH:mm")+(background?" 后台更新了 ":" 更新了 ")+stories.Count+" 条「"+Names[channel]+"」。";
                }
            }
            catch(Exception e){result=DateTime.Now.ToString("M-d HH:mm")+" 更新失败："+e.Message;}
            ApplicationData.Current.LocalSettings.Values["tileState"]=result;
            return result;
        }

        static async Task<List<Story>> Load(int channel,string session,string device)
        {
            using(var handler=new HttpClientHandler{UseCookies=false,AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate})
            using(var http=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(20)})
            {
                http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent","Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36");
                http.DefaultRequestHeaders.Referrer=new Uri("https://www.bilibili.com/");
                var cookie=string.Join("; ",new[]{session,(session??"").Contains("buvid3=")?"":device}.Where(p=>!string.IsNullOrEmpty(p)));
                if(cookie!="")http.DefaultRequestHeaders.TryAddWithoutValidation("Cookie",cookie);
                var root=JsonObject.Parse(await http.GetStringAsync(Sources[channel]));
                double code=root.GetNamedNumber("code",-1);
                if(code!=0)throw new Exception("服务返回 "+code);
                var data=root.GetNamedObject("data");
                var rows=data.GetNamedArray(channel==1?"item":channel==2?"recommend_room_list":channel==3?"items":"list",new JsonArray());
                var stories=new List<Story>();
                foreach(var row in rows)
                {
                    if(row.ValueType!=JsonValueType.Object)continue;
                    var story=channel==3?Dynamic(row.GetObject()):Card(row.GetObject());
                    if(story!=null && story.Title!="" && story.Image!="")stories.Add(story);
                    if(stories.Count==5)break;
                }
                return stories;
            }
        }
        static string Text(JsonObject from,string path)
        {
            var names=path.Split('.');
            for(int i=0;i<names.Length;i++)
            {
                if(from==null || !from.ContainsKey(names[i]))return "";
                var value=from.GetNamedValue(names[i]);
                if(i==names.Length-1)
                    return value.ValueType==JsonValueType.String?value.GetString():value.ValueType==JsonValueType.Number?value.GetNumber().ToString("0"):"";
                from=value.ValueType==JsonValueType.Object?value.GetObject():null;
            }
            return "";
        }
        static string First(params string[] values)=>values.FirstOrDefault(v=>v!="")??"";
        static Story Card(JsonObject row)
        {
            var kind=Text(row,"goto");
            if(kind!="" && kind!="av")return null;
            double views;
            string count=First(Text(row,"stat.view"),Text(row,"online"));
            if(double.TryParse(count,out views) && views>=10000)count=(views/10000).ToString("0.#")+" 万";
            string author=First(Text(row,"owner.name"),Text(row,"uname"));
            return new Story{
                Title=Text(row,"title"),
                Detail=author+(count==""?"":" · "+count+(Text(row,"roomid")!=""?" 人气":" 播放")),
                Image=First(Text(row,"pic"),Text(row,"cover"),Text(row,"user_cover"),Text(row,"keyframe"))
            };
        }
        static Story Dynamic(JsonObject row)
        {
            const string major="modules.module_dynamic.major.";
            string image=Text(row,major+"archive.cover");
            foreach(var list in new[]{"opus.pics","draw.items"})
                if(image=="")image=Picture(row,major+list);
            return new Story{
                Title=First(Text(row,major+"archive.title"),Text(row,"modules.module_dynamic.desc.text"),Text(row,major+"opus.title"),Text(row,major+"opus.summary.text"),"分享了图片"),
                Detail=Text(row,"modules.module_author.name")+" · "+Text(row,"modules.module_author.pub_time"),
                Image=image
            };
        }
        static string Picture(JsonObject row,string path)
        {
            foreach(var name in path.Split('.'))
            {
                if(!row.ContainsKey(name))return "";
                var value=row.GetNamedValue(name);
                if(value.ValueType==JsonValueType.Array)
                {
                    var list=value.GetArray();
                    if(list.Count==0 || list[0].ValueType!=JsonValueType.Object)return "";
                    return First(Text(list[0].GetObject(),"url"),Text(list[0].GetObject(),"src"));
                }
                if(value.ValueType!=JsonValueType.Object)return "";
                row=value.GetObject();
            }
            return "";
        }

        static void Paint(string channel,List<Story> stories)
        {
            var updater=TileUpdateManager.CreateTileUpdaterForApplication();
            updater.EnableNotificationQueue(true);
            updater.Clear();
            // The queue shows the newest entry first.
            for(int i=stories.Count-1;i>=0;i--)
                updater.Update(new TileNotification(Draw(channel,stories,i)){Tag="story"+i,ExpirationTime=DateTimeOffset.Now.AddHours(12)});
        }
        static XmlDocument Draw(string channel,List<Story> stories,int index)
        {
            var xml=new XmlDocument();
            xml.LoadXml("<tile><visual/></tile>");
            var visual=(XmlElement)xml.SelectSingleNode("/tile/visual");
            visual.SetAttribute("branding","name");
            visual.SetAttribute("displayName",channel);
            var story=stories[index];

            var medium=Node(xml,visual,"binding","template","TileMedium","hint-textStacking","bottom");
            Cover(xml,medium,story,"@300w_300h_1c.jpg","background",50);
            Line(xml,medium,story.Title,"caption",3);

            var wide=Node(xml,visual,"binding","template","TileWide","hint-textStacking","bottom");
            Cover(xml,wide,story,"@620w_300h_1c.jpg","background",45);
            Line(xml,wide,story.Title,"base",2);
            Line(xml,wide,story.Detail,"captionSubtle",1);

            var large=Node(xml,visual,"binding","template","TileLarge");
            var hero=Cover(xml,large,story,"@620w_349h_1c.jpg",null,0);
            hero.SetAttribute("hint-removeMargin","true");
            Line(xml,large,story.Title,"base",2);
            Line(xml,large,story.Detail,"captionSubtle",1);
            if(stories.Count>1)
            {
                var next=stories[(index+1)%stories.Count];
                var group=Node(xml,large,"group");
                Cover(xml,Node(xml,group,"subgroup","hint-weight","32"),next,"@240w_135h_1c.jpg",null,0);
                var side=Node(xml,group,"subgroup","hint-textStacking","center");
                Line(xml,side,next.Title,"caption",2);
                Line(xml,side,next.Detail,"captionSubtle",1);
            }
            return xml;
        }
        static XmlElement Node(XmlDocument xml,XmlElement parent,string name,params string[] attributes)
        {
            var node=xml.CreateElement(name);
            for(int i=0;i<attributes.Length;i+=2)node.SetAttribute(attributes[i],attributes[i+1]);
            parent.AppendChild(node);
            return node;
        }
        static XmlElement Cover(XmlDocument xml,XmlElement parent,Story story,string size,string placement,int overlay)
        {
            var address=story.Image.StartsWith("//")?"https:"+story.Image:story.Image.Replace("http://","https://");
            // Tile images over 200 KB are dropped by the system, so always ask the image host for a small one.
            var node=Node(xml,parent,"image","src",address.Split('@')[0]+size);
            if(placement!=null)
            {
                node.SetAttribute("placement",placement);
                node.SetAttribute("hint-overlay",overlay.ToString());
            }
            return node;
        }
        static void Line(XmlDocument xml,XmlElement parent,string text,string style,int lines)
        {
            text=(text??"").Replace('\r',' ').Replace('\n',' ').Trim();
            if(text=="")return;
            if(text.Length>90)text=text.Substring(0,char.IsHighSurrogate(text[88])?88:89)+"…";
            var node=Node(xml,parent,"text","hint-style",style,"hint-wrap","true","hint-maxLines",lines.ToString());
            node.AppendChild(xml.CreateTextNode(text));
        }
    }
}
