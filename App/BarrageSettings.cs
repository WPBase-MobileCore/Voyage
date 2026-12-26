using System;
using System.Linq;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Voyage
{
    public sealed partial class MainPage
    {
        CanvasControl sample;
        bool fromPlayer,loadingStyle;
        Slider[] styleSliders;
        CheckBox[] styleChecks;
        string[] styleKeys;
        readonly double[] styleDefaults={90,19,105,6,100,100,20,4,18};

        void InitOverlay()
        {
            barrage=new Barrage(Overlay);
            styleSliders=new[]{Alpha,Font,Velocity,Density,RimSize,RollingArea,RollingGap,StillTime,SubtitleSize};
            styleKeys=new[]{"alpha","size","speed","density","dmOutline","dmArea","dmGap","dmStill","dmCaption"};
            styleChecks=new[]{BarrageBold,AutoDensity,RollOn,ReverseOn,TopOn,BottomOn,ColorOn,ProtectCaption};
            BarrageFont.Items.Add("系统默认");
            var name=settings["dmFamily"] as string;
            if(!string.IsNullOrEmpty(name))BarrageFont.Items.Add(name);
            BarrageFont.SelectedIndex=BarrageFont.Items.Count-1;
            Filter.Text=settings["filter"] as string??"";
            ReadStyle(false);
            for(int i=0;i<styleSliders.Length;i++)
            {
                int index=i;
                styleSliders[i].ValueChanged+=(s,e)=>ApplyStyle(true,index);
            }
            foreach(var check in styleChecks)
            {
                check.Checked+=(s,e)=>ApplyStyle();
                check.Unchecked+=(s,e)=>ApplyStyle();
            }
            Filter.TextChanged+=(s,e)=>ApplyStyle();
            RimColor.SelectionChanged+=(s,e)=>ApplyStyle();
            BarrageFont.SelectionChanged+=(s,e)=>ApplyStyle();
            Caption.SizeChanged+=(s,e)=>UpdateCaptionSpace();
        }

        void UpdateCaptionSpace()
        {
            barrage.ReserveCaption(string.IsNullOrEmpty(Caption.Text)?0:Caption.ActualHeight+Caption.Margin.Bottom+8);
        }

        void ReadStyle(bool reset)
        {
            loadingStyle=true;
            for(int i=0;i<styleSliders.Length;i++)
                styleSliders[i].Value=reset?styleDefaults[i]:Setting(styleKeys[i],styleDefaults[i]);
            foreach(var check in styleChecks)
            {
                bool initial=check!=BarrageBold && check!=AutoDensity;
                check.IsChecked=reset?initial:Setting("dm."+check.Name,initial?1:0)!=0;
            }
            RimColor.SelectedIndex=reset?0:Math.Max(0,Math.Min(RimColor.Items.Count-1,(int)Setting("dmRim",0)));
            if(reset)BarrageFont.SelectedIndex=0;
            loadingStyle=false;
            ApplyStyle(reset);
        }

        void ApplyStyle(bool save=true,int changedSlider=-1)
        {
            if(loadingStyle)return;
            Density.IsEnabled=AutoDensity.IsChecked!=true;
            RimColor.IsEnabled=RimSize.Value>0;
            Overlay.Opacity=Alpha.Value/100;
            Caption.FontSize=SubtitleSize.Value;
            var family=BarrageFont.SelectedIndex>0?BarrageFont.SelectedItem as string:null;
            barrage.Style(new Barrage.Options{
                Size=(float)Font.Value,Speed=Velocity.Value,Rows=(int)Density.Value,Area=(int)RollingArea.Value,
                Gap=(int)RollingGap.Value,Seconds=(int)StillTime.Value,Outline=(float)RimSize.Value/100,
                Rim=RimColor.SelectedIndex,Family=family,Bold=BarrageBold.IsChecked==true,
                Auto=AutoDensity.IsChecked==true,Protect=ProtectCaption.IsChecked==true,
                Roll=RollOn.IsChecked==true,Reverse=ReverseOn.IsChecked==true,
                Top=TopOn.IsChecked==true,Bottom=BottomOn.IsChecked==true,Color=ColorOn.IsChecked==true,
                Block=Filter.Text.Split(',', '，').Select(w=>w.Trim()).Where(w=>w.Length>0).ToArray()
            });
            UpdateCaptionSpace();
            if(sample!=null){sample.Opacity=Overlay.Opacity;sample.Invalidate();}
            if(!save)return;
            try
            {
                if(changedSlider>=0)
                {
                    settings[styleKeys[changedSlider]]=styleSliders[changedSlider].Value;
                    return;
                }
                for(int i=0;i<styleSliders.Length;i++)settings[styleKeys[i]]=styleSliders[i].Value;
                foreach(var check in styleChecks)settings["dm."+check.Name]=check.IsChecked==true?1d:0d;
                settings["dmFamily"]=family??"";
                settings["dmRim"]=(double)RimColor.SelectedIndex;
                settings["filter"]=Filter.Text;
            }
            catch(Exception error)
            {
                PlaybackLog.Write("save-style",error);
                Toast("弹幕样式已生效，未能保存到本机");
            }
        }

        void ResetBarrage(object sender,RoutedEventArgs e)=>ReadStyle(true);
        void OpenBarrage(object sender,RoutedEventArgs e)
        {
            if(sample!=null)return;
            fromPlayer=Prefs.Visibility!=On;
            PrefsHome.Visibility=Off;
            Prefs.Visibility=BarragePrefs.Visibility=On;
            ResetGesture();
            if(BarrageFont.Items.Count<=2)
            {
                try
                {
                    foreach(var name in CanvasTextFormat.GetSystemFontFamilies().Distinct().OrderBy(n=>n))
                        if(name!=(BarrageFont.SelectedItem as string))BarrageFont.Items.Add(name);
                }
                catch(Exception error){PlaybackLog.Write("fonts",error);}
            }
            sample=new CanvasControl();
            sample.Opacity=Alpha.Value/100;
            sample.Draw+=DrawSample;
            SampleHost.Child=sample;
            BarrageScroll.ChangeView(null,0,null,true);
        }
        void DrawSample(CanvasControl sender,CanvasDrawEventArgs args)
        {
            barrage.Preview(args.DrawingSession,(float)sender.ActualWidth,(float)sender.ActualHeight);
        }
        void CloseBarrage()
        {
            sample.Draw-=DrawSample;
            sample.RemoveFromVisualTree();
            SampleHost.Child=null;
            sample=null;
            BarragePrefs.Visibility=Off;
            PrefsHome.Visibility=On;
            if(fromPlayer){Prefs.Visibility=Off;Reveal();}
        }
    }
}
