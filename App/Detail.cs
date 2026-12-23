using System;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Windows.UI.Xaml;

namespace Voyage
{
    public sealed partial class MainPage
    {
        Task Video(string id,long episode=0,long part=0)
        {
            return Browse("视频",async(n,ct)=>{
                var info=await api.View(id,ct);
                ct.ThrowIfCancellationRequested();
                long a=(long)info["aid"],c=part==0?(long)info["cid"]:part,owner=(long)info["owner"]["mid"];
                var detail=view;
                Heading.Text=detail.Name=(string)info["title"];
                detail.Restart=()=>Begin(a,c,episode,0);
                detail.Tools=()=>{
                    Link(Actions,"选集",()=>{Items.ScrollIntoView(detail.Rows[0]);return Task.CompletedTask;});
                    Link(Actions,"评论",()=>Replies(a,0));
                    Link(Actions,"相关推荐",()=>Browse("相关推荐",async(i,t)=>{var r=await api.Related(a,t);t.ThrowIfCancellationRequested();Cards(r);}));
                    Link(Actions,"点赞",()=>Change("点赞",()=>api.Like(a,page.Token)));
                    Link(Actions,"投币",()=>Change("投币",()=>api.Coin(a,page.Token)));
                    Link(Actions,"收藏",()=>Folders(a));
                    Link(Actions,"稍后再看",()=>Change("稍后再看",()=>api.Later(a,page.Token)));
                    Link(Actions,"关注",()=>Change("关注",()=>api.Follow(owner,page.Token)));
                };
                detail.Tools();
                Add(Field(info,"owner.name"),Field(info,"stat.view")+" 播放  ·  "+Field(info,"stat.danmaku")+" 弹幕",()=>User(owner),Field(info,"owner.face"),"UP");
                foreach(var p in info["pages"])
                {
                    long key=(long)p["cid"];
                    Add("P"+p["page"]+"    "+p["part"],Clock((double)p["duration"]),async()=>{
                        detail.Restart=()=>Begin(a,key,episode,0);
                        await detail.Restart();
                    });
                }
                Add(Field(info,"desc"),Field(info,"bvid"),null,"","",12);
                await detail.Restart();
            });
        }
        Task OpenRoom(long id)=>Browse("直播间",async(n,ct)=>{
            var init=await api.Resolve(id,ct);
            long real=(long)init["room_id"];
            var info=await api.Room(real,ct);ct.ThrowIfCancellationRequested();
            view.Name=Heading.Text=Field(info,"title");
            Add(Field(info,"area_name")+" · 房间 "+real,Field(info,"online")+" 人气",()=>User((long)info["uid"]),Field(info,"user_cover","keyframe"),"直播");
            if((int)init["live_status"]!=1){Add("主播暂未开播","");return;}
            view.Restart=()=>Begin(0,0,0,real);
            await view.Restart();
        });
        Task Replies(long video,long root)=>Browse(root==0?"评论":"楼中楼",async(n,ct)=>{
            var result=await api.Comments(video,root,n,ct);ct.ThrowIfCancellationRequested();
            var rows=result["replies"];
            if(rows==null)throw new Fault(Failure.Contract,"缺少评论字段");
            if(rows.Type==JTokenType.Null)return;
            foreach(var r in rows)
            {
                long count=(long?)r["rcount"]??0;
                var mid=(long)r["mid"];var rid=(long)r["rpid"];
                Add(Field(r,"content.message"),Field(r,"member.uname")+"  ·  "+r["like"]+" 赞"+(count>0?"  ·  "+count+" 条回复":""),()=>
                    root==0 && count>0?Replies(video,rid):User(mid),"","",30);
            }
        },true);
    }
}
