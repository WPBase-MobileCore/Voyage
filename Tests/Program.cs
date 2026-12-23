using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Voyage;
using Newtonsoft.Json.Linq;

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
                await Check("errors",async()=>{
                    try {Bili.Decode("{\"code\":0,\"data\":{\"v_voucher\":\"challenge\"}}");throw new Exception("voucher");}
                    catch(Fault f) when(f.Kind==Failure.Verification){}
                    foreach(int code in new[]{-101,-352,-412,412,429,403})
                    {
                        try {Bili.Decode("{\"code\":"+code+"}");throw new Exception("not reported");}
                        catch(Fault f) when(f.Kind==(code==-101||code==403?Failure.Auth:Failure.Rate))
                        {
                            if(f.Code!=code || !f.Message.Contains(code.ToString()) ||
                               (f.Kind==Failure.Rate && !f.Message.Contains("限制")))throw;
                        }
                    }
                    using var cancel=new CancellationTokenSource();cancel.Cancel();
                    try {await api.View("2",cancel.Token);throw new Exception("cancel");}catch(OperationCanceledException){}
                    return "OK auth/rate/cancel/verification";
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
                await Check("comments",async()=> (await api.Comments(2,0,1,ct))["replies"].Count().ToString());
                await Check("profile",async()=> (string)(await api.Profile(2,ct))["name"]);
                await Check("uploads",async()=> (await api.Uploads(2,1,ct)).SelectToken("list.vlist").Count().ToString());
                await Check("season",async()=> (string)(await api.Season(33802,ct))["title"]);
                await Check("empty",async()=> (await api.Search("video","WPBaseVoyage没有这个精确词组392858682",1,ct)).Count.ToString());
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
                    chat.Message+=m=>{Console.WriteLine("DANMU_MSG length="+m.Length); if(++count>=3) stop.Cancel();};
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
                    System.IO.File.WriteAllText(name+".json",new JObject {["end"]=end,["width"]=rep["width"],["height"]=rep["height"]}.ToString());
                }
                return;
            }
            if(args.Length>0 && args[0]=="dash")
            {
                var d=await api.Player(2,62131,64,true,ct);
                foreach(bool audio in new[]{false,true})
                {
                    var rep=Cdn.Select(d,audio,64);
                    var urls=Cdn.Urls(rep);
                    if(urls.Count>1) await Cdn.Range(urls.Skip(1).ToList(),0,64,ct,Console.WriteLine);
                    var t=await DashTrack.Open(rep,audio,ct,Console.WriteLine);
                    Console.WriteLine("audio="+audio+" rate="+t.Rate+" channels="+t.Channels+" length="+t.Length);
                    foreach(int i in new[]{0,1,t.Locate(900000000)})
                    {
                        var samples=await t.Fetch(i,ct,Console.WriteLine);
                        Console.WriteLine(i+" n="+samples.Count+" key="+samples.Peek().Key+" start="+samples.Min(s=>s.Pts)+" end="+samples.Max(s=>s.Pts+s.Duration));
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
            await Check("QR",async()=>((string)(await api.Qr(ct))["url"]).StartsWith("https://").ToString());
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
