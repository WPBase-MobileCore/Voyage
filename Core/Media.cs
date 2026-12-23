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
        public static JToken Select(JToken data,bool audio,int q)
        {
            var reps=data["dash"]?[audio?"audio":"video"] as JArray;
            return reps?.Where(r=>((string)r["codecs"]??"").StartsWith(audio?"mp4a":"avc1"))
                .OrderByDescending(r=>audio?0:((int)r["id"]<=q?(int)r["id"]:-((int)r["id"])))
                .ThenByDescending(r=>(long?)r["bandwidth"]).FirstOrDefault();
        }
        public static async Task<byte[]> Range(IList<Uri> urls,long start,int size,CancellationToken ct,Action<string> log=null)
        {
            if(start<0 || size<=0 || size>24*1024*1024) throw new InvalidDataException("媒体分段超出限制");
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
                        using(var res=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,stop.Token).ConfigureAwait(false))
                        {
                            var range=res.Content.Headers.ContentRange;
                            if(res.StatusCode!=HttpStatusCode.PartialContent || range?.From!=start || range?.To!=start+size-1)
                                throw new IOException("Range "+(int)res.StatusCode);
                            var bytes=new byte[size];
                            using(var stream=await res.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            using(stop.Token.Register(stream.Dispose))
                            {
                                int pos=0;
                                while(pos<size)
                                {
                                    int n=await stream.ReadAsync(bytes,pos,size-pos,stop.Token).ConfigureAwait(false);
                                    if(n<=0) throw new EndOfStreamException();
                                    pos+=n;
                                }
                            }
                            lock(history) history[url.Host]=-1;
                            log?.Invoke(url.Host+" 206 "+start+"+"+size);
                            return bytes;
                        }
                    }
                }
                catch(Exception e)
                {
                    ct.ThrowIfCancellationRequested();
                    lock(history) history[url.Host]=20;
                    last=url.Host+" "+(e is OperationCanceledException?"连接超时":e.Message);
                    log?.Invoke(last);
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
            int end=checked(p+length);
            using(var dst=new MemoryStream(length+128))
            {
                if(init!=null) dst.Write(init,0,init.Length);
                while(p<end)
                {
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
