using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using static Voyage.Iso;

namespace Voyage
{
    // SegmentBase on-demand profile. sidx offsets are relative to the end of the box.
    public sealed class DashTrack
    {
        sealed class Part { public long Offset,Start; public int Size; }
        readonly List<Part> parts=new List<Part>();
        readonly List<Uri> urls;
        readonly byte[] config;
        readonly int prefix,scale,defaultDuration,defaultSize,defaultFlags;
        readonly long edit;
        public readonly bool Audio;
        public readonly string Codec;
        public readonly int Width,Height,Rate,Channels;
        public readonly long Length;
        public int Size(int index)=>parts[index].Size;
        public long Position(int index) => parts[index].Start;
        public int Locate(long ticks) => Math.Max(0,parts.FindLastIndex(s=>s.Start<=ticks));
        public int Count => parts.Count;
        public Func<long,int,Task<byte[]>> Replay;
        public static DashTrack FromIndex(JToken rep,bool audio,byte[] bytes) => new DashTrack(rep,audio,bytes,new List<Uri>());
        long Ticks(long units) => (long)Math.Round(units*10000000.0/scale);

        public static async Task<DashTrack> Open(JToken rep,bool audio,CancellationToken ct,Action<string> trace=null)
        {
            if(rep==null) throw new Fault(Failure.Media,"没有兼容的 DASH 轨道");
            var range=(string)(rep.SelectToken("SegmentBase.indexRange")??rep.SelectToken("segment_base.index_range"));
            if(range==null) throw new InvalidDataException("缺少 DASH 索引");
            var urls=Cdn.Urls(rep);
            var head=await Cdn.Range(urls,0,checked(1+int.Parse(range.Split('-')[1])),ct,trace);
            ct.ThrowIfCancellationRequested();
            return new DashTrack(rep,audio,head,urls);
        }
        DashTrack(JToken rep,bool audio,byte[] head,List<Uri> sources)
        {
            urls=sources; Audio=audio;
            int md=Find(head,"mdhd");
            scale=(int)U32(head,md+(head[md]==1?20:12));
            if(scale<=0) throw new InvalidDataException("媒体时基异常");
            int trex=Find(head,"trex");
            defaultDuration=(int)U32(head,trex+12);
            defaultSize=(int)U32(head,trex+16);
            defaultFlags=(int)U32(head,trex+20);
            if(audio)
            {
                int entry=Find(head,"mp4a");
                Rate=U16(head,entry+24); Channels=U16(head,entry+16);
            }
            else
            {
                Width=(int)rep["width"]; Height=(int)rep["height"];
                string name=Cdn.Codec(rep);
                if(name=="")throw new InvalidDataException("未知视频编码");
                Codec=name=="AV1"?"AV01":name=="HEVC"?"HEVC":"H264";
                if(Codec=="AV01")Find(head,"av1C");
                if(Codec=="HEVC")config=HevcConfig(head,Find(head,"hvcC"),out prefix);
                if(Codec=="H264")config=AvcConfig(head,Find(head,"avcC"),out prefix);
            }
            try
            {
                int el=Find(head,"elst"),mv=Find(head,"mvhd");
                long movie=U32(head,mv+(head[mv]==1?20:12));
                bool wide=head[el]==1;
                long empty=0;
                for(int j=0,pos=el+8;j<U32(head,el+4);j++,pos+=wide?20:12)
                {
                    long media=wide?U64(head,pos+8):(int)U32(head,pos+4);
                    if(media<0) empty+=(wide?U64(head,pos):U32(head,pos))*10000000/movie;
                    else {edit=Ticks(media)-empty;break;}
                }
            }
            catch(InvalidDataException) { /* No edit list. */ }
            int p=Find(head,"sidx");
            long timebase=U32(head,p+8);
            bool v1=head[p]==1;
            long time=v1?U64(head,p+12):U32(head,p+12);
            long offset=p-8+U32(head,p-8)+(v1?U64(head,p+20):U32(head,p+16));
            p+=v1?30:22;
            int count=U16(head,p);
            for(int j=0;j<count;j++)
            {
                p+=j==0?2:12;
                int size=(int)U32(head,p);
                if(size<=0 || timebase<=0) throw new InvalidDataException("DASH 索引无效");
                parts.Add(new Part{Offset=offset,Start=time*10000000/timebase,Size=size});
                time+=U32(head,p+4); offset+=size;
            }
            if(count==0) throw new InvalidDataException("空分段");
            Length=time*10000000/timebase;
        }

