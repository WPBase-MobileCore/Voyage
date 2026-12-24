using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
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
        sealed class Glyph
        {
            public CanvasRenderTarget Picture;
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
        int rows=6;
        float size=20,scale=1;
        double speed=110;
        string[] block=new string[0];
        const float Edge=2;

        public Barrage(CanvasAnimatedControl layer)
        {
            canvas=layer;
            canvas.ClearColor=Colors.Transparent;canvas.IsFixedTimeStep=false;canvas.Paused=true;
            canvas.Update+=(s,e)=>{lock(gate)Advance(s,e.Timing.ElapsedTime.TotalSeconds);};
            canvas.Draw+=(s,e)=>{lock(gate)Draw(e.DrawingSession,(float)s.Size.Width);};
            // Pictures belong to the graphics device and are lost together with it.
            canvas.CreateResources+=(s,e)=>{lock(gate)Drop();};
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
        public bool Hidden {set {if(hidden==value)return;hidden=value;Refresh();}}
        public void Style(float fontSize,int lines,double pixelsPerSecond,string[] words)
        {
            lock(gate){size=fontSize;rows=lines;speed=pixelsPerSecond;block=words;Empty();}
            Refresh();
        }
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
            lock(gate)if(enabled && incoming.Count<80)incoming.Enqueue(new Arrival{Cue=cue,At=motion});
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
            canvas.Paused=!playing || hidden || !enabled;
            if(canvas.Paused)canvas.Invalidate();
        }
        void Empty(){Drop();incoming.Clear();}
        void Drop()
        {
            foreach(var item in active)item.Picture.Dispose();
            active.Clear();
        }

        void Advance(ICanvasAnimatedControl sender,double elapsed)
        {
            if(!enabled || hidden || !playing)return;
            // After the app was suspended the first step covers the whole pause.
            elapsed=Math.Min(elapsed,.25);
            motion+=elapsed;position+=elapsed*rate;
            for(int i=active.Count-1;i>=0;i--)
                if(active[i].End<=motion){active[i].Picture.Dispose();active.RemoveAt(i);}
            float width=(float)sender.Size.Width;
            int lanes=Math.Min(rows,(int)((sender.Size.Height-32)/LaneHeight));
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
                cursor=cues.FindIndex(c=>c.At>=position-.25);
                if(cursor<0)cursor=cues.Count;
            }
            while(cursor<cues.Count && cues[cursor].At<=position)Place(sender,cues[cursor++],width,lanes);
        }
        float LaneHeight=>size*scale*1.45f;
        // Returns false only when every lane is still occupied.
        bool Place(ICanvasResourceCreatorWithDpi device,Cue cue,float width,int lanes)
        {
            var text=cue.Text;
            if(string.IsNullOrWhiteSpace(text) || text.Length>120 || cue.Mode>6 || block.Any(w=>text.IndexOf(w,StringComparison.OrdinalIgnoreCase)>=0))return true;
            bool still=cue.Mode==4 || cue.Mode==5;
            for(int n=0;n<lanes;n++)
            {
                int lane=cue.Mode==4?lanes-1-n:n;
                // Moving labels share one velocity. A free right edge guarantees no catch-up.
                if(active.Any(g=>g.Lane==lane && (still || g.Speed==0 || (motion-g.Born)*g.Speed<g.Width+20)))continue;
                var item=new Glyph{Lane=lane,Speed=still?0:speed,Born=motion};
                item.Picture=Render(device,cue);item.Width=(float)item.Picture.Size.Width;
                item.End=motion+(still?4:(width+item.Width)/speed);
                active.Add(item);
                return true;
            }
            return false;
        }
        CanvasRenderTarget Render(ICanvasResourceCreatorWithDpi device,Cue cue)
        {
            float font=size*scale*Math.Max(.7f,Math.Min(1.4f,cue.Size/25f));
            using(var format=new CanvasTextFormat{FontSize=font,WordWrapping=CanvasWordWrapping.NoWrap})
            using(var layout=new CanvasTextLayout(device,cue.Text,format,4000,font*1.6f))
            {
                var picture=new CanvasRenderTarget(device,(float)Math.Ceiling(layout.LayoutBounds.Width)+Edge*2,(float)Math.Ceiling(layout.LayoutBounds.Height)+Edge*2);
                var fill=Color.FromArgb(255,(byte)(cue.Color>>16),(byte)(cue.Color>>8),(byte)cue.Color);
                bool dark=fill.R*.299+fill.G*.587+fill.B*.114<60;
                var rim=dark?Color.FromArgb(200,255,255,255):Color.FromArgb(200,0,0,0);
                using(var draw=picture.CreateDrawingSession())
                {
                    draw.Clear(Colors.Transparent);
                    draw.TextAntialiasing=CanvasTextAntialiasing.Grayscale;
                    foreach(var shift in new[]{-1f,1f})
                    {
                        draw.DrawTextLayout(layout,Edge+shift,Edge,rim);
                        draw.DrawTextLayout(layout,Edge,Edge+shift,rim);
                    }
                    draw.DrawTextLayout(layout,Edge,Edge,fill);
                }
                return picture;
            }
        }
        void Draw(CanvasDrawingSession session,float width)
        {
            if(!enabled)return;
            foreach(var item in active)
            {
                float x=item.Speed==0?(width-item.Width)/2:width-(float)((motion-item.Born)*item.Speed);
                session.DrawImage(item.Picture,x,4+item.Lane*LaneHeight);
            }
        }
    }
    public sealed partial class MainPage
    {
        Barrage barrage;
        List<Cue> captions=new List<Cue>();
        readonly List<string[]> subtitles=new List<string[]>();
        void InitOverlay()
        {
            barrage=new Barrage(Overlay);
            Alpha.Value=Setting("alpha",90);Font.Value=Setting("size",19);
            Velocity.Value=Setting("speed",105);Density.Value=Setting("density",6);
            Filter.Text=(string)settings["filter"]??"";
            Action update=()=>{
                Overlay.Opacity=Alpha.Value/100;
                barrage.Style((float)Font.Value,(int)Density.Value,Velocity.Value,Filter.Text.Split(new[]{',','，'},StringSplitOptions.RemoveEmptyEntries));
                settings["alpha"]=Alpha.Value;settings["size"]=Font.Value;settings["speed"]=Velocity.Value;
                settings["density"]=Density.Value;settings["filter"]=Filter.Text;
            };
            update();
            foreach(var slider in new[]{Alpha,Font,Velocity,Density})slider.ValueChanged+=(s,e)=>update();
            Filter.TextChanged+=(s,e)=>update();
        }
        async Task PickSubtitle(int index)
        {
            captions.Clear();Caption.Text="";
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
