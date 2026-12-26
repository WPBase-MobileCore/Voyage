using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Voyage
{
    public static class Cdn
    {
        public static HttpClient Client(bool live)
        {
            var h=new HttpClient(new HttpClientHandler { UseCookies=false,AllowAutoRedirect=true });
            h.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",Bili.Agent);
            h.DefaultRequestHeaders.Referrer=new Uri(live?"https://live.bilibili.com/":"https://www.bilibili.com/");
            h.Timeout=TimeSpan.FromSeconds(15);
            return h;
        }
        static readonly HttpClient http=Client(false);
        static readonly Dictionary<string,int> history=new Dictionary<string,int>();
        public static bool Edge(string name) => name.Contains("mcdn") || name.Contains("pcdn") || name.Contains("edge.mountaintoys.cn");
        static int Score(Uri url)
        {
            int score;
            lock(history) history.TryGetValue(url.Host,out score);
            return (Edge(url.Host)?10:0)+score;
        }
        public static IEnumerable<Uri> Order(IEnumerable<string> list) =>
            list.Where(u=>!string.IsNullOrEmpty(u)).Select(u=>new Uri(u.StartsWith("//")?"https:"+u:u))
                .Where(u=>u.Scheme=="https" || u.Scheme=="http").Distinct().OrderBy(Score);
        public static List<Uri> Urls(JToken item)
        {
            var primary=(string)(item["baseUrl"]??item["base_url"]??item["url"]);
            var backups=(item["backupUrl"] as JArray ?? item["backup_url"] as JArray ?? new JArray()).Values<string>();
            return Order(new[]{primary}.Concat(backups)).ToList();
        }
        public static string Codec(JToken rep)
        {
            var name=((string)rep["codecs"]??"").Split('.')[0].ToLowerInvariant();
            switch(name)
            {
                case "avc1":case "avc3":return "AVC";
                case "hev1":case "hvc1":return "HEVC";
                case "av01":return "AV1";
                default:return "";
            }
        }
        public static IEnumerable<JToken> Ladder(JToken data,int q,bool phone,Func<string,bool> candidate)
        {
            var rows=(data.SelectToken("dash.video") as JArray??new JArray())
                .Where(r=>(int?)r["id"]>0 && (int)r["id"]<=q && Codec(r)!="")
                .OrderByDescending(r=>(int)r["id"]).ThenBy(r=>(long?)r["bandwidth"]).ToList();
            var avc=rows.Where(r=>Codec(r)=="AVC");
            // Probe at most one optional format. A failed trial goes straight to AVC.
            var trial=rows.FirstOrDefault(r=>Codec(r)!="AVC" && candidate(Codec(r)) &&
                (!avc.Any() || (!phone && (int)r["id"]>=(int)avc.First()["id"])));
            if(trial!=null)yield return trial;
            foreach(var r in avc)yield return r;
        }
        public static async Task CheckMp4(Uri url,long size,CancellationToken ct,Action<string> log=null)
        {
            // Skip mdat, even when moov is at the end. Never download a whole video to sniff it.
            var one=new[]{url};
            long offset=0;
            for(int i=0;i<20 && (size<=0 || offset<=size-8);i++)
            {
                var h=await Range(one,offset,8,ct,log).ConfigureAwait(false);
                long n=Iso.U32(h,0);
                string type=System.Text.Encoding.ASCII.GetString(h,4,4);
                if(n==1)n=Iso.U64(await Range(one,offset+8,8,ct,log).ConfigureAwait(false),0);
                if(n<8 || (size>0 && n>size-offset))break;
                if(type=="moov" && n<=4194304)
                {
                    var moov=await Range(one,offset,(int)n,ct,log).ConfigureAwait(false);
                    if(Iso.CompatibleMovie(moov))return;
                    break;
                }
                offset=checked(offset+n);
            }
            throw new InvalidDataException("MP4 无法确认 AVC/AAC");
        }
        public static JToken Select(JToken data,bool audio,int q)
        {
            var reps=data["dash"]?[audio?"audio":"video"] as JArray;
            return reps?.Where(r=>((string)r["codecs"]??"").StartsWith(audio?"mp4a":"avc1"))
                .OrderByDescending(r=>audio?0:((int)r["id"]<=q?(int)r["id"]:-((int)r["id"])))
                .ThenByDescending(r=>(long?)r["bandwidth"]).FirstOrDefault();
        }
        public static async Task<byte[]> Range(IList<Uri> urls,long start,int size,CancellationToken ct,Action<string> log=null,HttpClient client=null)
        {
            if(start<0 || start>long.MaxValue-size || size<=0 || size>24*1024*1024) throw new InvalidDataException("媒体分段超出限制");
            string last="无可用地址";
            foreach(var url in urls.OrderBy(Score).ToArray())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using(var stop=CancellationTokenSource.CreateLinkedTokenSource(ct))
                    using(var req=new HttpRequestMessage(HttpMethod.Get,url))
                    {
                        stop.CancelAfter(9500);
                        req.Headers.Range=new RangeHeaderValue(start,start+size-1);
                        using(var res=await (client??http).SendAsync(req,HttpCompletionOption.ResponseHeadersRead,stop.Token).ConfigureAwait(false))
                        {
                            var range=res.Content.Headers.ContentRange;
                            if(res.StatusCode!=HttpStatusCode.PartialContent || range?.Unit!="bytes" || range?.From!=start || range?.To!=start+size-1 || range.Length<=range.To || (res.Content.Headers.ContentLength??size)!=size)
                                throw new IOException("Range "+(int)res.StatusCode);
                            var bytes=new byte[size];
                            using(var stream=await res.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            using(stop.Token.Register(()=>{try{stream.Dispose();}catch(IOException){}catch(ObjectDisposedException){}}))
                            {
                                int pos=0;
                                while(pos<size)
                                {
                                    int n=await stream.ReadAsync(bytes,pos,size-pos,stop.Token).ConfigureAwait(false);
                                    if(n<=0) throw new EndOfStreamException();
                                    pos+=n;
                                }
                            }
                            stop.Token.ThrowIfCancellationRequested();
                            lock(history){if(history.Count>=96)history.Clear();history[url.Host]=-1;}
                            log?.Invoke("range 206 "+start+"+"+size);
                            return bytes;
                        }
                    }
                }
                catch(Exception e)
                {
                    ct.ThrowIfCancellationRequested();
                    lock(history){if(history.Count>=96)history.Clear();history[url.Host]=20;}
                    last=e is OperationCanceledException?"连接超时":"媒体分段请求失败";
                    log?.Invoke("range "+e.GetType().Name+" "+e.HResult);
                }
            }
            throw new Fault(Failure.Media,last);
        }
    }

    public sealed class Unit
    {
        public byte[] Bytes;
        public long Pts,Dts,Duration;
        public bool Key;
    }

    public static class Iso
    {
        public static int U16(byte[] b,int p) => b[p]*256+b[p+1];
        public static int U24(byte[] b,int p) => b[p]*65536+U16(b,p+1);
        public static uint U32(byte[] b,int p) => (uint)(b[p]<<24 | U24(b,p+1));
        public static long U64(byte[] b,int p) => ((long)U32(b,p)<<32)+U32(b,p+4);
        public static int Find(byte[] b,string type,int start=0)
        {
            for(int i=start+4;i<=b.Length-4;i++)
                if(b[i]==type[0] && b[i+1]==type[1] && b[i+2]==type[2] && b[i+3]==type[3]
                    && U32(b,i-4)>=8 && U32(b,i-4)<=b.Length-i+4) return i+4;
            throw new InvalidDataException("缺少 "+type);
        }
        // Read sample entries only inside the movie's sample tables. Brands and file suffixes
        // cannot tell us which video decoder is needed.
        public static bool CompatibleMovie(byte[] bytes)
        {
            bool video=false,audio=false;
            Action<int,int,int> visit=null;
            visit=(p,end,depth)=>{
                if(depth>6)throw new InvalidDataException("MP4 嵌套过深");
                while(p<end)
                {
                    if(end-p<8)throw new InvalidDataException();
                    int n=(int)U32(bytes,p);
                    if(n<8 || n>end-p)throw new InvalidDataException();
                    string name=System.Text.Encoding.ASCII.GetString(bytes,p+4,4);
                    if(name=="moov" || name=="trak" || name=="mdia" || name=="minf" || name=="stbl")
                        visit(p+8,p+n,depth+1);
                    if(name=="stsd")
                    {
                        if(n<24 || U32(bytes,p+12)!=1 || U32(bytes,p+16)!=n-16)throw new InvalidDataException();
                        var type=System.Text.Encoding.ASCII.GetString(bytes,p+20,4);
                        if(type=="avc1" || type=="avc3")
                        {
                            if(n<110 || Find(bytes,"avcC",p+102)>=p+n)throw new InvalidDataException();
                            video=true;
                        }
                        else if(type=="mp4a")
                        {
                            var es=Find(bytes,"esds",p+52);
                            if(es>=p+n)throw new InvalidDataException();
                            // DecoderConfigDescriptor, MPEG-4 Audio object type.
                            for(int j=es+4;j<p+n-2;j++)
                            {
                                if(bytes[j]!=4)continue;
                                int k=j+1;
                                while(k<p+n && (bytes[k++]&128)!=0){}
                                if(k<p+n && bytes[k]==0x40){audio=true;break;}
                            }
                        }
                        else throw new InvalidDataException("不支持的 MP4 轨道");
                    }
                    p+=n;
                }
            };
            try{visit(0,bytes.Length,0);return video && audio;}
            catch(InvalidDataException){return false;}
        }
        public static byte[] AvcConfig(byte[] b,int p,out int prefix)
        {
            prefix=(b[p+4]&3)+1;
            using(var output=new MemoryStream())
            {
                p+=5;
                for(int group=0;group<2;group++)
                {
                    int count=b[p++]&(group==0?31:255);
                    for(int i=0;i<count;i++)
                    {
                        int size=U16(b,p); p+=2;
                        output.Write(new byte[]{0,0,0,1},0,4);
                        output.Write(b,p,size); p+=size;
                    }
                }
                return output.ToArray();
            }
        }
        public static byte[] HevcConfig(byte[] b,int p,out int prefix)
        {
            prefix=(b[p+21]&3)+1;
            int arrays=b[p+22];p+=23;
            using(var output=new MemoryStream())
            {
                for(int i=0;i<arrays;i++)
                {
                    p++;
                    int count=U16(b,p);p+=2;
                    for(int j=0;j<count;j++)
                    {
                        int size=U16(b,p);p+=2;
                        output.Write(new byte[]{0,0,0,1},0,4);
                        output.Write(b,p,size);p+=size;
                    }
                }
                return output.ToArray();
            }
        }
        public static byte[] AnnexB(byte[] b,int p,int length,int prefix,byte[] init)
        {
            if(prefix<1 || prefix>4 || p<0 || length<=0 || length>b.Length-p)throw new InvalidDataException("NAL 范围错误");
            int end=checked(p+length);
            if(prefix==4)
            {
                int extra=init?.Length??0;
                var bytes=new byte[length+extra];
                if(extra!=0)Buffer.BlockCopy(init,0,bytes,0,extra);
                int pos=extra;
                while(p<end)
                {
                    if(end-p<4)throw new InvalidDataException("NAL 长度错误");
                    int n=(int)U32(b,p);p+=4;
                    if(n<=0 || n>end-p)throw new InvalidDataException("NAL 长度错误");
                    bytes[pos+3]=1;Buffer.BlockCopy(b,p,bytes,pos+4,n);
                    p+=n;pos+=4+n;
                }
                return bytes;
            }
            using(var dst=new MemoryStream(length+128))
            {
                if(init!=null) dst.Write(init,0,init.Length);
                while(p<end)
                {
                    if(end-p<prefix)throw new InvalidDataException("NAL 长度错误");
                    int size=0;
                    for(int i=0;i<prefix;i++) size=checked(size*256+b[p++]);
                    if(size<=0 || size>end-p) throw new InvalidDataException("NAL 长度错误");
                    dst.Write(new byte[]{0,0,0,1},0,4);
                    dst.Write(b,p,size); p+=size;
                }
                return dst.ToArray();
            }
        }
    }
}