        static int Next(byte[] b,ref int p) {int val=(int)U32(b,p);p+=4;return val;}
        public async Task<Queue<Unit>> Fetch(int index,CancellationToken ct,Action<string> trace=null)
        {
            ct.ThrowIfCancellationRequested();
            var part=parts[index];
            var b=Replay==null?await Cdn.Range(urls,part.Offset,part.Size,ct,trace).ConfigureAwait(false):await Replay(part.Offset,part.Size);
            ct.ThrowIfCancellationRequested();
            int moof=Find(b,"moof")-8,tf=Find(b,"tfhd"),flags=U24(b,tf+1),p=tf+8;
            if((flags&1)!=0) p+=8;
            if((flags&2)!=0) p+=4;
            int dur=(flags&8)!=0?Next(b,ref p):defaultDuration;
            int size=(flags&16)!=0?Next(b,ref p):defaultSize;
            int mode=(flags&32)!=0?Next(b,ref p):defaultFlags;
            int td=Find(b,"tfdt");
            long dts=b[td]==1?U64(b,td+4):U32(b,td+4);
            int run=Find(b,"trun"),f=U24(b,run+1),count=(int)U32(b,run+4);
            p=run+8;
            int offset=(f&1)!=0?moof+Next(b,ref p):Find(b,"mdat");
            int first=(f&4)!=0?Next(b,ref p):mode;
            if(count<1 || count>5000) throw new InvalidDataException("样本数量异常");
            var result=new Queue<Unit>(count);
            long decodedBytes=0;
            long audioEnd=long.MinValue;
            // Some old uploads contain hundreds of overlapping AAC access units per second.
            // A decoder consumes a whole AAC frame even if trun advertises only 1 ms.
            long frame=Audio && Rate>0?1024L*10000000/Rate:0;
            for(int i=0;i<count;i++)
            {
                ct.ThrowIfCancellationRequested();
                int duration=(f&256)!=0?Next(b,ref p):dur;
                int length=(f&512)!=0?Next(b,ref p):size;
                int tag=(f&1024)!=0?Next(b,ref p):(i==0?first:mode);
                int delta=(f&2048)!=0?Next(b,ref p):0;
                if(length<=0 || offset<0 || length>b.Length-offset) throw new InvalidDataException("样本越界");
                long pts=Math.Max(0,Ticks(dts+delta)-edit);
                long span=Ticks(duration);
                if(Audio && frame>0 && span<frame/4)
                {
                    if(pts<audioEnd-frame/10)
                    {
                        dts+=duration;offset+=length;continue;
                    }
                    span=frame;
                }
                if(Audio)audioEnd=pts+span;
                bool key=Audio || (tag&65536)==0;
                if((decodedBytes+=length+(key && config!=null?config.Length:0))>24*1024*1024)
                    throw new InvalidDataException("DASH 样本超限");
                byte[] data;
                if(Audio || Codec=="AV01") {data=new byte[length];Buffer.BlockCopy(b,offset,data,0,length);}
                else data=AnnexB(b,offset,length,prefix,key?config:null);
                result.Enqueue(new Unit {Bytes=data,Pts=pts,Dts=Ticks(dts)-edit,Duration=span,Key=key});
                dts+=duration;offset+=length;
            }
            return result;
        }
    }
}
