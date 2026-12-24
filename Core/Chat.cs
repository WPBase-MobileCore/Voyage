using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Net.WebSockets;
using Newtonsoft.Json.Linq;

namespace Voyage
{
    public static class Packets
    {
        const int Limit=4*1024*1024;
        static int Number(byte[] a,int p) => a[p]<<24 | a[p+1]<<16 | a[p+2]<<8 | a[p+3];
        public static byte[] Encode(int op,string message)
        {
            var body=Encoding.UTF8.GetBytes(message);
            var data=new byte[16+body.Length];
            for(int i=0;i<4;i++) data[i]=(byte)(data.Length>>(24-i*8));
            data[5]=16; data[7]=1; data[11]=(byte)op; data[15]=1;
            Buffer.BlockCopy(body,0,data,16,body.Length);
            return data;
        }
        public static void Parse(byte[] data,Action<int,JObject> emit,int depth=0)
        {
            if(depth>3 || data.Length>Limit) throw new InvalidDataException("弹幕数据超限");
            for(int p=0;p<data.Length;)
            {
                if(data.Length-p<16) throw new InvalidDataException("弹幕包头不完整");
                int len=Number(data,p), head=data[p+4]*256+data[p+5], ver=data[p+6]*256+data[p+7], op=Number(data,p+8);
                if(head<16 || len<head || len>data.Length-p) throw new InvalidDataException("弹幕长度错误");
                if(ver==2 || ver==3)
                {
                    int skip=ver==2?2:0;
                    using(var src=new MemoryStream(data,p+head+skip,len-head-skip,false))
                    using(Stream decoder=ver==2?(Stream)new DeflateStream(src,CompressionMode.Decompress):new BrotliSharpLib.BrotliStream(src,CompressionMode.Decompress))
                    using(var dst=new MemoryStream())
                    {
                        var buf=new byte[8192]; int read;
                        while((read=decoder.Read(buf,0,buf.Length))>0)
                        {
                            if(dst.Length+read>Limit) throw new InvalidDataException("弹幕解压超限");
                            dst.Write(buf,0,read);
                        }
                        Parse(dst.ToArray(),emit,depth+1);
                    }
                }
                else if(op==5 || op==8)
                    emit(op,JObject.Parse(Encoding.UTF8.GetString(data,p+head,len-head).TrimEnd('\0')));
                else if(op==3) emit(op,null);
                p+=len;
            }
        }
    }

    public sealed class Remark
    {
        public string Text;
        public int Mode=1,Size=25,Color=0xFFFFFF;
    }

    public sealed class Chat
    {
        readonly Bili api;
        public Chat(Bili client) { api=client; }
        public event Action<Remark> Message;
        public static Remark Parse(JObject packet)
        {
            var info=packet["info"] as JArray;
            var text=info==null || info.Count<2?null:(string)info[1];
            if(string.IsNullOrEmpty(text))return null;
            var remark=new Remark{Text=text};
            var style=info[0] as JArray;
            if(style!=null && style.Count>3)
            {
                remark.Mode=(int?)style[1]??1;remark.Size=(int?)style[2]??25;remark.Color=(int?)style[3]??0xFFFFFF;
            }
            return remark;
        }
        public event Action<string> State;
        static Task Send(ClientWebSocket socket,int op,string s,CancellationToken ct) =>
            socket.SendAsync(new ArraySegment<byte>(Packets.Encode(op,s)),WebSocketMessageType.Binary,true,ct);
        static async Task Beat(ClientWebSocket socket,CancellationToken ct)
        {
            try
            {
                while(true)
                {
                    await Send(socket,2,"[object Object]",ct);
                    await Task.Delay(30000,ct);
                }
            }
            catch { socket.Abort(); throw; }
        }
        public async Task Run(long room,CancellationToken ct)
        {
            int failures=0,server=0;
            while(!ct.IsCancellationRequested)
            {
                try
                {
                    var buvid=await api.Device(ct);
                    var config=await api.Servers(room,ct);
                    var nodes=(JArray)config["host_list"];
                    if(nodes==null || nodes.Count==0) throw new Fault(Failure.Contract,"无弹幕节点");
                    var node=nodes[server++%nodes.Count];
                    var host=(string)node["host"];
                    if(!host.EndsWith(".bilibili.com",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("无效节点");
                    using(var ws=new ClientWebSocket())
                    using(var stop=CancellationTokenSource.CreateLinkedTokenSource(ct))
                    using(ct.Register(ws.Abort))
                    {
                        ws.Options.SetRequestHeader("Origin","https://live.bilibili.com");
                        ws.Options.SetRequestHeader("User-Agent",Bili.Agent);
                        State?.Invoke("连接 "+host);
                        stop.CancelAfter(12000);
                        await ws.ConnectAsync(new Uri("wss://"+host+":"+node["wss_port"]+"/sub"),stop.Token);
                        long uid; long.TryParse(api.Account,out uid);
                        var auth=new JObject {["uid"]=uid,["roomid"]=room,["protover"]=3,["buvid"]=buvid,["platform"]="web",["type"]=2,["key"]=config["token"]};
                        await Send(ws,7,auth.ToString(Newtonsoft.Json.Formatting.None),stop.Token);
                        Task beat=null;
                        try
                        {
                            byte[] buf=new byte[32768];
                            while(!ct.IsCancellationRequested)
                            {
                                using(var dst=new MemoryStream())
                                {
                                    stop.CancelAfter(beat==null?12000:65000);
                                    WebSocketReceiveResult r;
                                    do
                                    {
                                        r=await ws.ReceiveAsync(new ArraySegment<byte>(buf),stop.Token);
                                        if(r.MessageType==WebSocketMessageType.Close) throw new IOException("连接已关闭");
                                        if(dst.Length+r.Count>4194304) throw new InvalidDataException("消息超限");
                                        dst.Write(buf,0,r.Count);
                                    } while(!r.EndOfMessage);
                                    stop.CancelAfter(Timeout.Infinite);
                                    Packets.Parse(dst.ToArray(),(op,obj)=>{
                                        if(op==8)
                                        {
                                            if((int?)obj["code"]!=0) throw new Fault(Failure.Auth,"弹幕认证失败");
                                            State?.Invoke("弹幕已认证");
                                            if(beat==null) beat=Beat(ws,stop.Token);
                                        }
                                        if(op==3) failures=0;
                                        if(op==5 && ((string)obj["cmd"]??"").StartsWith("DANMU_MSG") && obj["info"] is JArray)
                                        {
                                            var msg=Parse(obj);
                                            if(msg!=null && !ct.IsCancellationRequested) Message?.Invoke(msg);
                                        }
                                    });
                                }
                            }
                        }
                        finally
                        {
                            stop.Cancel(); ws.Abort();
                            if(beat!=null) try { await beat; } catch(Exception) when(stop.IsCancellationRequested) { }
                        }
                    }
                }
                catch(Exception e)
                {
                    if(ct.IsCancellationRequested) break;
                    int delay=1<<Math.Min(5,failures++);
                    State?.Invoke(e.Message+" · "+delay+" 秒后重连");
                    try { await Task.Delay(delay*1000,ct); } catch(OperationCanceledException) { break; }
                }
            }
        }
    }
}
