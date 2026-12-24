using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI.Xaml.Controls;
using Windows.Media.Streaming.Adaptive;
using Windows.Web.Http;

namespace Voyage
{
    static class Smoke
    {
        // Desktop stand-in for a phone: create LocalState\phone.txt, then size the window like one.
        public static readonly bool Phone=System.IO.File.Exists(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path,"phone.txt"));

        static async Task<DashTrack> Local(string name,bool sound)
        {
            var folder=ApplicationData.Current.LocalFolder;
            var data=Newtonsoft.Json.Linq.JObject.Parse(await FileIO.ReadTextAsync(await folder.GetFileAsync(name+".json")));
            var buff=await FileIO.ReadBufferAsync(await folder.GetFileAsync(name+".bin"));
            byte[] bytes;
            Windows.Security.Cryptography.CryptographicBuffer.CopyToByteArray(buff,out bytes);
            var index=new byte[(int)data["end"]];
            Array.Copy(bytes,index,index.Length);
            var track=DashTrack.FromIndex(data,sound,index);
            track.Replay=(pos,n)=>{var segment=new byte[n]; Array.Copy(bytes,(int)pos,segment,0,n); return Task.FromResult(segment);};
            return track;
        }
        public static async Task<bool> Run(MediaElement player)
        {
            var folder=ApplicationData.Current.LocalFolder;
            var file=await folder.TryGetItemAsync("test.txt") as StorageFile;
            if(file==null) return false;
            string test=(await FileIO.ReadTextAsync(file)).Trim();
            await file.DeleteAsync();
            var log=await folder.CreateFileAsync("result.txt",CreationCollisionOption.ReplaceExisting);
            DashSource source=null;
            string fail=null;
            player.MediaFailed+=(s,e)=>fail=e.ErrorMessage;
            try
            {
                await FileIO.AppendTextAsync(log,test+" started\r\n");
                var ct=new CancellationTokenSource(90000).Token;
                var api=new Bili();
                player.IsMuted=true;
                if(test=="search")
                {
                    foreach(var kind in new[]{"video","bili_user","live_room","media_bangumi"})
                    {
                        try
                        {
                            var results=await api.Search(kind,kind=="live_room"?"游戏":kind=="media_bangumi"?"三体":"Windows",1,ct);
                            await FileIO.AppendTextAsync(log,kind+" "+results.Count+"\r\n");
                        }
                        catch(Exception err){await FileIO.AppendTextAsync(log,kind+" "+err.Message+"\r\n");}
                    }
                    return true;
                }
                if(test=="net")
                {
                    foreach(bool use in new[]{false,true})
                    {
                        try
                        {
                            var h=new HttpClient(new Windows.Web.Http.Filters.HttpBaseProtocolFilter{UseProxy=use});
                            var res=await h.GetAsync(new Uri("https://api.bilibili.com/x/web-interface/nav")).AsTask(new CancellationTokenSource(33000).Token);
                            await FileIO.AppendTextAsync(log,DateTime.Now+" "+use+" "+res.StatusCode+"\r\n");
                        }
                        catch(Exception e) {await FileIO.AppendTextAsync(log,DateTime.Now+" "+use+" "+e.Message+" "+e.HResult+"\r\n");}
                    }
                    return true;
                }
                if(test=="post")
                {
                    // A made-up token never reaches an account: accepted requests end in -101, blocked ones in HTTP 403.
                    using(var guest=new Bili("bili_jct=00000000000000000000000000000000"))
                    {
                        var calls=new System.Collections.Generic.Dictionary<string,Func<Task>>{
                            {"coin",()=>guest.Coin(2,1,false,ct)},{"like",()=>guest.Like(2,ct)},{"follow",()=>guest.Follow(2,ct)},
                            {"later",()=>guest.Later(2,ct)},{"say",()=>guest.Say(1,"test",ct)}
                        };
                        foreach(var call in calls)
                        {
                            try{await call.Value();await FileIO.AppendTextAsync(log,call.Key+" accepted\r\n");}
                            catch(Fault e){await FileIO.AppendTextAsync(log,call.Key+" "+e.Kind+" "+e.Code+" "+e.Message+"\r\n");}
                        }
                    }
                    return true;
                }
                if(test=="chat")
                {
                    var id=(long)(await api.Feed("直播",1,"",ct))["recommend_room_list"][0]["roomid"];
                    var c=new Chat(api);
                    int n=0;
                    var stop=new CancellationTokenSource(45000);
                    string state="";
                    c.State+=s=>state=s;
                    c.Message+=s=>{if(++n>=3) stop.Cancel();};
                    await c.Run(id,stop.Token);
                    await FileIO.AppendTextAsync(log,id+" "+state+" DANMU_MSG="+n);
                    return true;
                }
                if(test=="local")
                {
                    source=new DashSource(await Local("picture",false),await Local("sound",true),ct);
                    player.SetMediaStreamSource(source.Source);
                }
                else if(test=="live" || test=="flv")
                {
                    var id=(long)(await api.Feed("直播",1,"",ct))["recommend_room_list"][0]["roomid"];
                    foreach(var url in await api.LiveUrls(id,400,ct))
                    {
                        if((test=="flv")!=url.AbsolutePath.EndsWith(".flv")) continue;
                        await FileIO.AppendTextAsync(log,"room "+id+" "+url.Host+"\r\n");
                        try
                        {
                            if(test=="flv")
                            {
                                var flv=new FlvSource(ct);
                                await flv.Open(url);
                                player.SetMediaStreamSource(flv.Source);
                            }
                            else player.SetMediaStreamSource(await Hls.Open(url,ct));
                            break;
                        }
                        catch(Exception e){await FileIO.AppendTextAsync(log,e.Message+"\r\n");}
                    }
                }
                else
                {
                    var data=await api.Player(2,62131,64,test=="dash",ct);
                    await FileIO.AppendTextAsync(log,"sources\r\n");
                    if(test=="dash")
                    {
                        var v=await DashTrack.Open(Cdn.Select(data,false,64),false,ct);
                        var a=await DashTrack.Open(Cdn.Select(data,true,64),true,ct);
                        source=new DashSource(v,a,ct);
                        player.SetMediaStreamSource(source.Source);
                    }
                    else player.Source=Cdn.Urls(data["durl"][0])[0];
                }
                player.Play();
                for(int i=0;i<22;i++)
                {
                    await Task.Delay(1000);
                    await FileIO.AppendTextAsync(log,player.CurrentState+" "+player.Position.TotalMilliseconds+" "+player.NaturalVideoWidth+"x"+player.NaturalVideoHeight+" "+source?.Times+" "+source?.Error+" "+fail+"\r\n");
                    if(fail!=null) break;
                    if(i==10 && test!="live" && test!="flv") player.Position=TimeSpan.FromSeconds(90);

                }
                player.Stop();
                source?.Dispose();
            }
            catch(Exception ex) { await FileIO.AppendTextAsync(log,ex.ToString()); }
            return true;
        }
    }
}
