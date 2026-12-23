using System;
using System.Linq;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media.Imaging;

namespace Voyage
{
    public sealed class Photo
    {
        public BitmapImage Source {get;set;}
        public double Width {get;set;}
        public double Height {get;set;}
    }

    public sealed partial class MainPage
    {
        string[] photoLinks=new string[0];
        internal void ShowPhotos(string[] links,int index)
        {
            photoLinks=links.Where(l=>l!="").ToArray();
            if(photoLinks.Length==0)return;
            Viewer.Visibility=On;
            FillPhotos(Math.Max(0,Math.Min(photoLinks.Length-1,index)));
        }
        // The picture is sized to the window so that zooming starts from "fits the screen".
        void FillPhotos(int index)
        {
            Photos.ItemsSource=photoLinks.Select(l=>new Photo{Source=Entry.Full(l),Width=ActualWidth,Height=ActualHeight}).ToArray();
            Photos.SelectedIndex=index;
            CountPhotos();
        }
        void ClosePhotos()
        {
            Viewer.Visibility=Off;Photos.ItemsSource=null;photoLinks=new string[0];
        }
        void PhotoChanged(object sender,SelectionChangedEventArgs e)=>CountPhotos();
        void CountPhotos()
        {
            PhotoCount.Text=photoLinks.Length>1 && Photos.SelectedIndex>=0?(Photos.SelectedIndex+1)+" / "+photoLinks.Length:"";
        }
        void PhotoZoom(object sender,DoubleTappedRoutedEventArgs e)
        {
            var viewer=(ScrollViewer)sender;
            if(viewer.ZoomFactor>1.05){viewer.ChangeView(0,0,1);return;}
            const float zoom=2.5f;
            var at=e.GetPosition(viewer);
            viewer.ChangeView(at.X*(zoom-1),at.Y*(zoom-1),zoom);
        }
    }
}
