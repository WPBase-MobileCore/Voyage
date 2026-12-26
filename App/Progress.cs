using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using Windows.Networking.Connectivity;
using Windows.UI.Xaml;
using Newtonsoft.Json;

namespace Voyage
{
    public sealed partial class MainPage
    {
        readonly Dictionary<long,WatchPoint> points=new Dictionary<long,WatchPoint>();
        readonly DispatcherTimer retryHistory=new DispatcherTimer{Interval=TimeSpan.FromMinutes(2)};
        CancellationTokenSource accountLife;
        Task syncing=Task.CompletedTask;
        string historyPrefix;
        bool advanced,flushAgain;
        long watchedAt;
        int watchedSecond,partNumber;
        string partName,cover;
        void InitProgress()
        {
            LoadProgress();
            retryHistory.Tick+=(s,e)=>{_=SyncHistory();};
            retryHistory.Start();
            NetworkInformation.NetworkStatusChanged+=async s=>{
                try{await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal,()=>{
                    NetworkRestored();
                });}catch(Exception error){PlaybackLog.Write("network-change",error);}
            };
            Window.Current.VisibilityChanged+=(s,e)=>{
                if(!e.Visible){Remember();_=SyncHistory();}
            };
            Application.Current.Suspending+=async(s,e)=>{
                var def=e.SuspendingOperation.GetDeferral();
                try{ResetGesture();Remember();SaveTrace();await Task.WhenAny(SyncHistory(),Task.Delay(2500));}
                catch(Exception error){PlaybackLog.Write("suspend",error);}
                finally{def.Complete();}
            };
            Application.Current.Resuming+=(s,e)=>{progress=DateTime.UtcNow;NetworkRestored();};
        }
        void NetworkRestored()
        {
            if(!Online())return;
            _=SyncHistory();
            if(waitingNetwork && !media.IsCancellationRequested)_=Guard(()=>Restart());
        }
        bool Online()
        {
#if VOYAGE_TEST
            if(simulateOffline)return false;
#endif
            try
            {
                var p=NetworkInformation.GetInternetConnectionProfile();
                return p!=null && p.GetNetworkConnectivityLevel()!=NetworkConnectivityLevel.None;
            }
            catch(Exception error){PlaybackLog.Write("network-profile",error);return false;}
        }
        void LoadProgress()
        {
            accountLife?.Cancel();accountLife?.Dispose();flushAgain=false;
            accountLife=new CancellationTokenSource();
            historyPrefix=WatchPoint.Prefix(api.Account);
            points.Clear();
            foreach(var pair in settings.Where(p=>p.Key.StartsWith(historyPrefix,StringComparison.Ordinal)))
                try
                {
                    var item=JsonConvert.DeserializeObject<WatchPoint>((string)pair.Value);
                    if(item!=null && item.Cid>0 && pair.Key==historyPrefix+item.Cid)points[item.Cid]=item;
                }
                catch(Exception){}
            syncing=Task.CompletedTask;
            _=SyncHistory();
        }
        void StorePoint(WatchPoint item)
        {
            points[item.Cid]=item;
            try
            {
                settings[historyPrefix+item.Cid]=JsonConvert.SerializeObject(item);
                if(points.Count>120)
                {
                    var old=points.Values.OrderBy(x=>x.Pending).ThenBy(x=>x.Updated).First();
                    points.Remove(old.Cid);settings.Remove(historyPrefix+old.Cid);
                }
            }
            catch(Exception){Trace("history local write failed");}
        }
        internal IEnumerable<WatchPoint> LocalHistory=>points.Values.OrderByDescending(p=>p.Updated);
        internal WatchPoint Merge(WatchPoint remote)
        {
            WatchPoint local;points.TryGetValue(remote.Cid,out local);
            var value=WatchPoint.Newer(local,remote);
            if(value==remote)StorePoint(remote);
            return value;
        }
        void Remember(bool finished=false,bool send=true)
        {
#if VOYAGE_TEST
            if(Smoke.Automated && !testHistory)return;
#endif
            if(cid<=0 || live || !advanced || watchedSecond<=0 || watchedAt<=0)return;
            advanced=false;
            var item=new WatchPoint{Aid=aid,Cid=cid,Episode=ep,Seconds=watchedSecond,Updated=watchedAt,
                Page=partNumber,Title=view?.Name,Part=partName,Cover=cover,Duration=(int)Length,
                Pending=api.Account!="",Finished=finished};
            if(points.TryGetValue(cid,out var current) && current.Updated>item.Updated)return;
            // Only the latest part of an archive can be written back to the single cloud row.
            foreach(var prev in points.Values.Where(x=>x.Aid==aid && x.Pending && x.Cid!=cid).ToArray())
            {
                prev.Pending=false;StorePoint(prev);
            }
            StorePoint(item);
            if(send)_=SyncHistory();
        }
        Task SyncHistory()
        {
            if(api.Account=="" || !points.Values.Any(x=>x.Pending))return syncing;
            if(!syncing.IsCompleted){flushAgain=true;return syncing;}
            return syncing=Drain(api,accountLife.Token);
        }
        async Task Drain(Bili client,CancellationToken ct)
        {
            do
            {
                flushAgain=false;
                await Flush(client,ct);
            }while(!ct.IsCancellationRequested && flushAgain);
        }
        async Task Flush(Bili client,CancellationToken ct)
        {
            try
            {
                if(!Online())return;
                foreach(var item in LocalHistory.Where(x=>x.Pending).Take(6).ToArray())
                {
                    try
                    {
                        var remote=await client.Recent(item.Aid,item.Updated,ct);
                        ct.ThrowIfCancellationRequested();
                        if(!points.ContainsKey(item.Cid) || points[item.Cid]!=item || !item.Pending)continue;
                        if(remote!=null && remote.Updated>=item.Updated)
                        {
                            item.Pending=false;StorePoint(item);Merge(remote);continue;
                        }
                        await client.Report(item,ct);
                        ct.ThrowIfCancellationRequested();
                        item.Pending=false;
                    }
                    catch(Exception) when(!ct.IsCancellationRequested)
                    {
                        item.Retries=Math.Min(5,item.Retries+1);Trace("history deferred "+item.Retries);
                    }
                    if(points.ContainsKey(item.Cid) && points[item.Cid]==item)StorePoint(item);
                }
            }
            catch(OperationCanceledException){}
            catch(Exception){Trace("history unavailable");}
        }
    }
}

