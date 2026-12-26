using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Newtonsoft.Json.Linq;
using Windows.UI;
using Windows.UI.Xaml;

namespace Voyage
{
    sealed class Cue
    {
        public double At, End;
        public string Text;
        public int Mode=1,Size=25,Color=0xFFFFFF;
    }

    // Drawing runs on the control's own thread, so page work cannot make the text stutter. Everything
    // shared with the page is guarded by one lock.
    sealed class Barrage
    {
        sealed class Image
        {
            public CanvasRenderTarget Picture;
            public string Key;
            public int Users;
            public long Bytes;
        }
        sealed class Glyph
        {
            public Image Image;
            public float Width;
            public double Born,End,Speed;
            public int Lane;
        }
        sealed class Arrival { public Cue Cue; public double At; }
        readonly object gate=new object();
        readonly CanvasAnimatedControl canvas;
        readonly List<Glyph> active=new List<Glyph>();
        readonly Queue<Arrival> incoming=new Queue<Arrival>();
        List<Cue> cues=new List<Cue>();
        int cursor=-1;
        // Movement uses elapsed real time only. The player's position is coarse and unusable for live
        // streams, so it merely decides which cues are due.
        double motion,position,rate=1;
        bool playing,hidden,enabled=true,live;
        internal sealed class Options
        {
            public float Size=19,Outline=1;
            public int Rows=6,Gap=20,Seconds=4,Area=100,Rim;
            public double Speed=105;
            public string Family;
            public bool Bold,Auto,Roll=true,Reverse=true,Top=true,Bottom=true,Color=true,Protect=true;
            public string[] Block=new string[0];
            public bool Show(Cue c)
            {
                if(c.Mode<1 || c.Mode>6 || (!Color && c.Color!=0xffffff))return false;
                return c.Mode==4?Bottom:c.Mode==5?Top:c.Mode==6?Reverse:Roll;
            }
        }
        Options options=new Options();
        float scale=1;
        double captionHeight;
        // Share identical active glyphs only. Texture memory cannot grow with playback time.
        readonly Dictionary<string,Image> images=new Dictionary<string,Image>();
        const long Budget=12*1024*1024;
        long bytes,peak;
        int frames,skipped,recreated;
        volatile bool suspended;
        public string Metrics()
        {
            lock(gate)return "frames="+frames+" targets="+images.Count+" textureBytes="+bytes+
                " peakBytes="+peak+" skipped="+skipped+" resources="+recreated;
        }

#if VOYAGE_TEST
        internal void VerifyOptions()
        {
            lock(gate)
            {
                if(!options.Bold || !options.Auto || options.Area!=50 || options.Gap!=35 ||
                    options.Rim!=3 || options.Outline!=1.5f || options.Seconds!=7 ||
                    options.Family==null || Available(180)!=120 || options.Show(new Cue{Mode=4}) ||
                    options.Show(new Cue{Mode=5}) || options.Show(new Cue{Mode=1}) ||
                    options.Show(new Cue{Mode=6,Color=0x123456}) || !options.Show(new Cue{Mode=6}))
                    throw new Exception("barrage style or filtering");
                Drop();
                try
                {
                    using(var device=new CanvasRenderTarget(canvas.Device,1,1,192))
                    {
                        Place(device,new Cue{Mode=6,Text="反向 Aa"},300,6);
                        if(active.Count!=1 || active[0].Speed>=0)throw new Exception("reverse motion");
                        for(int i=0;i<8;i++)Place(device,new Cue{Mode=6,Text="反向 Aa"},300,6);
                        if(active.Count!=3 || images.Count!=1)throw new Exception("rolling area limit");
                    }
                }
                finally {Drop();}
            }
        }
        internal void VerifyOutlines()
        {
            // Exercise the production rasterizer without retaining test images.
            lock(gate)
            {
                Drop();
                try
                {
                    foreach(float dpi in new[]{96f,144f,192f,288f})
                    using(var device=new CanvasRenderTarget(canvas.Device,1,1,dpi))
                    foreach(int color in new[]{0,0xffffff,0xffbb30})
                    {
                        var cue=new Cue{Color=color,Text="V斜角 Ágj 字幕",Size=32};
                        var image=Render(device,cue);
                        if(image==null || Render(device,cue)!=image)throw new Exception("glyph reuse");
                        var pixels=image.Picture.GetPixelColors();
                        int width=(int)image.Picture.SizeInPixels.Width;
                        int light=0,dark=0;
                        for(int i=0;i<pixels.Length;i++)
                        {
                            var p=pixels[i];
                            if(p.A==0)continue;
                            if(i<width || i>=pixels.Length-width || i%width==0 || i%width==width-1)
                                throw new Exception("clipped glyph at "+dpi);
                            if(p.A>200 && p.R>180)light++;
                            if(p.A>200 && p.R<70)dark++;
                        }
                        if(light<10 || dark<10)throw new Exception("missing outline or fill at "+dpi);
                        Drop();
                    }
                }
                finally {Drop();}
            }
        }
#endif
        public Barrage(CanvasAnimatedControl layer)
        {
            canvas=layer;
            canvas.ClearColor=Colors.Transparent;canvas.IsFixedTimeStep=false;canvas.Paused=true;
            canvas.Update+=(s,e)=>{lock(gate)Advance(s,e.Timing.ElapsedTime.TotalSeconds);};
            canvas.Draw+=(s,e)=>{lock(gate)Draw(e.DrawingSession,(float)s.Size.Width);};
            // Pictures belong to the graphics device and are lost together with it.
            canvas.CreateResources+=(s,e)=>{lock(gate){recreated++;Drop();}};
            canvas.SizeChanged+=(s,e)=>Clear();
            Application.Current.Suspending+=(s,e)=>{suspended=true;Clear();};
            Application.Current.Resuming+=(s,e)=>{suspended=false;Clear();};
            Windows.System.MemoryManager.AppMemoryUsageIncreased+=(s,e)=>{
                var level=Windows.System.MemoryManager.AppMemoryUsageLevel;
                if(level==Windows.System.AppMemoryUsageLevel.High || level==Windows.System.AppMemoryUsageLevel.OverLimit)
                    lock(gate)Empty();
            };
        }
        public bool Enabled
        {
            get {return enabled;}
            set {lock(gate){enabled=value;Empty();}Refresh();}
        }
        public float Scale
        {
            get {return scale;}
            set {if(scale==value)return;lock(gate){scale=value;Empty();}Refresh();}
        }
        public bool Hidden
        {
            set
            {
                lock(gate)
                {
                    if(hidden==value)return;
                    hidden=value;
                    if(hidden)Empty();
                }
                Refresh();
            }
        }
        public void Style(Options value)
        {
            lock(gate){options=value;Empty();}
            Refresh();
        }
        public void ReserveCaption(double height)
        {
            lock(gate)captionHeight=height;
        }
        double Available(double height)=>Math.Max(0,height-Math.Max(32,options.Protect?captionHeight:0));
        int Lanes(double available)=>Math.Min(16,(int)(available/LaneHeight));
        public void Load(List<Cue> data,bool isLive=false)
        {
            lock(gate){Empty();cues=data;live=isLive;cursor=-1;}
            Refresh();
        }
        public void Clear()
        {
            lock(gate)Empty();
            Refresh();
        }
        public void Receive(Cue cue)
        {
            lock(gate)if(enabled && !hidden && !suspended && incoming.Count<80)incoming.Enqueue(new Arrival{Cue=cue,At=motion});
        }
        // Called regularly with the player's state; between calls the position is carried forward.
        public void Sync(double seconds,double playbackRate,bool isPlaying)
        {
            lock(gate)
            {
                rate=playbackRate;
                double drift=seconds-position;
                // Buffering makes the estimate run ahead a little; only a real jump clears the screen.
                if(!live && Math.Abs(drift)>2)
                {
                    position=seconds;
                    if(cursor>=0){cursor=-1;Drop();}
                }
                else position+=drift*.1;
                if(playing==isPlaying)return;
                playing=isPlaying;
            }
            Refresh();
        }
        void Refresh()
        {
            canvas.Paused=suspended || !playing || hidden || !enabled;
            if(!suspended && canvas.Paused)canvas.Invalidate();
        }
        void Empty(){Drop();incoming.Clear();cursor=-1;}
        void Drop()
        {
            foreach(var image in images.Values)image.Picture.Dispose();
            images.Clear();active.Clear();bytes=0;
        }

