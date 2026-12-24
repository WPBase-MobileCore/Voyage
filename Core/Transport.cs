using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Voyage
{
    public enum Failure { Http, Offline, Timeout, Rate, Auth, Verification, Contract, Service, Media }
    public sealed class Fault : Exception
    {
        public readonly Failure Kind;
        public readonly int Code;
        public Fault(Failure kind, string reason, int code = 0) : base(Describe(kind,reason,code))
        { Kind = kind; Code = code; }
        static string Describe(Failure kind,string reason,int code)
        {
            string suffix=code==0?"":"（"+code+"）";
            switch(kind)
            {
                case Failure.Rate:return "请求受到限制，请稍后再试"+suffix;
                case Failure.Offline:return "无法连接服务器，请检查网络"+suffix;
                case Failure.Auth:
                    if(code==-101)return "登录已失效，请重新扫码登录"+suffix;
                    if(code==-111)return "登录校验失败，请重新扫码登录"+suffix;
                    if(code!=0)return "哔哩哔哩拒绝了这次请求"+(string.IsNullOrWhiteSpace(reason)?"":"："+reason)+suffix;
                    break;
                case Failure.Http:return "服务器未能处理请求"+suffix;
            }
            return (string.IsNullOrWhiteSpace(reason)?"请求失败，请稍后再试":reason)+suffix;
        }
        public static Fault From(int n, string message)
        {
            return new Fault(n == 429 || n == -412 || n == -509 || n == -352 || n == 412 ? Failure.Rate :
                n == -101 || n == -111 || n == 401 || n == 403 || n == -401 || n == -403 ? Failure.Auth :
                n >= 400 ? Failure.Http : Failure.Service, message, n);
        }
    }

    public static class Wbi
    {
        static readonly int[] Map = {46,47,18,2,53,8,23,32,15,50,10,31,58,3,45,35,27,43,5,49,33,9,42,19,29,28,14,39,12,38,41,13};
        public static string Sign(string raw, string pair, long timestamp)
        {
            if (pair == null || pair.Length != 64) throw new Fault(Failure.Contract, "WBI 密钥格式异常");
            var key = new string(Map.Select(i => pair[i]).ToArray());
            var parts = new SortedDictionary<string,string>(StringComparer.Ordinal);
            foreach (var field in raw.TrimStart('?').Split('&'))
            {
                var p = field.Split(new[]{'='}, 2);
                if (p.Length != 2) continue;
                string v = Uri.UnescapeDataString(p[1]);
                parts[p[0]] = Uri.EscapeDataString(new string(v.Where(c => "!'()*".IndexOf(c) < 0).ToArray()));
            }
            parts["wts"] = timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var canonical = string.Join("&", parts.Select(k => k.Key + "=" + k.Value));
            return canonical + "&w_rid=" + Hash(canonical + key);
        }
        internal static string Hash(string text)
        {
#if WINDOWS_UWP
            var md5 = Windows.Security.Cryptography.Core.HashAlgorithmProvider.OpenAlgorithm("MD5");
            var bytes = Windows.Security.Cryptography.CryptographicBuffer.CreateFromByteArray(Encoding.UTF8.GetBytes(text));
            var hash = Windows.Security.Cryptography.CryptographicBuffer.EncodeToHexString(md5.HashData(bytes));
#else
            var hash = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(text)));
#endif
            return hash.ToLowerInvariant();
        }
    }

    public sealed partial class Bili : IDisposable
    {
        const string Api = "https://api.bilibili.com", Passport = "https://passport.bilibili.com", Live = "https://api.live.bilibili.com";
        public const string Agent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36";
        readonly HttpClient http;
        readonly SemaphoreSlim slots = new SemaphoreSlim(3);
        readonly Dictionary<string,Tuple<DateTime,JToken>> cache = new Dictionary<string,Tuple<DateTime,JToken>>();
        readonly CookieContainer jar = new CookieContainer();
        readonly object sync = new object();
        public static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        public string Cookie(string name) { lock(sync) return jar.GetCookies(new Uri(Api))[name]?.Value ?? ""; }
        public string Account => Cookie("DedeUserID");
        public string Session
        {
            get { lock(sync) return jar.GetCookieHeader(new Uri(Api)); }
        }

        public Bili(string session = "", HttpMessageHandler handler = null)
        {
            http = new HttpClient(handler ?? new HttpClientHandler { UseCookies=false, AllowAutoRedirect=false,
                AutomaticDecompression=DecompressionMethods.GZip | DecompressionMethods.Deflate });
            http.Timeout = Timeout.InfiniteTimeSpan;
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", Agent);
            http.DefaultRequestHeaders.Referrer = new Uri("https://www.bilibili.com/");
            foreach (var field in session.Split(';'))
            {
                var kv = field.Trim().Split(new[]{'='},2);
                if (kv.Length==2) jar.Add(new Uri(Api),new Cookie(kv[0],kv[1],"/",".bilibili.com"));
            }
        }
        public void Dispose() { http.Dispose(); }
        // Writes without these identifiers are rejected by risk control even when the login itself is valid.
        static readonly string[] DeviceKeys={"buvid3","buvid4","b_nut"};
        public string DeviceSession => string.Join("; ",DeviceKeys.Where(k=>Cookie(k)!="").Select(k=>k+"="+Cookie(k)));
        public void RestoreDevice(string saved)
        {
            foreach(var field in (saved??"").Split(';'))
            {
                var kv=field.Trim().Split(new[]{'='},2);
                if(kv.Length==2 && DeviceKeys.Contains(kv[0]) && Cookie(kv[0])=="")Identify(kv[0],kv[1]);
            }
        }
        void Identify(string name,string value)
        {
            if(!string.IsNullOrEmpty(value))
                lock(sync) jar.Add(new Uri(Api),new Cookie(name,value,"/",".bilibili.com"));
        }
        public static JToken Decode(string json)
        {
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { throw new Fault(Failure.Contract,"服务未返回有效 JSON"); }
            int n;
            if (!int.TryParse((string)root["code"],out n)) throw new Fault(Failure.Contract,"缺少接口状态");
            if (n != 0) throw Fault.From(n, (string)(root["message"] ?? root["msg"]) ?? "接口拒绝请求");
            var data=root["data"] ?? root["result"] ?? root;
            if(data is JObject && !string.IsNullOrEmpty((string)data["v_voucher"]))
                throw new Fault(Failure.Verification,"哔哩哔哩要求安全验证，请登录或稍后重试");
            return data;
        }
        public async Task<string> Read(string url, CancellationToken ct, string form = null, string page = null, bool cookies = true)
        {
            var uri = new Uri(url);
            if(uri.Scheme!="https" || !(uri.Host.EndsWith(".bilibili.com") || uri.Host.EndsWith(".hdslb.com") || uri.Host.EndsWith(".bilivideo.com")))
                throw new Fault(Failure.Contract,"无效的接口域名");
            await slots.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                using(var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                using(var req = new HttpRequestMessage(form == null ? HttpMethod.Get : HttpMethod.Post,uri))
                {
                    timeout.CancelAfter(14000);
                    string cookie;
                    lock(sync) cookie = jar.GetCookieHeader(uri);
                    if(cookies && cookie.Length>0) req.Headers.TryAddWithoutValidation("Cookie",cookie);
                    if(form!=null) req.Content = new StringContent(form,Encoding.UTF8,form.StartsWith("{")?"application/json":"application/x-www-form-urlencoded");
                    if(page!=null)
                    {
                        var from=new Uri(page);
                        req.Headers.Referrer=from;
                        if(form!=null) req.Headers.TryAddWithoutValidation("Origin","https://"+from.Host);
                    }
                    using(var res = await http.SendAsync(req,timeout.Token).ConfigureAwait(false))
                    {
                        if(!res.IsSuccessStatusCode) throw Fault.From((int)res.StatusCode,res.ReasonPhrase);
                        IEnumerable<string> values;
                        if(res.Headers.TryGetValues("Set-Cookie",out values))
                            lock(sync) foreach(string s in values)
                                try { jar.SetCookies(uri,s); } catch(CookieException) { }
                        return await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                    }
                }
            }
            catch(OperationCanceledException) when (!ct.IsCancellationRequested) { throw new Fault(Failure.Timeout,"请求超时"); }
            catch(HttpRequestException e) { throw new Fault(Failure.Offline,e.GetBaseException().Message,e.GetBaseException().HResult); }
            finally { slots.Release(); }
        }

        async Task<string> Keys(CancellationToken ct)
        {
            var nav = JObject.Parse(await Read(Api+"/x/web-interface/nav",ct));
            var img = nav.SelectToken("data.wbi_img");
            if(img==null) throw Fault.From((int?)nav["code"] ?? -1,"无法获取签名信息");
            return string.Concat(new[]{"img_url","sub_url"}.Select(k=>System.IO.Path.GetFileNameWithoutExtension(new Uri((string)img[k]).AbsolutePath)));
        }

        string pair;
        long renew;
        async Task<JToken> Get(string path, CancellationToken ct, bool sign=false, int ttl=0, string page=null)
        {
            ct.ThrowIfCancellationRequested();
            Tuple<DateTime,JToken> value;
            lock(sync) if(ttl>0 && cache.TryGetValue(path,out value) && value.Item1>DateTime.UtcNow) return value.Item2;
            for(int retry=0;;retry++)
            {
                try
                {
                    var url = path.StartsWith("/") ? Api+path : path;
                    if(sign) url=await Signed(url,ct);
                    var result=Decode(await Read(url,ct,null,page));
                    lock(sync) if(ttl>0)
                    {
                        if(cache.Count>=12) cache.Remove(cache.Keys.First());
                        cache[path]=Tuple.Create(DateTime.UtcNow.AddSeconds(ttl),result);
                    }
                    return result;
                }
                catch(Fault e) when(retry<2 && (e.Kind==Failure.Rate || e.Kind==Failure.Timeout || e.Code==502 || e.Code==503 || e.Code==-403))
                {
                    if(e.Code==-403) renew=0;
                    await Task.Delay(1200<<retry,ct);
                }
            }
        }
        async Task<string> Signed(string url,CancellationToken ct)
        {
            if(pair==null || Now>=renew) { pair=await Keys(ct); renew=Now+1800; }
            int mark=url.IndexOf('?');
            return url.Substring(0,mark+1)+Wbi.Sign(url.Substring(mark+1),pair,Now);
        }
        async Task<JToken> Post(string path,string body,CancellationToken ct,string page="https://www.bilibili.com/",bool sign=false)
        {
            var csrf=Cookie("bili_jct");
            if(csrf=="") throw new Fault(Failure.Auth,"请先扫码登录");
            await Device(ct);
            var url=path.StartsWith("/")?Api+path:path;
            if(sign) url=await Signed(url,ct);
            // JSON endpoints take the token from the address instead of the body.
            if(body.StartsWith("{")) url+=(url.Contains("?")?"&":"?")+"csrf="+csrf;
            else body+="&csrf="+csrf+"&csrf_token="+csrf;
            var result=Decode(await Read(url,ct,body,page));
            lock(sync) cache.Clear();
            return result;
        }
    }
}
