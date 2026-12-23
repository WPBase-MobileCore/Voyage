using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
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
        public int Mode;
    }

    sealed class Barrage
    {
        sealed class Glyph
        {
            public CanvasTextLayout Layout;
            public float Width;
            public double Born,End,Speed;
            public int Lane;
        }
        readonly CanvasControl canvas;
        readonly List<Glyph> active=new List<Glyph>();
        readonly Stack<Glyph> spare=new Stack<Glyph>();
        readonly Queue<string> incoming=new Queue<string>();
        List<Cue> cues=new List<Cue>();
        int cursor;
        double previous=-1;
        public int Rows=6;
        public float Size=20;
        public double Speed=110,Time;
        public string[] Block=new string[0];
        public bool Live,Enabled=true;
        public Barrage(CanvasControl layer)
        {
            canvas=layer;canvas.Draw+=Draw;
        }
        public void Load(List<Cue> data)
        {
            Clear();cues=data;cursor=0;previous=-1;
        }
        public void Receive(string text)
        {
            if(incoming.Count<60 && Enabled)incoming.Enqueue(text);
        }
        void Recycle(int i)
        {
            var old=active[i];active.RemoveAt(i);
            old.Layout.Dispose();old.Layout=null;spare.Push(old);
        }
        public void Clear()
        {
            for(int i=active.Count-1;i>=0;i--)Recycle(i);
            incoming.Clear();canvas.Invalidate();
        }
        void Place(string text,int mode,float width,int rows)
        {
            if(text==null || text.Length>120 || Block.Any(w=>text.IndexOf(w,StringComparison.OrdinalIgnoreCase)>=0))return;
            for(int n=0;n<rows;n++)
            {
                int lane=mode==4?rows-1-n:n;
                // Moving labels share one velocity. A free right edge guarantees no catch-up.
                if(active.Any(g=>g.Lane==lane && (mode!=1 || g.Speed==0 || (Time-g.Born)*g.Speed<g.Width+20)))continue;
                var item=spare.Count>0?spare.Pop():new Glyph();
                using(var format=new CanvasTextFormat{FontSize=Size,WordWrapping=CanvasWordWrapping.NoWrap})
                    item.Layout=new CanvasTextLayout(canvas,text,format,4000,Size*1.6f);
                item.Width=(float)item.Layout.LayoutBounds.Width;
                item.Lane=lane;item.Speed=mode==1?Speed:0;
                item.Born=Time;item.End=Time+(mode==1?(width+item.Width)/Speed:4);
                active.Add(item);break;
            }
        }
        void Draw(CanvasControl sender,CanvasDrawEventArgs e)
        {
            if(!Enabled)return;
            int rows=Math.Min(Rows,(int)((canvas.ActualHeight-32)/(Size*1.45)));
            float width=(float)canvas.ActualWidth;
            if(rows<=0 || width<=0)return;
            if(Time<previous || Time-previous>1.5 || previous<0)
            {
                for(int j=active.Count-1;j>=0;j--)Recycle(j);
                cursor=cues.FindIndex(c=>c.At>=Time-.25);
                if(cursor<0)cursor=cues.Count;
            }
            previous=Time;
            for(int j=active.Count-1;j>=0;j--)if(active[j].End<=Time)Recycle(j);
            if(Live)
            {
                int budget=Rows;
                while(incoming.Count>0 && budget-->0)Place(incoming.Dequeue(),1,width,rows);
            }
            else while(cursor<cues.Count && cues[cursor].At<=Time)
            {
                var cue=cues[cursor++];Place(cue.Text,cue.Mode,width,rows);
            }
            foreach(var item in active)
            {
                float x=item.Speed==0?(width-item.Width)/2:width-(float)((Time-item.Born)*item.Speed);
                float y=4+item.Lane*Size*1.45f;
                e.DrawingSession.DrawTextLayout(item.Layout,x+1,y+1,Colors.Black);
                e.DrawingSession.DrawTextLayout(item.Layout,x,y,Colors.White);
            }
        }
    }

    public sealed partial class MainPage
    {
        Barrage barrage;
        List<Cue> captions=new List<Cue>();
        readonly List<string> languages=new List<string>();
        void InitOverlay()
        {
            barrage=new Barrage(Overlay);
            Alpha.Value=Setting("alpha",90);Font.Value=Setting("size",19);
            Velocity.Value=Setting("speed",105);Density.Value=Setting("density",6);
            Filter.Text=(string)settings["filter"]??"";
            Action update=()=>{
                Overlay.Opacity=Alpha.Value/100;
                barrage.Size=(float)Font.Value;barrage.Rows=(int)Density.Value;barrage.Speed=Velocity.Value;
                barrage.Block=Filter.Text.Split(new[]{',','，'},StringSplitOptions.RemoveEmptyEntries);
                settings["alpha"]=Alpha.Value;settings["size"]=Font.Value;settings["speed"]=Velocity.Value;
                settings["density"]=Density.Value;settings["filter"]=Filter.Text;
                barrage.Clear();
            };
            update();
            foreach(var slider in new[]{Alpha,Font,Velocity,Density})slider.ValueChanged+=(s,e)=>update();
            Filter.TextChanged+=(s,e)=>update();
            Subs.SelectionChanged+=async(s,e)=>{
                captions.Clear();Caption.Text="";
                if(Subs.SelectedIndex<=0)return;
                int i=Subs.SelectedIndex-1;
                var token=media.Token;
                await Guard(async()=>{
                    var json=JObject.Parse(await api.Read(languages[i],token));
                    token.ThrowIfCancellationRequested();
                    if(Subs.SelectedIndex==i+1)
                        captions=json["body"].Select(t=>new Cue{At=(double)t["from"],End=(double)t["to"],Text=(string)t["content"]}).ToList();
                });
            };
        }
        void ToggleDanmaku(object sender,RoutedEventArgs e)
        {
            barrage.Enabled=!barrage.Enabled;barrage.Clear();
            ChatGlyph.Opacity=barrage.Enabled?1:.38;
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(ChatGlyph,barrage.Enabled?"弹幕已开":"弹幕已关");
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
                            list.Add(new Cue{At=t,Mode=parts[1]=="4"?4:parts[1]=="5"?5:1,Text=d.Value});
                    }
                    return list.OrderBy(c=>c.At).ToList();
                },ct);
                ct.ThrowIfCancellationRequested();barrage.Load(data);
            }
            catch(Exception e){if(!ct.IsCancellationRequested)Status.Text="弹幕 · "+e.Message;}
            try
            {
                var info=await api.Subtitles(aid,cid,ct);ct.ThrowIfCancellationRequested();
                foreach(var t in info.SelectToken("subtitle.subtitles") as JArray ?? new JArray())
                {
                    languages.Add(Url((string)t["subtitle_url"]));Subs.Items.Add((string)t["lan_doc"]);
                }
            }
            catch(Exception e){if(!ct.IsCancellationRequested) Status.Text="字幕 · "+e.Message;}
        }
    }
}
