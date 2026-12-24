using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Voyage
{
    // Signing in as a television yields both a web session and an app token. The web coin endpoint
    // answers -401 for many accounts whatever is sent, while the app endpoint only accepts the token.
    public sealed partial class Bili
    {
        const string AppKey="4409e2ce8ffd12b8",AppSecret="59b43e04ad6965f34319062b478f83dd";
        public string AccessToken="";
        public static string AppSign(IDictionary<string,string> fields,long timestamp)
        {
            var all=new SortedDictionary<string,string>(fields,StringComparer.Ordinal){["appkey"]=AppKey,["ts"]=timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture)};
            var text=string.Join("&",all.Select(f=>f.Key+"="+Uri.EscapeDataString(f.Value)));
            return text+"&sign="+Wbi.Hash(text+AppSecret);
        }
        async Task<JToken> App(string url,Dictionary<string,string> fields,CancellationToken ct) =>
            Decode(await Read(url,ct,AppSign(fields,Now),null,false));

        public Task<JToken> LoginCode(CancellationToken ct) =>
            App(Passport+"/x/passport-tv-login/qrcode/auth_code",new Dictionary<string,string>{["local_id"]="0"},ct);
        // 0 signed in, 86039 not scanned, 86090 waiting for confirmation, 86038 expired.
        public async Task<int> LoginState(string code,CancellationToken ct)
        {
            JToken data;
            try {data=await App(Passport+"/x/passport-tv-login/qrcode/poll",new Dictionary<string,string>{["local_id"]="0",["auth_code"]=code},ct);}
            catch(Fault e) when(e.Code==86039 || e.Code==86090 || e.Code==86038) {return e.Code;}
            var token=(string)data["access_token"]??(string)data.SelectToken("token_info.access_token");
            var cookies=data.SelectToken("cookie_info.cookies") as JArray;
            if(string.IsNullOrEmpty(token) || cookies==null)throw new Fault(Failure.Contract,"登录结果不完整");
            foreach(var cookie in cookies)Identify((string)cookie["name"],(string)cookie["value"]);
            AccessToken=token;
            return 0;
        }
        public async Task Coin(long aid,int count,bool like,CancellationToken ct)
        {
            if(AccessToken=="")
            {
                try {await WebCoin(aid,count,like,ct);return;}
                catch(Fault e) when(e.Code==-401 || e.Code==401) {throw new Fault(Failure.Auth,"投币需要新的登录方式，请到「我的与设置」重新扫码登录一次");}
            }
            await App("https://app.bilibili.com/x/v2/view/coin/add",new Dictionary<string,string>{
                ["access_key"]=AccessToken,["aid"]=aid.ToString(),["multiply"]=count.ToString(),["select_like"]=like?"1":"0"},ct);
            lock(sync) cache.Clear();
        }
    }
}
