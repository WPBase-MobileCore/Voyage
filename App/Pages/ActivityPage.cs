using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Markup;

namespace Voyage
{
    internal sealed class ActivityPage : FeedPage
    {
        readonly ListView people=new ListView{SelectionMode=ListViewSelectionMode.Single,Visibility=Visibility.Collapsed,Margin=new Thickness(8,0,8,0)};
        long person;
        bool filling;
        internal ActivityPage(MainPage shell):base(shell,"动态",true,grid:false,account:true)
        {
            people.ItemsPanel=(ItemsPanelTemplate)XamlReader.Load("<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><ItemsStackPanel Orientation='Horizontal'/></ItemsPanelTemplate>");
            people.ItemTemplate=(DataTemplate)Application.Current.Resources["UpCard"];
            var item=new Style(typeof(ListViewItem));
            item.Setters.Add(new Setter(MinWidthProperty,0d));
            item.Setters.Add(new Setter(PaddingProperty,new Thickness(0)));
            people.ItemContainerStyle=item;
            ScrollViewer.SetHorizontalScrollMode(people,ScrollMode.Enabled);
            ScrollViewer.SetHorizontalScrollBarVisibility(people,ScrollBarVisibility.Hidden);
            ScrollViewer.SetVerticalScrollMode(people,ScrollMode.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(people,ScrollBarVisibility.Disabled);
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(people,"按 UP 主筛选动态");
            people.SelectionChanged+=Pick;
            Content=null;
            var layout=new Grid();
            layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            layout.RowDefinitions.Add(new RowDefinition());
            layout.Children.Add(people);
            Grid.SetRow(Feed,1);layout.Children.Add(Feed);
            Content=layout;
            _=LoadPeople();
        }
        async Task LoadPeople()
        {
            if(Shell.Api.Account=="")return;
            try
            {
                var data=await Shell.Api.Portal(CancellationToken.None);
                var list=data["up_list"] as JArray??data.SelectToken("up_list.items") as JArray??new JArray();
                var rows=new List<Entry>{new Entry{Title="全部",Badge=""}};
                foreach(var up in list)
                {
                    long id;
                    if(!long.TryParse(MainPage.Field(up,"mid"),out id))continue;
                    rows.Add(new Entry{Title=MainPage.Field(up,"uname"),Avatar=MainPage.Field(up,"face").Replace("http://","https://"),
                        Badge=(bool?)up["has_update"]==true?"新":"",Id=id});
                }
                rows.Add(new Entry{Title="全部关注",Badge="",Id=-1});
                filling=true;
                people.ItemsSource=rows;people.SelectedIndex=0;
                people.Visibility=Visibility.Visible;
            }
            // The feed itself reports connection and login problems; without the list it simply stays unfiltered.
            catch(Exception){}
            finally {filling=false;}
        }
        async void Pick(object sender,SelectionChangedEventArgs e)
        {
            var up=people.SelectedItem as Entry;
            if(filling || up==null)return;
            if(up.Id==-1)
            {
                filling=true;
                people.SelectedItem=e.RemovedItems.FirstOrDefault()??people.Items[0];
                filling=false;
                await Shell.Guard(Shell.Followings);
                return;
            }
            if(up.Id==person)return;
            person=up.Id;
            await Feed.Restart();
        }
        protected override Task<JToken> Request(int page,CancellationToken ct)=>Shell.Api.Dynamics(person,Feed.Offset,ct);
        protected override Entry[] Parse(JToken data)
        {
            var rows=Shell.Posts(data["items"]);
            Feed.Offset=MainPage.Field(data,"offset");
            Feed.More=(bool?)data["has_more"]==true && Feed.Offset!="";
            return rows;
        }
    }
}
