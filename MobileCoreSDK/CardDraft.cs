using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MegaApp.Sdk.Uwp
{
    public static class CardDraft
    {
        // Only call after the sender explicitly chose Social. The server binds the draft
        // to its owner. Separate snapshots keep later shares from changing earlier posts.
        public static async Task<string> CreateAsync(MegaClient client,string wire,CancellationToken ct)
        {
            PortableCard value;
            if(!PortableCard.TryParse(wire,out value)||value.Link==null)throw new ArgumentException("Invalid share.");
            var source=JObject.Parse(value.Wire.Substring(PortableCard.Marker.Length));
            string app=(string)source["app_id"];
            var content=new MegaContentRef(app,value.Type,Guid.NewGuid().ToString("N"));
            var payload=new JObject();
            foreach(var pair in value.Payload)
                if(pair.Value.Type==JTokenType.String)payload[pair.Key]=pair.Value;
            payload["details"]=new JObject{
                ["content_id"]=source["content_ref"]["provider_content_id"],
                ["data"]=value.Payload["details"]
            }.ToString(Formatting.None);
            var actions=new List<MegaCardAction>{
                new MegaCardAction{ActionId="open",Label="打开应用",Uri=value.Link,RequiresInstalledApp=true}
            };
            if(value.Web!=null)actions.Add(new MegaCardAction{ActionId="web",Label="网页预览",Uri=value.Web});
            await client.RegisterContentAsync(new MegaContentRegistration{Audience="self",CardTypeId=value.Type,
                ContentRef=content,Payload=payload,FallbackTitle=value.Title,FallbackUrl=value.Web,Actions=actions},ct);
            var record=await client.CreateShareAsync(new MegaShareCreateRequest{ContentRef=content,
                CardTypeId=value.Type,Audience="self",Channel="draft",Actions=actions},ct);
            return new JObject{["schema_version"]="2.0",["source_app_id"]=app,["share_ref"]=record.ShareRef,
                ["fallback_title"]=value.Title,["fallback_url"]=value.Web}.ToString(Formatting.None);
        }
    }
}
