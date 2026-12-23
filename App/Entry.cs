using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;

namespace Voyage
{
    public enum EntryKind { Row, Comment, Post, Text, Picture, Heading }

    public sealed class Tap : ICommand
    {
        readonly Action run;
        internal Tap(Action action) { run=action; }
        public event EventHandler CanExecuteChanged { add{} remove{} }
        public bool CanExecute(object parameter)=>true;
        public void Execute(object parameter)=>run();
    }

    public sealed class Thumb
    {
        public BitmapImage Source {get;set;}
        public string Rest {get;set;}
        public Visibility ShowRest=>string.IsNullOrEmpty(Rest)?Visibility.Collapsed:Visibility.Visible;
        public ICommand Open {get;set;}
    }

    public sealed class Entry
    {
        internal Func<Task> Open;
        internal string Image,Avatar;
        internal string[] Images=new string[0];
        internal long Id;
        internal EntryKind Kind;
        // True when opening leads to a video, room or article instead of the entry's own text and pictures.
        internal bool Linked;
        public string Title {get;set;}
        public string Detail {get;set;}
        public string Badge {get;set;}
        public string Author {get;set;}
        public ICommand ViewAuthor {get;set;}
        public int Lines {get;set;}
        public double Width {get;set;}
        public double Height => Width*.5625;
        bool Person => Badge=="UP";
        public Visibility ShowImage => Person || string.IsNullOrEmpty(Image)?Visibility.Collapsed:Visibility.Visible;
        public Visibility ShowAvatar => Person?Visibility.Visible:Visibility.Collapsed;
        public Visibility ShowBadge => string.IsNullOrEmpty(Badge)?Visibility.Collapsed:Visibility.Visible;
        public BitmapImage Cover => Load(Image,"@480w_270h_1c.jpg",300);
        public BitmapImage Face => Load(Person?Image:Avatar,"@96w_96h_1c.jpg",96);
        public BitmapImage Picture => Load(Image,"@1080w.jpg",720);
        internal static BitmapImage Full(string address) => Load(address,"@2000w.jpg",0);
        internal Action<int> OpenImage;
        public Thumb[] Thumbs => Images.Take(3).Select((link,i)=>new Thumb{
            Source=Load(link,"@240w_240h_1c.jpg",200),
            Rest=i==2 && Images.Length>3?"+"+(Images.Length-3):"",
            Open=new Tap(()=>OpenImage?.Invoke(i))
        }).ToArray();

        // Screen readers announce list items by this text.
        public override string ToString()=>Title??"";

        const int Kept=64;
        static readonly Dictionary<string,BitmapImage> cache=new Dictionary<string,BitmapImage>();
        static readonly Queue<string> order=new Queue<string>();
        static BitmapImage Load(string address,string size,int width)
        {
            Uri uri;
            if(!Uri.TryCreate(address,UriKind.Absolute,out uri) || uri.Scheme!="https")return null;
            // The image host resizes on request, which keeps phones from downloading full-size originals.
            if(uri.Host.EndsWith(".hdslb.com") && uri.AbsolutePath.StartsWith("/bfs/") && !address.Contains("@") && !address.EndsWith(".gif"))
                uri=new Uri(address.Split('?')[0]+size);
            string key=uri.AbsoluteUri;
            BitmapImage image;
            if(cache.TryGetValue(key,out image))return image;
            while(order.Count>=Kept)cache.Remove(order.Dequeue());
            image=new BitmapImage();
            if(width>0)image.DecodePixelWidth=width;
            image.UriSource=uri;
            cache.Add(key,image);order.Enqueue(key);
            return image;
        }
    }

    public sealed class EntryTemplates : DataTemplateSelector
    {
        public DataTemplate Row {get;set;}
        public DataTemplate Comment {get;set;}
        public DataTemplate Post {get;set;}
        public DataTemplate Text {get;set;}
        public DataTemplate Picture {get;set;}
        public DataTemplate Heading {get;set;}
        protected override DataTemplate SelectTemplateCore(object item)
        {
            switch((item as Entry)?.Kind)
            {
                case EntryKind.Comment:return Comment;
                case EntryKind.Post:return Post;
                case EntryKind.Text:return Text;
                case EntryKind.Picture:return Picture;
                case EntryKind.Heading:return Heading;
                default:return Row;
            }
        }
        protected override DataTemplate SelectTemplateCore(object item,DependencyObject container)=>SelectTemplateCore(item);
    }
}
