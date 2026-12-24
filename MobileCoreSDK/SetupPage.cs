#if WINDOWS_UWP || NETFX_CORE
using System;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Automation.Peers;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace MegaApp.Sdk.Uwp
{
    /// <summary>Content for a setup step. Read choices in SaveAsync. Loading a step must never grant consent.</summary>
    public sealed class SetupSection
    {
        public StackPanel Panel { get; } = new StackPanel();
        public Func<Task> SaveAsync { get; set; }
        private readonly Action<string> _status;
        internal SetupSection(Action<string> status) { _status = status; }
        public void Report(string message) { _status(message); }

        public TextBlock Text(string text)
        {
            var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 15,
                Margin = new Thickness(0, 0, 0, 12) };
            Panel.Children.Add(label);
            return label;
        }

        public CheckBox Option(string label, bool initial)
        {
            var choice = new CheckBox { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
                IsChecked = initial, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 44 };
            AutomationProperties.SetName(choice, label);
            Panel.Children.Add(choice);
            return choice;
        }

        public Button Action(string label, Func<Task> invoke)
        {
            var button = new Button { Content = label, MinHeight = 40, Margin = new Thickness(0, 4, 0, 8) };
            button.Click += async (s, e) =>
            {
                button.IsEnabled = false;
                try { await invoke(); }
                catch (Exception) { Report("操作未完成，请检查网络或稍后重试。"); }
                finally { button.IsEnabled = true; }
            };
            Panel.Children.Add(button);
            return button;
        }
    }

    /// <summary>Attach to an existing root Grid on normal launch. Protocol activations keep their original host.</summary>
    public sealed class SetupPage : Page
    {
        private readonly Grid _host;
        private readonly string _version;
        private readonly Func<SetupSection, Task> _load;
        private readonly SetupSection _app;
        private SetupSection _account;
        private readonly TextBlock _step = Label(14);
        private readonly TextBlock _title = Label(30);
        private readonly TextBlock _status = Label(14);
        private readonly ScrollViewer _scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        private readonly ContentControl _body = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        private readonly Button _next = Navigation("下一步");
        private readonly Button _back = Navigation("上一步");
        private readonly Button _skip = Navigation("跳过");
        private readonly ProgressBar _progress = new ProgressBar { Maximum = 2, Height = 4 };
        private bool _saving;
        private bool _retryOffered;
        private bool _loading;
        public bool IsOpen { get; private set; }
        public bool IsEditing => _saving || _loading;
        public bool OnAccountStep => _account != null && IsOpen;
        public event EventHandler Closed;
        private int _epoch;

        private static TextBlock Label(double size) =>
            new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap };
        private static Button Navigation(string text) => new Button
        {
            Content = text, MinHeight = 42, MinWidth = 0, Padding = new Thickness(4, 6, 4, 6),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        private static string PackageVersion()
        {
            var v = Package.Current.Id.Version;
            return new Version(v.Major, v.Minor, v.Build, v.Revision).ToString();
        }
        public static SetupPage Show(Grid host, string name, Action<SetupSection> application,
            Func<SetupSection, Task> account, bool manual = false)
        {
            if (host == null || application == null || account == null) throw new ArgumentNullException();
            foreach (var child in host.Children)
                if (child is SetupPage old && old.IsOpen) return old;
            var version = PackageVersion();
            var reason = SetupVersion.Reason(version, ApplicationData.Current.LocalSettings.Values[SetupVersion.LocalKey] as string, manual);
            if (reason == SetupReason.None) return null;
            var page = new SetupPage(host, name, version, reason, application, account);
            Grid.SetRowSpan(page, Math.Max(1, host.RowDefinitions.Count));
            Grid.SetColumnSpan(page, Math.Max(1, host.ColumnDefinitions.Count));
            host.Children.Add(page);
            return page;
        }

        private SetupPage(Grid host, string name, string version, SetupReason reason,
            Action<SetupSection> application, Func<SetupSection, Task> account)
        {
            _host = host;
            _version = version;
            _load = account;
            IsOpen = true;
            var resources = Application.Current.Resources;
            // Resolve in the host visual tree. App-level lookup fixes the color to the
            // process theme even when a Frame has an explicit Dark or Light theme.
            // A constant, compiled-in fragment keeps the SDK usable as a DLL on v1.
            Border surface;
            try
            {
                surface = (Border)Windows.UI.Xaml.Markup.XamlReader.Load(
                    "<Border xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                    "Background=\"{ThemeResource ApplicationPageBackgroundThemeBrush}\" />");
            }
            catch (Exception)
            {
                // A host may remove system resources. Pin the fallback foreground
                // theme and background together, including on pre-ActualTheme builds.
                var theme = ElementTheme.Default;
                for (DependencyObject node = host; node != null && theme == ElementTheme.Default;
                    node = VisualTreeHelper.GetParent(node))
                    if (node is FrameworkElement element) theme = element.RequestedTheme;
                if (theme == ElementTheme.Default)
                    theme = Application.Current.RequestedTheme == ApplicationTheme.Dark ? ElementTheme.Dark : ElementTheme.Light;
                surface = new Border
                {
                    RequestedTheme = theme,
                    Background = new SolidColorBrush(theme == ElementTheme.Dark ? Colors.Black : Colors.White)
                };
            }
            var area = new Grid { MaxWidth = 568, Margin = new Thickness(20, 16, 20, 16) };
            area.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            area.RowDefinitions.Add(new RowDefinition());
            area.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            area.Children.Add(_progress);
            var content = new StackPanel { Margin = new Thickness(0, 18, 4, 0) };
            _step.Opacity = .78;
            content.Children.Add(_step);
            _title.Margin = new Thickness(0, 4, 0, 14);
            _title.FontWeight = Windows.UI.Text.FontWeights.Light;
            content.Children.Add(_title);
            content.Children.Add(_body);
            _status.Margin = new Thickness(0, 4, 0, 8);
            AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
            content.Children.Add(_status);
            _scroll.Content = content;
            Grid.SetRow(_scroll, 1);
            area.Children.Add(_scroll);

            var footer = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            for (int i = 0; i < 3; i++) footer.ColumnDefinitions.Add(new ColumnDefinition());
            _skip.Background = new SolidColorBrush(Colors.Transparent);
            _back.Margin = new Thickness(0, 0, 8, 0);
            resources.TryGetValue("AccentButtonStyle", out var accentStyle);
            var accent = accentStyle as Style;
            if (accent != null) _next.Style = accent;
            Grid.SetColumn(_back, 1);
            Grid.SetColumn(_next, 2);
            footer.Children.Add(_skip);
            footer.Children.Add(_back);
            footer.Children.Add(_next);
            Grid.SetRow(footer, 2);
            area.Children.Add(footer);
            surface.Child = area;
            Content = surface;
            _app = new SetupSection(message => { if (IsOpen && !OnAccountStep) _status.Text = message; });
            _app.Text(reason == SetupReason.Upgrade ? "已更新到 " + version + "。之前的选择已保留，确认后即可继续。" :
                reason == SetupReason.Settings ? "调整本机偏好和账号设置。" : "选择适合你的使用方式。跳过后仍可在设置中重新打开。");
            application(_app);
            _back.Click += (s, e) => HandleBack();
            _skip.Click += (s, e) => Dismiss(true);
            _next.Click += async (s, e) =>
            {
                if (!OnAccountStep) await RefreshAccountAsync();
                else await SaveAsync();
            };
            Tag = name;
            First();
            Loaded += (s, e) => _next.Focus(FocusState.Programmatic);
        }

        private void First()
        {
            _epoch++;
            _account = null;
            _loading = false;
            _next.IsEnabled = true;
            _back.Visibility = Visibility.Collapsed;
            _step.Text = Tag + "   ·   第 1 步，共 2 步";
            _title.Text = "应用设置";
            AutomationProperties.SetName(_progress, _step.Text);
            _progress.Value = 1;
            _body.Content = _app.Panel;
            _status.Text = "";
            _next.Content = "下一步";
            _scroll.ChangeView(null, 0, null);
        }

        public bool HandleBack()
        {
            if (!IsOpen) return false;
            if (!_saving)
            {
                if (OnAccountStep) First();
                else Dismiss(true);
            }
            return true;
        }

        public async Task RefreshAccountAsync()
        {
            if (!IsOpen || _saving) return;
            var epoch = ++_epoch;
            _loading = true;
            _retryOffered = false;
            _step.Text = Tag + "   ·   第 2 步，共 2 步";
            _title.Text = "MobileCore 账号";
            AutomationProperties.SetName(_progress, _step.Text);
            _progress.Value = 2;
            _next.Content = "完成";
            _next.IsEnabled = false;
            _back.Visibility = Visibility.Visible;
            _status.Text = "正在读取账号设置…";
            var section = new SetupSection(message => { if (epoch == _epoch) _status.Text = message; });
            _account = section;
            _body.Content = section.Panel;
            _scroll.ChangeView(null, 0, null);
            try
            {
                await _load(section);
                if (epoch == _epoch && _status.Text == "正在读取账号设置…") _status.Text = "";
            }
            catch (Exception)
            {
                if (epoch != _epoch) return;
                section.Panel.Children.Clear();
                section.SaveAsync = null;
                section.Text("无法读取账号设置。可以先完成本机设置，联网后再试。");
                section.Action("重新加载", RefreshAccountAsync);
                _status.Text = "";
            }
            finally
            {
                if (epoch == _epoch) { _loading = false; _next.IsEnabled = true; }
            }
        }

        private async Task SaveAsync()
        {
            if (_saving || _loading || !OnAccountStep) return;
            _saving = true;
            _status.Text = "正在保存…";
            _next.IsEnabled = _skip.IsEnabled = _back.IsEnabled = _body.IsEnabled = false;
            try
            {
                if (_account.SaveAsync != null) await _account.SaveAsync();
                if (_app.SaveAsync != null) await _app.SaveAsync();
                _saving = false;
                Dismiss(true);
            }
            catch (Exception)
            {
                _saving = false;
                _status.Text = "未能保存全部设置。请检查网络，再次确认账号选项。";
                _next.IsEnabled = _skip.IsEnabled = _back.IsEnabled = _body.IsEnabled = true;
                if (!_retryOffered) _account.Action("重新读取账号设置", RefreshAccountAsync);
                _retryOffered = true;
            }
        }

        /// <summary>Pass false when routing an unrelated activation. The next normal launch resumes setup.</summary>
        public void Dismiss(bool remember)
        {
            if (!IsOpen || _saving) return;
            if (remember)
            {
                try
                {
                    var values = ApplicationData.Current.LocalSettings.Values;
                    values[SetupVersion.LocalKey] = SetupVersion.Mark(_version, values[SetupVersion.LocalKey] as string);
                }
                catch (Exception) { /* Storage unavailable. Allow use and retry on the next launch. */ }
            }
            ++_epoch;
            IsOpen = false;
            _host.Children.Remove(this);
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }
}
#endif
