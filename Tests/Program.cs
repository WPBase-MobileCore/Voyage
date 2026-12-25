using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Voyage;
using Newtonsoft.Json.Linq;

sealed class Spy : System.Net.Http.HttpMessageHandler
{
    public sealed class Write { public string Url,Cookie,Origin,Page,Body,Type; }
    public readonly System.Collections.Generic.List<Write> Writes=new();
    public int Devices;
    protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage req,CancellationToken ct)
    {
        string Header(string name)=>req.Headers.TryGetValues(name,out var v)?string.Join(";",v):"";
        string data="{}";
        if(req.Method==System.Net.Http.HttpMethod.Post)
            Writes.Add(new Write{Url=req.RequestUri.ToString(),Cookie=Header("Cookie"),Origin=Header("Origin"),Page=req.Headers.Referrer?.ToString(),Body=await req.Content.ReadAsStringAsync(ct),Type=req.Content.Headers.ContentType.MediaType});
        else if(req.RequestUri.AbsolutePath.EndsWith("/spi")){Devices++;data="{\"b_3\":\"device\",\"b_4\":\"device/4=\"}";}
        else data="{\"wbi_img\":{\"img_url\":\"https://i0.hdslb.com/"+new string('a',32)+".png\",\"sub_url\":\"https://i0.hdslb.com/"+new string('b',32)+".png\"}}";
        return new(){Content=new System.Net.Http.StringContent("{\"code\":0,\"data\":"+data+"}")};
    }
}

