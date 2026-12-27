using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Input;
using Windows.Graphics.Display;
using Windows.System;
using Windows.System.Display;
using Windows.System.Profile;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace Voyage
{
    public sealed partial class MainPage
    {
#if VOYAGE_TEST
        bool mobile=>oldSystem || Smoke.Phone || AnalyticsInfo.VersionInfo.DeviceFamily=="Windows.Mobile";
#else
        readonly bool mobile=AnalyticsInfo.VersionInfo.DeviceFamily=="Windows.Mobile";
#endif
        readonly DisplayRequest display=new DisplayRequest();
        readonly DispatcherTimer controlTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3.2)};
        bool full,systemFull,turned,leaving,awake,menuOpen,noted;

        // ---- Arrangement
        void LayoutChanged(object sender,SizeChangedEventArgs e)
        {
            if(barrage==null)return;
            ResetGesture();
            if(mobile && Stage.Visibility==On)FollowOrientation();
            else if(full && systemFull && !ApplicationView.GetForCurrentView().IsFullScreenMode)SetFull(false);
            Layout();
            if(Viewer.Visibility==On)FillPhotos(Math.Max(0,Photos.SelectedIndex));
        }
        // Rotation only drives full screen on handset-sized windows; a phone on a large display behaves like a desktop.
        bool Handset=>mobile && Math.Min(ActualWidth,ActualHeight)<500;
        void FollowOrientation()
        {
            if(!Handset)return;
            bool landscape=ActualWidth>ActualHeight;
            if(!landscape)leaving=false;
            if(landscape && full)turned=true;
            else if(landscape && !leaving && (!Paging || view.Tab==0)){SetFull(true);turned=true;}
            else if(!landscape && full && turned)SetFull(false);
        }
        bool Paging=>view!=null && view.VideoId!=0;
        bool paged,arranging;
        const double PagerHeader=42;
        // Only observe the native Pivot. Never drive its scroll position or page selection.
        ScrollViewer pager;
        bool tracking;
        double originOffset;
        int originTab;
        void FindPager()
        {
            if(pager!=null)return;
            // Walk up from the actual page, skipping all nested list ScrollViewers.
            for(DependencyObject node=DetailPivot.SelectedItem as PivotItem ?? VideoTab;node!=null && node!=DetailPivot;node=VisualTreeHelper.GetParent(node))
            {
                var viewer=node as ScrollViewer;
                if(!(viewer?.Content is Windows.UI.Xaml.Controls.Primitives.PivotPanel))continue;
                pager=viewer;
                pager.DirectManipulationStarted+=PivotPanStarted;
                pager.DirectManipulationCompleted+=PivotPanEnded;
                pager.ViewChanged+=PivotScrolled;
                return;
            }
        }
        void PivotPanStarted(object sender,object args)
        {
            if(!paged || sender!=pager)return;
            tracking=true;
            originTab=DetailPivot.SelectedIndex;
            originOffset=pager.HorizontalOffset;
        }
        void PivotScrolled(object sender,ScrollViewerViewChangedEventArgs args)
        {
            if(!paged || !tracking || sender!=pager)return;
            double width=Body.ActualWidth;
            double delta=originOffset-pager.HorizontalOffset;
            // Native Pivot wraps. Only the side adjacent to the introduction can reveal it.
            double x=originTab==0?delta:originTab==1?delta-width:delta+width;
            PresentStage(x,width>0 && Math.Abs(x)<width,false);
        }
        void PivotPanEnded(object sender,object args)
        {
            if(sender!=pager)return;
            tracking=false;
            RestStage();
        }
        void PresentStage(double x,bool shown,bool interactive)
        {
            StageSlide.X=x;
            Stage.Opacity=shown?1:0;
            Stage.IsHitTestVisible=interactive;
            barrage.Hidden=!shown;
        }
        void RestStage()
        {
            // Pivot may keep adjacent items loaded after a touch pan.
            bool visible=!paged || DetailPivot.SelectedItem==VideoTab;
            PresentStage(0,visible,visible);
        }
        void StopStageSlide()
        {
            if(pager!=null)
            {
                pager.DirectManipulationStarted-=PivotPanStarted;
                pager.DirectManipulationCompleted-=PivotPanEnded;
                pager.ViewChanged-=PivotScrolled;
                pager=null;
            }
            tracking=false;
        }
        static void Place(Panel host,params FrameworkElement[] tools)
        {
            foreach(var tool in tools)
            {
                var from=tool?.Parent as Panel;
                if(from==null || from==host)continue;
                from.Children.Remove(tool);host.Children.Add(tool);
            }
        }
        void Layout()
        {
            if(arranging || barrage==null || Shelf==null)return;
            arranging=true;
            try { ArrangePlayer(); }
            finally {arranging=false;}
        }
        void ArrangePlayer()
        {
            bool watching=Stage.Visibility==On;
            bool wide=watching && !full && !Handset && ActualWidth>=640;
            bool tall=watching && !full && !wide;
            ArrangeShell();
            Header.Visibility=full || tall?Off:On;
            DetailRegion.Visibility=full?Off:On;
            Body.ColumnDefinitions[1].Width=new GridLength(wide?Math.Max(280,Math.Min(480,ActualWidth*.4)):0);
            Grid.SetRowSpan(Stage,full||wide?2:1);
            Grid.SetColumn(DetailRegion,wide?1:0);
            paged=tall && Paging;
            Grid.SetRow(DetailRegion,wide || paged?0:1);
            Grid.SetRowSpan(DetailRegion,wide || paged?2:1);
            Stage.Height=tall?StageHeight():double.NaN;
            Stage.Margin=new Thickness(0,paged?PagerHeader:0,0,0);
            Canvas.SetZIndex(Stage,paged?1:0);
            VideoTap.Height=paged?Stage.Height:0;
            Touch.IsHitTestVisible=!paged;
            PagerHome.Visibility=PagerBack.Visibility=paged?On:Off;
            PagerPlay.Visibility=paged && DetailPivot.SelectedIndex>0?On:Off;
            Body.Clip=new RectangleGeometry { Rect=new Windows.Foundation.Rect(0,0,Math.Max(0,Body.ActualWidth),Math.Max(0,Body.ActualHeight)) };
            if(paged)FindPager();else StopStageSlide();
            if(!tracking)RestStage();
            UpdateGestures();

            float scale=tall && ActualWidth<500?.8f:1;
            barrage.Scale=scale;

            bool roomy=full?ActualWidth>=480:wide && ActualWidth>=860;
            Grid.SetRow(Timeline,roomy?0:1);
            Grid.SetColumn(Timeline,roomy?0:1);
            Grid.SetColumnSpan(Timeline,roomy?4:1);
            WideTools.Visibility=roomy?On:Off;
            Place(roomy?WideTools:TopTools,SpeedButton,QualityButton,VolumeButton);
            SpeedButton.Visibility=LoopButton.Visibility=live?Off:On;
            VolumeButton.Visibility=mobile?Off:On;
            StageHome.Visibility=StageBack.Visibility=full || (tall && !paged)?On:Off;
            StageTitle.Visibility=full?On:Off;
            CenterPlay.Visibility=mobile?On:Off;
        }
        double StageHeight()
        {
            double plain=Math.Min(ActualWidth*.5625,ActualHeight*.5);
            if(Player.NaturalVideoWidth<=0 || Player.NaturalVideoHeight<=Player.NaturalVideoWidth)return plain;
            return Math.Max(plain,Math.Min(ActualWidth*Player.NaturalVideoHeight/Player.NaturalVideoWidth,ActualHeight*.42));
        }

        // ---- Full screen and rotation
        void EnterStage()
        {
            turned=leaving=false;
            if(Handset && ActualWidth>ActualHeight){SetFull(true);turned=true;}
            Reveal();
        }
        void LeaveStage()
        {
            if(full)SetFull(false);
            StopStageSlide();ResetGesture();
            controlTimer.Stop();ShowPointer(true);
            if(mobile)DisplayInformation.AutoRotationPreferences=DisplayOrientations.None;
            turned=leaving=false;
            Note(null);
        }
        void Full(object sender,RoutedEventArgs e)
        {
            if(!full)
            {
                turned=false;
                if(Handset && Player.NaturalVideoWidth>=Player.NaturalVideoHeight)
                    DisplayInformation.AutoRotationPreferences=DisplayOrientations.Landscape|DisplayOrientations.LandscapeFlipped;
                SetFull(true);
                return;
            }
            // Leaving while the phone is still held sideways must turn the page upright instead of re-entering.
            leaving=Handset && ActualWidth>ActualHeight;
            if(Handset)DisplayInformation.AutoRotationPreferences=DisplayOrientations.Portrait;
            SetFull(false);
        }
        void SetFull(bool on)
        {
            var window=ApplicationView.GetForCurrentView();
            ResetGesture();full=on;
            if(on)systemFull=window.IsFullScreenMode || window.TryEnterFullScreenMode();
            else
            {
                if(systemFull && window.IsFullScreenMode)window.ExitFullScreenMode();
                systemFull=turned=false;
            }
            ScreenGlyph.Glyph=on?"\uE73F":"\uE740";
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(Expand,on?"退出全屏":"全屏");
            Reveal();
            Layout();
        }

        // ---- Showing and hiding
        void Reveal()
        {
            StageBar.Visibility=On;
            ShowPointer(true);
            controlTimer.Stop();controlTimer.Start();
        }
        void Conceal()
        {
            controlTimer.Stop();
            if(!Playing || drag || menuOpen || noted)return;
            StageBar.Visibility=Off;
            if(full)ShowPointer(false);
        }
        void ShowPointer(bool visible)
        {
            if(mobile)return;
            var window=Window.Current.CoreWindow;
            if(visible){if(window.PointerCursor==null)window.PointerCursor=new CoreCursor(CoreCursorType.Arrow,0);}
            else window.PointerCursor=null;
        }
        void ShowState()
        {
            var state=Player.CurrentState;
            bool wantsPlay=!paused && (Playing || opening || recovering || state==MediaElementState.Buffering);
            string glyph=ended?"\uE72C":wantsPlay?"\uE769":"\uE768";
            PlayGlyph.Glyph=CenterGlyph.Glyph=PagerGlyph.Glyph=glyph;
            var name=ended?"重新播放":wantsPlay?"暂停":"播放";
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(Play,name);
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(CenterPlay,name);
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(PagerPlay,name);
            bool waiting=!paused && (state==MediaElementState.Buffering || state==MediaElementState.Opening);
            if(!noted)Waiting.IsActive=waiting;
            CenterPlay.Opacity=Waiting.IsActive || noted?0:1;
            CenterPlay.IsHitTestVisible=CenterPlay.Opacity>0;
            if(Playing){controlTimer.Stop();controlTimer.Start();}
            else if(state==MediaElementState.Paused)Reveal();
            KeepAwake();
        }
        void Note(string text,bool working=false)
        {
            noted=text!=null;
            StageNote.Visibility=noted?On:Off;
            StageText.Text=text??"";
            StageRetry.Visibility=noted && !working?On:Off;
            Waiting.IsActive=working;
            ShowState();
        }
        void KeepAwake()
        {
            bool wanted=Playing && Stage.Visibility==On && Setting("keepAwake",1)!=0;
            if(wanted==awake)return;
            try
            {
                if(wanted)display.RequestActive();else display.RequestRelease();
                awake=wanted;
            }
            catch {}
        }

        // ---- Input
        double gestureSeek=-1,gestureVolume=-1,gestureStart;
        bool gesturing;
        bool GesturesAllowed=>full && ActualWidth>ActualHeight && Setting("videoGesture",1)!=0;
        void ResetGesture()
        {
            gesturing=drag=false;
            gestureSeek=gestureVolume=-1;
            GestureHint.Visibility=Off;
        }
        void UpdateGestures()
        {
            if(Touch==null)return;
            bool enabled=GesturesAllowed;
            if(!enabled && gesturing)ResetGesture();
            Touch.IsDoubleTapEnabled=enabled;
            Touch.ManipulationMode=enabled?ManipulationModes.TranslateX|ManipulationModes.TranslateY:ManipulationModes.System;
        }
        void InitControls()
        {
            if(mobile)ApplicationView.GetForCurrentView().SetPreferredMinSize(new Windows.Foundation.Size(320,320));
            controlTimer.Tick+=(s,e)=>Conceal();
            Stage.AddHandler(PointerMovedEvent,new PointerEventHandler((s,e)=>{
                if(e.Pointer.PointerDeviceType==PointerDeviceType.Mouse)Reveal();
            }),true);
            Stage.PointerExited+=(s,e)=>{if(e.Pointer.PointerDeviceType==PointerDeviceType.Mouse)Conceal();};
            StageBar.AddHandler(PointerPressedEvent,new PointerEventHandler((s,e)=>Reveal()),true);
            DetailPivot.PivotItemLoaded+=(s,e)=>{
                if(!paged)return;
                FindPager();
                if(!tracking)RestStage();
            };
            DetailPivot.Unloaded+=(s,e)=>StopStageSlide();
            VideoTap.PointerMoved+=(s,e)=>{if(e.Pointer.PointerDeviceType==PointerDeviceType.Mouse)Reveal();};
            TappedEventHandler tap=(s,e)=>{
                if(e.PointerDeviceType==PointerDeviceType.Mouse)return;
                if(StageBar.Visibility==On && Playing)Conceal();else Reveal();
            };
            Touch.Tapped+=tap;
            VideoTap.Tapped+=tap;
            Touch.DoubleTapped+=(s,e)=>{if(GesturesAllowed)Toggle(null,null);};
            Touch.AddHandler(PointerCanceledEvent,new PointerEventHandler((s,e)=>ResetGesture()),true);
            Touch.AddHandler(PointerCaptureLostEvent,new PointerEventHandler((s,e)=>{
                if(gesturing && e.Pointer.IsInContact)ResetGesture();
            }),true);
            Touch.ManipulationStarted+=(s,e)=>{
                if(!GesturesAllowed || opening || recovering || !clock.IsEnabled)return;
                ResetGesture();gesturing=true;gestureStart=Player.Position.TotalSeconds;
            };
            Touch.ManipulationDelta+=(s,e)=>{
                if(gesturing && GesturesAllowed && Stage.ActualWidth>0 && Stage.ActualHeight>0)
                    Drag(e.Cumulative.Translation.X,e.Cumulative.Translation.Y,-e.Delta.Translation.Y);
            };
            Touch.ManipulationCompleted+=(s,e)=>{
                if(!gesturing)return;
                double target=gestureSeek;
                ResetGesture();
                if(GesturesAllowed && target>=0)SeekTo(target);
            };

            Seek.AddHandler(PointerPressedEvent,new PointerEventHandler((s,e)=>{ResetGesture();drag=true;}),true);
            PointerEventHandler drop=(s,e)=>{if(!drag || gesturing)return;drag=false;SeekTo(Seek.Value);Reveal();};
            Seek.AddHandler(PointerReleasedEvent,drop,true);
            PointerEventHandler cancel=(s,e)=>ResetGesture();
            Seek.AddHandler(PointerCanceledEvent,cancel,true);
            Seek.AddHandler(PointerCaptureLostEvent,new PointerEventHandler((s,e)=>{
                if(e.Pointer.IsInContact)ResetGesture();else drop(s,e);
            }),true);
            Seek.ValueChanged+=(s,e)=>{if(drag)Elapsed.Text=Clock(e.NewValue);};
            Seek.KeyDown+=(s,e)=>{
                if(e.Key==VirtualKey.Left || e.Key==VirtualKey.Right){SeekTo(Player.Position.TotalSeconds+(e.Key==VirtualKey.Left?-5:5));e.Handled=true;}
            };
            KeyDown+=StageKey;
        }
        void Drag(double x,double y,double up)
        {
            if(gestureSeek<0 && gestureVolume<0)
            {
                if(Math.Abs(x)<14 && Math.Abs(y)<14)return;
                if(Math.Abs(x)>=Math.Abs(y))
                {
                    if(live || !Player.CanSeek || Length<=0)return;
                    gestureSeek=gestureStart;drag=true;
                }
                else if(full)gestureVolume=Volume.Value;
                else return;
            }
            GestureHint.Visibility=On;
            if(gestureSeek>=0)
            {
                // A full-width swipe covers at most three minutes, so long videos stay controllable.
                gestureSeek=Math.Max(0,Math.Min(Length-1,gestureStart+x/Stage.ActualWidth*Math.Min(Length,180)));
                Seek.Value=gestureSeek;
                GestureText.Text=Clock(gestureSeek)+" / "+Clock(Length);
                return;
            }
            gestureVolume=Math.Max(0,Math.Min(100,gestureVolume+up/Stage.ActualHeight*120));
            Volume.Value=gestureVolume;
            GestureText.Text="音量 "+(int)gestureVolume+"%";
        }
        void StageKey(object sender,KeyRoutedEventArgs e)
        {
            if(Stage.Visibility!=On || Prefs.Visibility==On || FocusManager.GetFocusedElement() is TextBox)return;
            switch(e.Key)
            {
                case VirtualKey.Space:Toggle(null,null);break;
                case VirtualKey.F:Full(null,null);break;
                case VirtualKey.Escape:if(!full)return;Full(null,null);break;
                case VirtualKey.Left:if(!full)return;SeekTo(Player.Position.TotalSeconds-5);break;
                case VirtualKey.Right:if(!full)return;SeekTo(Player.Position.TotalSeconds+5);break;
                case VirtualKey.Up:if(!full)return;Volume.Value=Math.Min(100,Volume.Value+5);break;
                case VirtualKey.Down:if(!full)return;Volume.Value=Math.Max(0,Volume.Value-5);break;
                default:return;
            }
            Reveal();e.Handled=true;
        }

        // ---- Menus
        void ShowChoices()
        {
            QualityText.Text=actual>=0?(live?liveNames:videoNames)[actual]:"清晰度";
            SpeedText.Text=rate==2?"倍速":rates[rate]+"×";
            SubsText.Text=subtitle<0?"字幕":subtitles[subtitle][0];
            SubsButton.Visibility=subtitles.Count>0?On:Off;
            LoopButton.Opacity=looping?1:.5;
            DanmakuGlyph.Opacity=barrage.Enabled?1:.4;
        }
        IEnumerable<MenuFlyoutItemBase> Choices(IEnumerable<string> names,int selected,Func<int,Task> pick)
        {
            return names.Select((name,i)=>{
                var item=new ToggleMenuFlyoutItem{Text=name,IsChecked=i==selected};
                item.Click+=async(s,e)=>{if(i!=selected)await Guard(()=>pick(i));};
                return (MenuFlyoutItemBase)item;
            }).ToArray();
        }
        IEnumerable<MenuFlyoutItemBase> QualityItems()
        {
            int[] indices=offered.Keys.Where(i=>!failedQuality.Contains(i) || i==actual).OrderBy(i=>i).ToArray();
            if(indices.Length==0)return new[]{new MenuFlyoutItem{Text="正在检测播放源",IsEnabled=false}};
            return Choices(indices.Select(i=>(live?liveNames:videoNames)[i]+" · "+offered[i]+(i==actual?" "+format:"")),
                Array.IndexOf(indices,actual),i=>PickQuality(indices[i]));
        }
        IEnumerable<MenuFlyoutItemBase> SpeedItems()=>Choices(rates.Select(r=>r+"×"),rate,PickSpeed);
        IEnumerable<MenuFlyoutItemBase> SubtitleItems()=>Choices(new[]{"关闭字幕"}.Concat(subtitles.Select(s=>s[0])),subtitle+1,i=>PickSubtitle(i-1));
        void Popup(object anchor,IEnumerable<MenuFlyoutItemBase> items)
        {
            var menu=new MenuFlyout{Placement=Windows.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Top};
            foreach(var item in items)menu.Items.Add(item);
            menuOpen=true;
            menu.Closed+=(s,e)=>{menuOpen=false;Reveal();};
            menu.ShowAt((FrameworkElement)anchor);
        }
        static MenuFlyoutItemBase Nested(string name,IEnumerable<MenuFlyoutItemBase> items)
        {
            var group=new MenuFlyoutSubItem{Text=name};
            foreach(var item in items)group.Items.Add(item);
            return group;
        }
        static MenuFlyoutItemBase Switch(string name,bool on,Action<bool> change)
        {
            var item=new ToggleMenuFlyoutItem{Text=name,IsChecked=on};
            item.Click+=(s,e)=>change(!on);
            return item;
        }
        void ShowQuality(object sender,RoutedEventArgs e)=>Popup(sender,QualityItems());
        void ShowSpeed(object sender,RoutedEventArgs e)=>Popup(sender,SpeedItems());
        void ShowSubtitles(object sender,RoutedEventArgs e)=>Popup(sender,SubtitleItems());
        void SetLoop(bool on)
        {
            looping=on;settings["loopPlayback"]=on?1d:0d;ShowChoices();
        }
        void ToggleLoop(object sender,RoutedEventArgs e)
        {
            SetLoop(!looping);Toast(looping?"循环播放已开启":"循环播放已关闭");
        }
        // Holds what is rarely changed, plus whatever the narrow layout has no room to show.
        void ShowMore(object sender,RoutedEventArgs e)
        {
            var items=new List<MenuFlyoutItemBase>();
            if(!live && WideTools.Visibility==Off)
            {
                if(subtitles.Count>0)items.Add(Nested("字幕  "+(subtitle<0?"关":subtitles[subtitle][0]),SubtitleItems()));
                items.Add(Switch("循环播放",looping,SetLoop));
            }
            var customize=new MenuFlyoutItem{Text="弹幕与字幕设置"};
            customize.Click+=OpenBarrage;
            items.Add(customize);
            items.Add(Switch("播放时保持亮屏",Setting("keepAwake",1)!=0,on=>{settings["keepAwake"]=on?1d:0d;KeepAwake();}));
            items.Add(new MenuFlyoutSeparator());
            var reload=new MenuFlyoutItem{Text="重新加载"};
            reload.Click+=Retry;
            items.Add(reload);
            var diagnostics=new MenuFlyoutItem{Text="复制播放诊断"};
            diagnostics.Click+=(s,args)=>{
                var data=new Windows.ApplicationModel.DataTransfer.DataPackage();
                lock(traceLock)data.SetText(string.Join("\n",events));
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
                Toast("已复制诊断记录");
            };
            items.Add(diagnostics);
            if(Player.NaturalVideoWidth>0)
                items.Add(new MenuFlyoutItem{Text="当前画面 "+Player.NaturalVideoWidth+" × "+Player.NaturalVideoHeight,IsEnabled=false});
            Popup(sender,items);
        }
        async void SendShot(object sender,RoutedEventArgs e)
        {
            if(await SendDanmaku(ShotDraft))ShotFlyout.Hide();
        }
        async void ShotKey(object sender,KeyRoutedEventArgs e)
        {
            if(e.Key!=VirtualKey.Enter)return;
            e.Handled=true;
            if(await SendDanmaku(ShotDraft))ShotFlyout.Hide();
        }
        async void DraftKey(object sender,KeyRoutedEventArgs e)
        {
            if(e.Key!=VirtualKey.Enter)return;
            e.Handled=true;await SendDanmaku(Draft);
        }
        void VolumeOpened(object sender,object e){menuOpen=true;}
        void VolumeClosed(object sender,object e){menuOpen=false;Reveal();}
    }
}

