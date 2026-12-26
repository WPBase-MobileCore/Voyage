using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using Newtonsoft.Json.Linq;
using Voyage;

static class Regression
{
    sealed class Fake : HttpMessageHandler
    {
        public int Reads;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Reads++;
            var uri=request.RequestUri;
            if(uri.Host=="api.bilibili.com")
            {
                var uid=request.Headers.GetValues("Cookie").Single().Contains("DedeUserID=7");
                string json=uri.AbsolutePath switch {
                    "/x/web-interface/archive/has/like"=>uid?"1":"0",
                    "/x/web-interface/archive/coins"=>uid?"{multiply:2}":"{}",
                    "/x/relation"=>uid?"{attribute:6}":"{attribute:0}",
                    "/x/v2/fav/video/favoured"=>uid?"{favoured:true}":"{favoured:false}",
                    "/x/v2/history/toview"=>uid?"{count:1,list:[{aid:42}]}":"{count:2,list:[]}",
                    "/x/web-interface/history/cursor"=>uri.Query.Contains("max=")?
                        "{cursor:{max:0},list:[{history:{oid:42,cid:20,page:2,business:'archive'},view_at:90,progress:-1}]}":
                        "{cursor:{max:9,business:'archive',view_at:100},list:[{history:{oid:43,cid:19,business:'archive'},view_at:110,progress:7}]}",
                    _=>throw new Exception(uri.AbsolutePath)};
                return Task.FromResult(new HttpResponseMessage{Content=new StringContent("{code:0,data:"+json+"}")});
            }
            if(uri.Host=="offline.invalid")throw new System.IO.IOException("https://offline.invalid/media?access_token=secret Cookie: private");
            var file=new ByteArrayContent(new byte[uri.Host=="short.invalid"?2:4]);
            file.Headers.ContentRange=new System.Net.Http.Headers.ContentRangeHeaderValue(uri.Host=="wrong.invalid"?3:4,7,12);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PartialContent){Content=file});
        }
    }
    static void Require(bool ok,string reason){if(!ok)throw new Exception(reason);}
    static byte[] Box(string type,params byte[][] parts)
    {
        var data=parts.SelectMany(p=>p).ToArray();
        return BitConverter.GetBytes(IPAddress.HostToNetworkOrder(data.Length+8)).Concat(Encoding.ASCII.GetBytes(type)).Concat(data).ToArray();
    }
    public static async Task Run(CancellationToken ct)
    {
        for(int iteration=0;iteration<100;iteration++)
        {
            var fence=new CallbackFence();
            Require(fence.Enter() && fence.Enter(),"starting and sample leases");
            var drain=fence.Close();
            Require(!drain.IsCompleted && !fence.Enter(),"stop must reject late callbacks");
            fence.Leave();
            Require(!drain.IsCompleted,"must wait for sample deferral");
            await Task.Run(()=>fence.Leave());
            await drain.WaitAsync(TimeSpan.FromSeconds(2),ct);
            Require(fence.Close().IsCompleted && !fence.Enter(),"closed source cannot be reopened");
        }
        Console.WriteLine("PASS callback drain, duplicate close, late sample rejection (100 rounds)");
        var data=JObject.Parse("{dash:{video:[{id:80,codecs:'hev1'},{id:80,codecs:'av01'},{id:32,codecs:'avc1'},{id:80,codecs:'avc1'},{id:120,codecs:'avc1'}]}}");
        string Plan(bool mobile,bool installed)=>string.Join(" ",Cdn.Ladder(data,80,mobile,c=>installed).Select(x=>Cdn.Codec(x)+x["id"]));
        Require(Plan(false,false)=="AVC80 AVC32" && Plan(true,true)=="AVC80 AVC32","mobile/no extension");
        Require(Plan(false,true)=="HEVC80 AVC80 AVC32","failed trial");
        data["dash"]["video"][0]["codecs"]="unknown";
        Require(Plan(false,true)=="AV180 AVC80 AVC32","AV1");
        byte[] Table(byte[] sample)=>Box("trak",Box("mdia",Box("minf",Box("stbl",Box("stsd",new byte[]{0,0,0,0,0,0,0,1},sample)))));
        var audio=Table(Box("mp4a",new byte[28],Box("esds",new byte[]{0,0,0,0,4,1,64})));
        var config=Box("avcC",new byte[8]);
        Require(Iso.CompatibleMovie(Box("moov",Table(Box("avc1",new byte[78],config)),audio)),"AVC movie");
        Require(!Iso.CompatibleMovie(Box("moov",Table(Box("hev1",new byte[78],config)),audio)),"fake AVC");
        Require(!Iso.CompatibleMovie(new byte[]{1,2,3}),"truncated");
        Console.WriteLine("PASS AVC ladder, HEVC and AV1 trial failure, MP4 sample descriptions");
        foreach(int prefix in new[]{0,2,3,4,5})
        {
            try {Iso.AnnexB(new byte[]{0},0,1,prefix,null);throw new Exception("truncated NAL prefix");}
            catch(System.IO.InvalidDataException){}
        }
        Require(Iso.AnnexB(new byte[]{0,2,7,8},0,4,2,null).SequenceEqual(new byte[]{0,0,0,1,7,8}),"NAL conversion");
        var fake=new Fake();
        using var http=new HttpClient(fake);
        var urls=new[]{"offline","wrong","short","valid"}.Select(h=>new Uri("https://"+h+".invalid/")).ToArray();
        var traces=new System.Collections.Generic.List<string>();
        var bytes=await Cdn.Range(urls,4,4,ct,traces.Add,http);
        Require(traces.All(line=>!line.Contains("secret") && !line.Contains("private") && !line.Contains("://")),"credential in trace");
        try {await Cdn.Range(urls,0,24*1024*1024+1,ct,null,http);throw new Exception("oversize");}
        catch(System.IO.InvalidDataException){}
        Require(bytes.Length==4 && fake.Reads==4,"Range failover");
        try{await Cdn.Range(urls,4,4,new CancellationToken(true),null,http);throw new Exception("stale");}catch(OperationCanceledException){}
        Console.WriteLine("PASS offline, incorrect Content-Range, truncated body, backup, cancelled read");
        using var a=new Bili("DedeUserID=7",fake);
        using var b=new Bili("DedeUserID=8",new Fake());
        Require(await a.Liked(42,ct) && !await b.Liked(42,ct) && await a.Coined(42,ct)==2 && await a.Following(9,ct) && !await b.Following(9,ct),"account state");
        Require(await a.Saved(42,ct) && !await b.Saved(42,ct) && await a.Queued(42,ct),"personal state");
        try{await b.Queued(42,ct);throw new Exception("partial later");}catch(Fault){}
        try{await b.Coined(42,ct);throw new Exception("unknown coins");}catch(Fault){}
        var spy=new Spy();
        using var user=new Bili("DedeUserID=7; SESSDATA=test; bili_jct=token",spy);
        await user.Like(42,ct,false);await user.Follow(9,ct,false);await user.Later(42,ct,false);await user.Favorite(42,10,ct,false);
        Require(spy.Writes[0].Body.Contains("like=2&") && spy.Writes[1].Body.Contains("act=2&") && spy.Writes[2].Url.EndsWith("/del") && spy.Writes[3].Body.Contains("del_media_ids=10&"),"undo");
        Console.WriteLine("PASS two users, unknown coin and watch-later states, undo action requests");
        var local=new WatchPoint{Aid=42,Cid=20,Updated=80,Seconds=55};
        var cloud=await a.Recent(42,80,ct);
        Require(cloud.Page==2 && cloud.Finished && WatchPoint.Newer(local,cloud).Resume==0,"cloud completion");
        local.Updated=120;
        Require(WatchPoint.Newer(local,cloud).Resume==55 && WatchPoint.Prefix(a.Account)!=WatchPoint.Prefix(b.Account),"timestamp conflict");
        await user.Report(local,ct);
        var report=spy.Writes.Last();
        Require(report.Cookie.Contains("DedeUserID=7") && report.Body.StartsWith("aid=42&cid=20&progress=55&csrf=token") && report.Url.EndsWith("/x/v2/history/report"),"report");
        using var guest=new Bili("",spy);
        try{await guest.Report(local,ct);throw new Exception("guest report");}catch(Fault){}
        Require(spy.Writes.Count==5,"unexpected write");
        Console.WriteLine("PASS signed-in report, guest suppression, cursor paging, CID and updated time");
    }
}
