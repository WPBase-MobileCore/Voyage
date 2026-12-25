using System;
using System.Linq;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Voyage
{
    // One menu entry holding several related channels. A channel is only created once its tab is opened.
    internal sealed class HubPage : Page, IChannel
    {
        readonly MainPage shell;
        readonly Section[] sections;
        readonly Pivot tabs=new Pivot();
        internal HubPage(MainPage host,Section[] content,string first)
        {
            shell=host;sections=content;
            foreach(var section in sections)
                tabs.Items.Add(new PivotItem{Header=section.Title,Margin=new Thickness(0)});
            Content=tabs;
            tabs.SelectedIndex=Math.Max(0,Array.FindIndex(sections,s=>s.Id==first));
            Fill();
            tabs.SelectionChanged+=(s,e)=>{Fill();shell.ArrangeBar();};
        }
        internal bool SelectedOther(string id)=>tabs.SelectedIndex>=0 && sections[tabs.SelectedIndex].Id!=id;
        internal void Select(string id)
        {
            int index=Array.FindIndex(sections,s=>s.Id==id);
            if(index>=0)tabs.SelectedIndex=index;
        }
        void Fill()
        {
            var item=tabs.SelectedIndex<0?null:(PivotItem)tabs.Items[tabs.SelectedIndex];
            if(item!=null && item.Content==null)item.Content=sections[tabs.SelectedIndex].Create(shell);
        }
        public ChannelView View=>((tabs.SelectedItem as PivotItem)?.Content as IChannel)?.View;
        public void Stop()
        {
            foreach(var channel in tabs.Items.Cast<PivotItem>().Select(i=>i.Content).OfType<IChannel>())channel.Stop();
        }
    }
}