class Probe
{
    static CancellationToken ct;
    static async Task Check(string label,Func<Task<string>> run)
    {
        try { Console.WriteLine(label+" "+await run()); }
        catch(Exception ex) { Console.WriteLine(label+" FAIL "+ex.GetType().Name+" "+ex.Message); Environment.ExitCode=1; }
    }
    static async Task Main(string[] args)
    {
        ct=new CancellationTokenSource(TimeSpan.FromSeconds(110)).Token;
        using(var api=new Bili())
        {
            if(args.Length>0 && args[0]=="regression"){await Regression.Run(ct);return;}
            if(args.Length>0 && args[0]=="contracts"){Contracts.Check(args[1],args[2]);return;}
            if(args.Length>0 && args[0]=="search-sort")
            {
                foreach(var order in new[]{"totalrank","click","pubdate","dm","stow"})
                {
                    var rows=await api.Search("video","Windows",1,ct,order);
                    Console.WriteLine(order+" "+rows.Count+" "+(string)rows.First?["title"]);
                    if(rows.Count==0)throw new Exception("empty search for "+order);
                }
                return;
            }
            if(args.Length>0 && args[0]=="checks")
            {
                await Check("packet framing",async()=>{
                    int seen=0;
                    var msg=Packets.Encode(5,"{\"cmd\":\"DANMU_MSG\"}");
                    foreach(int ver in new[]{2,3})
                    {
                        using var memory=new System.IO.MemoryStream();
                        using(System.IO.Stream zip=ver==2?new System.IO.Compression.ZLibStream(memory,System.IO.Compression.CompressionLevel.Fastest,true):
                            new System.IO.Compression.BrotliStream(memory,System.IO.Compression.CompressionLevel.Fastest,true))
                            await zip.WriteAsync(msg.Concat(msg).ToArray());
                        var packet=Packets.Encode(5,"").Concat(memory.ToArray()).ToArray();
                        packet[3]=(byte)packet.Length;packet[7]=(byte)ver;
                        Packets.Parse(packet,(op,obj)=>{if(op==5 && (string)obj["cmd"]=="DANMU_MSG")seen++;});
                    }
                    if(seen!=4)throw new Exception("decoder");
                    try {Packets.Parse(new byte[16],(o,x)=>{});throw new Exception("invalid length");}catch(System.IO.InvalidDataException){}
                    return "OK zlib+brotli 4";
                });
                await Check("live remark",()=>{
                    var r=Chat.Parse(JObject.Parse("{\"cmd\":\"DANMU_MSG\",\"info\":[[0,4,18,16738408,1],\"你好\"]}"));
                    if(r.Text!="你好" || r.Mode!=4 || r.Size!=18 || r.Color!=16738408 || Chat.Parse(JObject.Parse("{\"cmd\":\"DANMU_MSG\"}"))!=null)throw new Exception("remark");
                    return Task.FromResult("OK colour/size/mode");
                });
                await Check("errors",async()=>{
                    try {Bili.Decode("{\"code\":0,\"data\":{\"v_voucher\":\"challenge\"}}");throw new Exception("voucher");}
                    catch(Fault f) when(f.Kind==Failure.Verification){}
                    foreach(int code in new[]{-101,-401,-403,-352,-412,412,429,403})
                    {
                        try {Bili.Decode("{\"code\":"+code+"}");throw new Exception("not reported");}
                        catch(Fault f) when(f.Kind==(code==-101||code==403||code==-401||code==-403?Failure.Auth:Failure.Rate))
                        {
                            if(f.Code!=code || !f.Message.Contains(code.ToString()) ||
                               (f.Kind==Failure.Rate && !f.Message.Contains("限制")))throw;
                        }
                    }
                    using var cancel=new CancellationTokenSource();cancel.Cancel();
                    try {await api.View("2",cancel.Token);throw new Exception("cancel");}catch(OperationCanceledException){}
                    return "OK auth/rate/cancel/verification";
                });
                await Check("write requests",async()=>{
                    using var spy=new Spy();
                    using var user=new Bili("SESSDATA=s; bili_jct=token; DedeUserID=1",spy);
                    await user.Coin(2,2,true,ct);
                    await user.Say(7,"你好 & hi",ct);
                    var coin=spy.Writes[0];var say=spy.Writes[1];
                    if(!coin.Cookie.Contains("buvid3=device") || !coin.Cookie.Contains("SESSDATA=s"))throw new Exception("coin cookie "+coin.Cookie);
                    if(coin.Origin!="https://www.bilibili.com" || !coin.Page.EndsWith("/video/av2/") || !coin.Body.Contains("csrf=token"))throw new Exception("coin source");
                    if(!coin.Body.Contains("multiply=2&select_like=1"))throw new Exception("coin amount");
                    if(say.Origin!="https://live.bilibili.com" || !say.Page.EndsWith("/7") || !say.Url.Contains("w_rid=") || !say.Body.Contains("roomid=7"))throw new Exception("live source");
                    if(!say.Body.Contains("msg="+Uri.EscapeDataString("你好 & hi")+"&"))throw new Exception("live text");
                    await user.Danmaku(2,62131,12.5,"前方高能",ct);
                    await user.LikePost("99",ct);
                    var shot=spy.Writes[2];var like=spy.Writes[3];
                    if(!shot.Url.Contains("/x/v2/dm/post?") || !shot.Url.Contains("w_rid=") || !shot.Body.Contains("oid=62131") || !shot.Body.Contains("progress=12500") || !shot.Body.Contains("msg="+Uri.EscapeDataString("前方高能")))throw new Exception("danmaku "+shot.Body);
                    if(!like.Url.EndsWith("thumb?csrf=token") || (string)JObject.Parse(like.Body)["dyn_id_str"]!="99" || like.Type!="application/json" || shot.Type!="application/x-www-form-urlencoded")throw new Exception("post like");
                    user.AccessToken="token/1";
                    await user.Coin(2,1,false,ct);
                    var app=spy.Writes[4];
                    if(!app.Url.StartsWith("https://app.bilibili.com/x/v2/view/coin/add") || app.Cookie!="" || !app.Body.Contains("access_key=token%2F1&aid=2&appkey=") || !app.Body.Contains("&sign="))throw new Exception("app coin "+app.Body);
                    if(Bili.AppSign(new System.Collections.Generic.Dictionary<string,string>{["local_id"]="0"},0)!="appkey=4409e2ce8ffd12b8&local_id=0&ts=0&sign=e134154ed6add881d28fbdf68653cd9c")throw new Exception(Bili.AppSign(new System.Collections.Generic.Dictionary<string,string>{["local_id"]="0"},0));
                    if(spy.Devices!=1)throw new Exception("device requested "+spy.Devices);
                    using var next=new Bili("SESSDATA=s; bili_jct=token",new Spy());
                    next.RestoreDevice(user.DeviceSession);
                    if(next.DeviceSession!=user.DeviceSession)throw new Exception("device not kept");
                    return "OK device/origin/signature";
                });
                await Check("articles",()=>{
                    var html=Article.Read(JObject.Parse("{\"content\":\"<h1>标题</h1><p>一<b>段</b>&amp;<br/>二</p><figure><img src=\\\"//i0.hdslb.com/a.jpg\\\"/></figure>\"}"));
                    var delta=Article.Read(JObject.FromObject(new{content="{\"ops\":[{\"insert\":\"甲\"},{\"insert\":\"乙\\n丙\"},{\"insert\":{\"native-image\":{\"url\":\"https://i0.hdslb.com/b.jpg\"}}},{\"insert\":\"\\n丁\"}]}"}));
                    var opus=Article.Read(JObject.Parse("{\"content\":\"\",\"opus\":{\"content\":{\"paragraphs\":[{\"text\":{\"nodes\":[{\"word\":{\"words\":\"戊\"}},{\"word\":{\"words\":\"己\"}}]}},{\"pic\":{\"pics\":[{\"url\":\"https://i0.hdslb.com/c.jpg\"}]}}]}}}"));
                    var post=Article.Read(JObject.Parse("{\"item\":{\"modules\":[{\"module_type\":\"MODULE_TYPE_TITLE\",\"module_content\":null},{\"module_content\":{\"paragraphs\":[{\"text\":{\"nodes\":[{\"word\":{\"words\":\"庚\"}},{\"word\":null,\"rich\":{\"text\":\"#辛#\"}}]}},{\"text\":null,\"pic\":{\"pics\":[{\"url\":\"http://i0.hdslb.com/d.jpg\"}]}}]}}]}}"));
                    string Flat(System.Collections.Generic.List<Block> b)=>string.Join("|",b.Select(x=>x.Text??"["+x.Image+"]"));
                    if(Flat(html)!="标题|一段&|二|[//i0.hdslb.com/a.jpg]")throw new Exception(Flat(html));
                    if(Flat(delta)!="甲乙|丙|[https://i0.hdslb.com/b.jpg]|丁")throw new Exception(Flat(delta));
                    if(Flat(opus)!="戊己|[https://i0.hdslb.com/c.jpg]")throw new Exception(Flat(opus));
                    if(Flat(post)!="庚#辛#|[http://i0.hdslb.com/d.jpg]")throw new Exception(Flat(post));
                    return Task.FromResult("OK html/delta/opus/post");
                });
                await Check("CDN failover",async()=>{
                    var rep=Cdn.Select(await api.Player(2,62131,64,true,ct),false,64);
                    var urls=Cdn.Urls(rep);
                    if(urls.Count<2)throw new Exception("no backup");
                    // Deliberate non-range response followed by a real API-provided alternative.
                    var log=new System.Collections.Generic.List<string>();
                    var bytes=await Cdn.Range(new[]{new Uri("https://api.bilibili.com/x/web-interface/nav")}.Concat(urls.Skip(1)).ToList(),0,64,ct,log.Add);
                    Console.WriteLine(string.Join("\n",log));
                    if(log.Count<2 || System.Text.Encoding.ASCII.GetString(bytes,4,4)!="ftyp")throw new Exception("fallback");
                    return "OK ftyp";
                });
                await Check("related",async()=> (await api.Related(2,ct)).Count().ToString());
                await Check("comments",async()=> (await api.Comments("2",1,3,"",ct))["replies"].Count().ToString());
                await Check("profile",async()=> (string)(await api.Profile(2,ct))["name"]);
                await Check("uploads",async()=> (await api.Uploads(2,1,ct)).SelectToken("list.vlist").Count().ToString());
                await Check("season",async()=> (string)(await api.Season(33802,ct))["title"]);
                await Check("empty",async()=> (await api.Search("video","WPBaseVoyage没有这个精确词组392858682",1,ct)).Count.ToString());
                return;
            }
            if(args.Length>0 && args[0]=="feeds")
            {
                await Check("recommendations change",async()=>{
                    var seen=new System.Collections.Generic.HashSet<string>();int total=0;
                    foreach(int page in new[]{1,21,41})
                        foreach(var id in (await api.Feed("推荐",page,"",ct))["item"].Where(r=>(string)r["goto"]=="av").Select(r=>(string)r["bvid"])){total++;seen.Add(id);}
                    if(seen.Count<total*0.8)throw new Exception(seen.Count+"/"+total);
                    return seen.Count+" unique of "+total;
                });
                await Check("avatars",async()=>{
                    var list=(await api.Comments("2",1,3,"",ct))["replies"];
                    if(list.Any(r=>!((string)r.SelectToken("member.avatar")??"").StartsWith("http")))throw new Exception("missing");
                    return list.Count().ToString();
                });
                await Check("comment order",async()=>{
                    var newest=(await api.Comments("2",1,2,"",ct))["replies"].Select(r=>(long)r["ctime"]).ToArray();
                    var popular=(await api.Comments("2",1,3,"",ct))["replies"];
                    if(newest.Zip(newest.Skip(1)).Any(p=>p.First<p.Second))throw new Exception("newest "+string.Join(",",newest));
                    if(newest.Length==0 || (long)popular[0]["ctime"]==newest[0])throw new Exception("same order");
                    return newest.Length+" newest, "+popular.Count()+" popular";
                });
                await Check("thread pages",async()=>{
                    long root=(long)(await api.Comments("2",1,3,"",ct))["replies"].OrderByDescending(r=>(long)r["rcount"]).First()["rpid"];
                    var seen=new System.Collections.Generic.HashSet<long>();var sizes=new System.Collections.Generic.List<int>();
                    for(int n=1;n<=3;n++){var rows=(await api.Replies("2",1,root,n,ct))["replies"] as JArray??new JArray();sizes.Add(rows.Count);foreach(var r in rows)seen.Add((long)r["rpid"]);}
                    if(seen.Count!=sizes.Sum())throw new Exception("repeated rows");
                    return string.Join("+",sizes);
                });
                await Check("search end",async()=>{
                    int n=1,last;
                    do last=(await api.Search("bili_user","Nininote",n++,ct)).Count;while(last>0 && n<8);
                    if(last!=0)throw new Exception("no end");
                    return "ends after page "+(n-2);
                });
                await Check("live rooms",async()=>{
                    var ids=new System.Collections.Generic.HashSet<string>();int total=0;
                    for(int n=1;n<=2;n++)foreach(var r in (await api.LiveRooms(n,ct))["list"]){total++;ids.Add((string)r["roomid"]);}
                    if(total<40)throw new Exception(total.ToString());
                    return ids.Count+" unique of "+total;
                });
                await Check("post comments",async()=>(await api.Comments("40000000",12,3,"",ct))["replies"].Count().ToString());
                await Check("article",async()=>{
                    var hits=await api.Search("article","显卡",1,ct);
                    var data=await api.Article((long)hits[0]["id"],ct);
                    var body=Article.Read(data);var head=Article.Head(data);
                    if(body.Count==0 || head.Title=="" || head.Author=="" || head.Mid==0 || head.Time==0)throw new Exception("incomplete");
                    return hits.Count+" hits, "+body.Count+" blocks, "+body.Count(b=>b.Image!=null)+" images, by "+head.Author;
                });
                await Check("opus",async()=>{
                    var body=Article.Read(await api.Opus("1007269487057043459",ct));
                    if(body.Count==0)throw new Exception("no content");
                    return body.Count+" blocks";
                });
                await Check("topic dynamics",async()=>{
                    var topics=(await api.Topics("显卡",1,ct))["topic_items"];
                    var feed=(await api.TopicFeed((long)topics[0]["id"],"",ct)).SelectToken("topic_card_list.items");
                    if(!feed.Any(i=>i.SelectToken("dynamic_card_item.modules.module_author.name")!=null))throw new Exception("empty");
                    return topics.Count()+" topics, "+feed.Count()+" dynamics";
                });
                return;
            }
            if(args.Length>0 && args[0]=="chat")
            {
                var rooms=(JArray)(await api.Feed("直播",1,"",ct))["recommend_room_list"];
                var best=rooms.OrderByDescending(r=>(int?)r["online"]??0).First();
                long room=args.Length>1?long.Parse(args[1]):(long)best["roomid"];
                room=(long)(await api.Resolve(room,ct))["room_id"];
                Console.WriteLine("Chat "+room+" device="+(await api.Device(ct)).Length);
                var chat=new Chat(api);
                using(var stop=new CancellationTokenSource(55000))
                {
                    int count=0;
                    chat.State+=Console.WriteLine;
                    chat.Message+=m=>{Console.WriteLine("DANMU_MSG length="+m.Text.Length+" color="+m.Color.ToString("X6")); if(++count>=3) stop.Cancel();};
                    await chat.Run(room,stop.Token);
                    Console.WriteLine("Received "+count);
                    if(count==0) Environment.ExitCode=2;
                }
                return;
            }
            if(args.Length>0 && args[0]=="live")
            {
                long id=(long)(await api.Feed("直播",1,"",ct))["recommend_room_list"][0]["roomid"];
                using(var h=Cdn.Client(true))
                {
                    var list=await api.LiveUrls(id,400,ct);
                    await Task.WhenAll(list.Take(8).Select(async u=>{
                        try
                        {
                            using(var res=await h.GetAsync(u,System.Net.Http.HttpCompletionOption.ResponseHeadersRead,ct))
                            {
                                Console.WriteLine(id+" "+u.Host+" "+u.AbsolutePath.Split('.').Last()+" "+(int)res.StatusCode+" "+res.Content.Headers.ContentType);
                            }
                        }catch(Exception e){Console.WriteLine(u.Host+" "+e.GetType().Name);}
                    }));
                }
                return;
            }
            if(args.Length>0 && args[0]=="capture")
            {
                var d=await api.Player(2,62131,64,true,ct);
                var path=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Packages","WPBase.Voyage_sst32qbq6yfac","LocalState");
                foreach(bool audio in new[]{false,true})
                {
                    var rep=Cdn.Select(d,audio,64);
                    int end=int.Parse(((string)rep["SegmentBase"]["indexRange"]).Split('-')[1])+1;
                    var bytes=await Cdn.Range(Cdn.Urls(rep),0,2600000,ct,Console.WriteLine);
                    var name=System.IO.Path.Combine(path,audio?"sound":"picture");
                    System.IO.File.WriteAllBytes(name+".bin",bytes);
                    System.IO.File.WriteAllText(name+".json",new JObject {["end"]=end,["codecs"]=rep["codecs"],["width"]=rep["width"],["height"]=rep["height"]}.ToString());
                }
                return;
            }
            if(args.Length>0 && (args[0]=="dash" || args[0]=="timeline"))
            {
                var d=await api.Player(2,62131,64,true,ct);
                foreach(bool audio in new[]{false,true})
                {
                    var rep=Cdn.Select(d,audio,args[0]=="timeline"?16:64);
                    var urls=Cdn.Urls(rep);
                    if(urls.Count>1) await Cdn.Range(urls.Skip(1).ToList(),0,64,ct,Console.WriteLine);
                    var t=await DashTrack.Open(rep,audio,ct,Console.WriteLine);
                    Console.WriteLine("audio="+audio+" rate="+t.Rate+" channels="+t.Channels+" length="+t.Length);
                    foreach(int i in args[0]=="timeline"?Enumerable.Range(0,Math.Min(t.Count,8)):new[]{0,1,t.Locate(900000000)})
                    {
                        var samples=await t.Fetch(i,ct,Console.WriteLine);
                        if(args[0]=="timeline" && audio && samples.Count>400)
                        {
                            foreach(var group in samples.GroupBy(x=>x.Duration).OrderByDescending(g=>g.Count()).Take(10))
                                Console.WriteLine("duration="+group.Key+" first="+group.First().Pts+" last="+group.Last().Pts+" count="+group.Count());
                            if(samples.Count*1024.0/t.Rate>1.15*(samples.Last().Pts-samples.First().Pts)/10000000.0)throw new Exception("overlapping AAC timeline");
                        }
                        Console.WriteLine(i+" index="+t.Position(i)+" n="+samples.Count+" key="+samples.Peek().Key+" start="+samples.Min(s=>s.Pts)+" end="+samples.Max(s=>s.Pts+s.Duration));
                    }
                }
                return;
            }
            if(args.Length>0 && args[0]=="inspect")
            {
                await api.Device(ct);
                var d=await api.Player(2,62131,64,true,ct);
                foreach(var k in new[]{"video","audio"})
                {
                    var rep=Cdn.Select(d,k=="audio",64);
                    var b=await Cdn.Range(Cdn.Urls(rep),0,10000,ct,Console.WriteLine);
                    foreach(var box in new[]{"mdhd","sidx","tfhd","tfdt","trun","mdat","avcC","esds","mp4a","trex","elst"})
                    {
                        try { var p=Iso.Find(b,box); Console.WriteLine(box+" "+p+" "+Convert.ToHexString(b,p,40)); }
                        catch(System.IO.InvalidDataException) {}
                    }
                    Console.WriteLine(rep["SegmentBase"]);
                }
                var rec=await api.Feed("推荐",1,"",ct);
                Console.WriteLine(rec["item"].Count()+" "+string.Join(",",rec["item"].Take(4).Select(r=>r["goto"]+" "+r["title"])));
                var live=await api.Stream(1906041914,4,ct);
                Console.WriteLine(new Uri((string)live["durl"][0]["url"]).AbsolutePath);
                return;
            }
            foreach(var type in new[]{"video","media_bangumi","live_room","bili_user"})
                await Check(type,async()=>{var a=await api.Search(type,type=="media_bangumi"?"三体":type=="live_room"?"游戏":"Windows",1,ct);
                    return a.Count+" "+(a.First?["title"]??a.First?["uname"]);});
            foreach(var kind in new[]{"推荐","热门","排行","直播"})
                await Check(kind,async()=>{var d=await api.Feed(kind,1,"",ct);var rows=(JArray)(d["list"]??d["item"]??d["recommend_room_list"]);return rows.Count+" "+rows.First(x=>!string.IsNullOrEmpty((string)x["title"]))["title"];});
            await Check("QR",async()=>{
                var q=await api.LoginCode(ct);
                int state=await api.LoginState((string)q["auth_code"],ct);
                if(!((string)q["url"]).StartsWith("https://") || state!=86039)throw new Exception("state "+state);
                return "OK waiting for scan";
            });
            await Check("video",async()=>{
                var d=await api.View("BV1xx411c7mD",ct);
                var a=(long)d["aid"]; var c=(long)d["cid"];
                Console.WriteLine(d["title"]+" "+a+" "+c);
                foreach(bool dash in new[]{true,false})
                {
                    var p=await api.Player(a,c,64,dash,ct);
                    Console.WriteLine("dash="+dash+" "+p["format"]+" "+p.SelectToken("dash.video[0].codecs")+" "+p.SelectToken("durl[0].size"));
                }
                return "OK";
            });
            await Check("live",async()=>{
                var id=(long)(await api.Feed("直播",1,"",ct))["recommend_room_list"][0]["roomid"];
                var room=await api.Resolve(id,ct);id=(long)room["room_id"];
                var s=await api.LiveUrls(id,400,ct);
                Console.WriteLine("room "+id+" "+room["live_status"]+" "+s.First().Host);
                return "servers "+(await api.Servers(id,ct))["host_list"].First["host"];
            });
        }
    }
}
