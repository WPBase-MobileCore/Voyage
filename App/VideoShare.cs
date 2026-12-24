using System;
using System.Globalization;
using System.Text;

namespace Voyage
{
    internal sealed class VideoShare
    {
        internal const string Marker = "[Bilibili 视频]";
        internal const string Format = "MobileCore.Bilibili.Video.v1";
        internal string Title, Bvid, Part, Url, Cover, Key, Deep, Type;
        internal string Card => MegaApp.Sdk.Uwp.PortableCard.Create("mobilecore-voyage-uwp",Type,Key,Title,Part,Cover,Url,Deep);
        internal static VideoShare Live(string title,long room,string cover) =>
            new VideoShare{Title=title,Part="直播间 "+room,Type="bilibili.live",Key=room.ToString(),Cover=cover,
                Deep="voyage://live/"+room,Url="https://live.bilibili.com/"+room};
        internal static VideoShare Create(string title, string bvid, long aid, int page, string part,long episode=0,string cover=null)
        {
            if (string.IsNullOrWhiteSpace(title) || title.Length > 120 || title.Trim() != title ||
                string.IsNullOrWhiteSpace(bvid) || bvid.Length > 20 || aid <= 0 || page < 1) return null;
            var safePart = string.IsNullOrWhiteSpace(part) ? "正片" : part.Trim();
            if (safePart.Length > 120) safePart = safePart.Substring(0, 120);
            var id = Uri.EscapeDataString(bvid);
            return new VideoShare { Title = title, Bvid = bvid, Part = safePart, Cover=cover, Key=episode>0?episode.ToString():bvid,
                Type=episode>0?"bilibili.episode":"bilibili.video",
                Deep="voyage://"+(episode>0?"episode/"+episode+"/":"video/")+id+"/"+page,
                Url = episode>0?"https://www.bilibili.com/bangumi/play/ep"+episode:"https://www.bilibili.com/video/" + id + "?p=" + page.ToString(CultureInfo.InvariantCulture) };
        }
        internal string Message => Marker + "\n《" + Title + "》 · " + Part + "\n" + Url;
        internal string Summary => "《" + Title + "》 · " + Part;
    }
}
