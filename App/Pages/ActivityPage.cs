using Newtonsoft.Json.Linq;

namespace Voyage
{
    internal sealed class ActivityPage : FeedPage
    {
        internal ActivityPage(MainPage shell):base(shell,"动态","关注的 UP 主",true,grid:false,account:true){}
        protected override Entry[] Parse(JToken data)
        {
            var items=data["items"] as JArray;
            if(items==null)throw new Fault(Failure.Contract,"缺少动态列表");
            var rows=new System.Collections.Generic.List<Entry>();
            foreach(var item in items)
            {
                var archive=item.SelectToken("modules.module_dynamic.major.archive");
                var author=MainPage.Field(item,"modules.module_author.name");
                var title=MainPage.Field(item,"modules.module_dynamic.desc.text","modules.module_dynamic.major.archive.title");
                var bv=MainPage.Field(archive,"bvid");
                long mid;
                if(bv!="")rows.Add(Shell.Make(title,author,()=>Shell.Video(bv),MainPage.Field(archive,"cover")));
                else if(title!="" && long.TryParse(MainPage.Field(item,"modules.module_author.mid"),out mid))
                    rows.Add(Shell.Make(title,author,()=>Shell.User(mid),"","",12));
            }
            Feed.Offset=MainPage.Field(data,"offset");
            Feed.More=(bool?)data["has_more"]==true && Feed.Offset!="";
            return rows.ToArray();
        }
    }
}