        void Advance(ICanvasAnimatedControl sender,double elapsed)
        {
            if(suspended || !enabled || hidden || !playing)return;
            // After the app was suspended the first step covers the whole pause.
            elapsed=Math.Min(elapsed,.25);
            motion+=elapsed;position+=elapsed*rate;
            for(int i=active.Count-1;i>=0;i--)
                if(active[i].End<=motion)
                {
                    var image=active[i].Image;
                    if(--image.Users==0)
                    {
                        images.Remove(image.Key);bytes-=image.Bytes;
                        image.Picture.Dispose();
                    }
                    active.RemoveAt(i);
                }
            float width=(float)sender.Size.Width;
            int lanes=Lanes(Available(sender.Size.Height));
            if(lanes<=0 || width<=0)return;
            while(incoming.Count>0)
            {
                var next=incoming.Peek();
                if(motion-next.At<4 && !Place(sender,next.Cue,width,lanes))break;
                incoming.Dequeue();
            }
            if(live)return;
            if(cursor<0)
            {
                // Reposition after paging or a style change without replaying the backlog.
                int low=0,high=cues.Count;
                while(low<high)
                {
                    int mid=low+(high-low)/2;
                    if(cues[mid].At<position-.25)low=mid+1;else high=mid;
                }
                cursor=low;
            }
            while(cursor<cues.Count && cues[cursor].At<=position)Place(sender,cues[cursor++],width,lanes);
        }
        float LaneHeight=>options.Size*scale*(1.45f+.13f*Math.Max(0,options.Outline-1));
        // Fixed captions use the outer edges. Only scrolling lanes are limited by Area.
        bool Place(ICanvasResourceCreatorWithDpi device,Cue cue,float width,int lanes)
        {
            var text=cue.Text;
            if(!options.Show(cue) || string.IsNullOrWhiteSpace(text) || text.Length>120 ||
                options.Block.Any(w=>text.IndexOf(w,StringComparison.OrdinalIgnoreCase)>=0))return true;
            bool still=cue.Mode==4 || cue.Mode==5;
            int count=still?lanes:Math.Max(1,lanes*options.Area/100);
            if(!options.Auto)count=Math.Min(count,options.Rows);
            double velocity=still?0:cue.Mode==6?-options.Speed:options.Speed;
            for(int n=0;n<count;n++)
            {
                int lane=cue.Mode==4?lanes-1-n:n;
                if(active.Any(g=>g.Lane==lane && (still || g.Speed!=velocity ||
                    (motion-g.Born)*Math.Abs(g.Speed)<g.Width+options.Gap)))continue;
                var item=new Glyph{Lane=lane,Speed=velocity,Born=motion};
                item.Image=Render(device,cue);
                if(item.Image==null){skipped++;return true;}
                item.Image.Users++;
                item.Width=(float)item.Image.Picture.Size.Width;
                item.End=motion+(still?options.Seconds:(width+item.Width)/options.Speed);
                active.Add(item);
                return true;
            }
            return false;
        }
        Image Render(ICanvasResourceCreatorWithDpi device,Cue cue)
        {
            string key=cue.Color+"/"+cue.Size+"/"+cue.Text;
            Image image;
            if(images.TryGetValue(key,out image))return image;
            image=Rasterize(device,cue,Budget-bytes);
            if(image!=null)
            {
                image.Key=key;images.Add(key,image);
                bytes+=image.Bytes;peak=Math.Max(peak,bytes);
            }
            return image;
        }
        public void Preview(CanvasDrawingSession session,float width,float height)
        {
            lock(gate)
            {
                foreach(int color in new[]{0xffffff,0,0xffcf42})
                {
                    var picture=Rasterize(session,new Cue{Text=color==0?"深色":color==0xffffff?"弹幕":"彩色",Color=color},Budget);
                    if(picture==null)continue;
                    using(var image=picture.Picture)
                    {
                        float center=color==0?width/2:color==0xffffff?width/6:width*5/6;
                        session.DrawImage(image,center-(float)image.Size.Width/2,(height-(float)image.Size.Height)/2);
                    }
                }
            }
        }
        CanvasTextFormat TextFormat(float font)
        {
            var result=new CanvasTextFormat{FontSize=font,WordWrapping=CanvasWordWrapping.NoWrap};
            try
            {
                if(options.Family!=null)result.FontFamily=options.Family;
                if(options.Bold)result.FontWeight=Windows.UI.Text.FontWeights.Bold;
                return result;
            }
            catch {result.Dispose();throw;}
        }
        Image Rasterize(ICanvasResourceCreatorWithDpi device,Cue cue,long remaining)
        {
            float font=options.Size*scale*Math.Max(.7f,Math.Min(1.4f,cue.Size/25f));
            CanvasRenderTarget target=null;
            try
            {
                using(var format=TextFormat(font))
                using(var layout=new CanvasTextLayout(device,cue.Text,format,10000,font*2))
                using(var path=CanvasGeometry.CreateText(layout))
                using(var style=new CanvasStrokeStyle{LineJoin=CanvasLineJoin.Round})
                {
                    // Stroke is centered on the contour. Fill the same path over its inner half.
                    float pixels=device.Dpi/96f;
                    float stroke=2*Math.Max(1/pixels,font*.065f*options.Outline);
                    var bounds=options.Outline>0?path.ComputeStrokeBounds(stroke,style):path.ComputeBounds();
                    if(!(bounds.Width>0 && bounds.Height>0))return null;
                    float limit=device.Device.MaximumBitmapSizeInPixels-4;
                    pixels=Math.Min(pixels,limit/(float)Math.Max(bounds.Width,bounds.Height));
                    float left=(float)Math.Floor(bounds.Left*pixels)-1;
                    float top=(float)Math.Floor(bounds.Top*pixels)-1;
                    float w=(float)Math.Ceiling(bounds.Right*pixels)+1-left;
                    float h=(float)Math.Ceiling(bounds.Bottom*pixels)+1-top;
                    long cost=(long)w*(long)h*4;
                    if(cost>remaining)return null;
                    target=new CanvasRenderTarget(device,w/pixels,h/pixels,pixels*96);
                    var fill=Color.FromArgb(255,(byte)(cue.Color>>16),(byte)(cue.Color>>8),(byte)cue.Color);
                    var rim=fill.R*.299+fill.G*.587+fill.B*.114<96?Colors.White:Colors.Black;
                    switch(options.Rim)
                    {
                        case 1:rim=Colors.Black;break;
                        case 2:rim=Colors.White;break;
                        case 3:rim=Color.FromArgb(255,8,32,74);break;
                        case 4:rim=Color.FromArgb(255,59,16,75);break;
                    }
                    using(var draw=target.CreateDrawingSession())
                    {
                        draw.Clear(Colors.Transparent);
                        if(options.Outline>0)draw.DrawGeometry(path,-left/pixels,-top/pixels,rim,stroke,style);
                        draw.FillGeometry(path,-left/pixels,-top/pixels,fill);
                    }
                    var image=new Image{Picture=target,Bytes=cost};
                    target=null;
                    return image;
                }
            }
            catch(Exception e) when(!device.Device.IsDeviceLost(e.HResult))
            {
                if(skipped%100==0)PlaybackLog.Write("glyph",e);
                return null;
            }
            finally { target?.Dispose(); }
        }
        void Draw(CanvasDrawingSession session,float width)
        {
            if(!enabled || hidden)return;
            frames++;
            float pixels=session.Dpi/96f;
            double limit=Available(canvas.Size.Height)+4;
            foreach(var item in active)
            {
                float offset=(float)((motion-item.Born)*item.Speed);
                float x=item.Speed==0?(width-item.Width)/2:item.Speed<0?-item.Width-offset:width-offset;
                float y=4+item.Lane*LaneHeight;
                if(options.Protect && captionHeight>0 && y+item.Image.Picture.Size.Height>limit)continue;
                session.DrawImage(item.Image.Picture,(float)Math.Round(x*pixels)/pixels,(float)Math.Round(y*pixels)/pixels);
            }
        }
    }
    public sealed partial class MainPage
    {
        Barrage barrage;
        List<Cue> captions=new List<Cue>();
        readonly List<string[]> subtitles=new List<string[]>();
        async Task PickSubtitle(int index)
        {
            captions.Clear();Caption.Text="";UpdateCaptionSpace();
            subtitle=index;ShowChoices();
            if(index<0)return;
            var token=media.Token;
            var json=JObject.Parse(await api.Read(subtitles[index][1],token));
            token.ThrowIfCancellationRequested();
            if(subtitle==index)
                captions=json["body"].Select(t=>new Cue{At=(double)t["from"],End=(double)t["to"],Text=(string)t["content"]}).ToList();
        }
        void ToggleDanmaku(object sender,RoutedEventArgs e)
        {
            barrage.Enabled=!barrage.Enabled;
            ShowChoices();
            Toast(barrage.Enabled?"弹幕已开启":"弹幕已关闭");
        }
        async Task Extras(long aid,long cid,CancellationToken ct)
        {
            try
            {
                var raw=await api.Read("https://api.bilibili.com/x/v1/dm/list.so?oid="+cid,ct);
                var data=await Task.Run(()=>{
                    var list=new List<Cue>();
                    foreach(var d in XDocument.Parse(raw).Descendants("d").Take(8000))
                    {
                        var parts=((string)d.Attribute("p")??"").Split(',');
                        double t;
                        if(parts.Length>1 && double.TryParse(parts[0],NumberStyles.Float,CultureInfo.InvariantCulture,out t))
                        {
                            var cue=new Cue{At=t,Text=d.Value};
                            int.TryParse(parts[1],out cue.Mode);
                            if(parts.Length>3){int.TryParse(parts[2],out cue.Size);int.TryParse(parts[3],out cue.Color);}
                            list.Add(cue);
                        }
                    }
                    return list.OrderBy(c=>c.At).ToList();
                },ct);
                ct.ThrowIfCancellationRequested();barrage.Load(data);
            }
            catch(Exception e){if(!ct.IsCancellationRequested)Toast("弹幕加载失败："+e.Message);}
            try
            {
                var info=await api.Subtitles(aid,cid,ct);ct.ThrowIfCancellationRequested();
                foreach(var t in info.SelectToken("subtitle.subtitles") as JArray ?? new JArray())
                {
                    subtitles.Add(new[]{(string)t["lan_doc"],Url((string)t["subtitle_url"])});
                }
                ShowChoices();
            }
            // Most videos have no subtitles, so a failed lookup only leaves the subtitle menu empty.
            catch(Exception){}
        }
    }
}
