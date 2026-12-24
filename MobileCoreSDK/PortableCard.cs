using System;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;

namespace MegaApp.Sdk.Uwp
{
    // Portable projection of CardEnvelopeDto. Never use inline data as a verified share_ref.
    public sealed class PortableCard
    {
        public const string Format = "MobileCore.Card.2.0";
        public const string Marker = "[MobileCore Card 2.0]\n";
        public string Title, Description, Type, Web, Link, Comment, Wire;
        public JObject Payload;
        public static string Create(string app,string type,string id,string title,string description,string cover,string web,string deep,JObject details=null)
        {
            var obj=new JObject {
                ["schema_version"]="2.0",["app_id"]=app,["card_type_id"]=type,
                ["content_ref"]=new JObject {["app_id"]=app,["content_type_id"]=type,["provider_content_id"]=id},
                ["payload"]=new JObject {["title"]=title,["description"]=description,["cover"]=cover,["original_url"]=web,["deep_link"]=deep,["details"]=details},
                ["fallback_title"]=title,["fallback_url"]=web
            };
            return Marker+obj.ToString(Newtonsoft.Json.Formatting.None);
        }
        public static bool TryParse(string text,out PortableCard result)
        {
            result=null;
            if (text==null || text.Length>8192) return false;
            text=text.Replace("\r\n","\n");
            int i=text.LastIndexOf(Marker,StringComparison.Ordinal);
            if(i<0)return false;
            try {
                var o=JObject.Parse(text.Substring(i+Marker.Length));
                var p=o["payload"] as JObject ?? new JObject();
                string title=(string)o["fallback_title"], type=(string)o["card_type_id"];
                if(string.IsNullOrWhiteSpace(title)||title.Length>200||string.IsNullOrWhiteSpace(type)||type.Length>96)return false;
                var web=(string)o["fallback_url"];
                Uri url;
                if(!Uri.TryCreate(web,UriKind.Absolute,out url)||url.Scheme!="https"||!url.IsDefaultPort||url.UserInfo.Length>0)web=null;
                var deep=(string)p["deep_link"]??"";
                bool safe=(string)o["schema_version"]=="2.0" && (
                    ((type=="amap.place"||type=="amap.route") && Regex.IsMatch(deep,@"\Amobilecore-maps://share/v1/[a-zA-Z0-9._/-]{1,1300}(?:\?via=[a-zA-Z0-9._/-]{1,480})?\z")) ||
                    ((type=="bilibili.video"||type=="bilibili.episode"||type=="bilibili.live") && Regex.IsMatch(deep,@"\Avoyage://(?:video/BV[A-Za-z0-9]{10}/[1-9][0-9]{0,3}|episode/[1-9][0-9]{0,17}/BV[A-Za-z0-9]{10}/[1-9][0-9]{0,3}|live/[1-9][0-9]{0,17})\z")) ||
                    ((type=="petrichor.track"||type=="petrichor.album"||type=="petrichor.song") && Regex.IsMatch(deep,@"\Apetrichor://(?:song|track|album)/[0-9]{1,18}\z")));
                var description=(string)p["description"]??"";
                result=new PortableCard {Wire=text.Substring(i),Comment=text.Substring(0,i).Trim(),Title=title,Type=type,
                    Payload=p,Description=description.Length>500?description.Substring(0,500):description,Web=web,Link=safe?deep:null};
                return true;
            } catch(Exception){return false;}
        }
    }
}
