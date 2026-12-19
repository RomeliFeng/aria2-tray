using System.Reflection;
using System.Runtime.InteropServices;
using Aria2Tray.Aria2;
using Aria2Tray.Ui;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;
using static Aria2Tray.Native.Win32;

namespace Aria2Tray;

internal enum SettingsTab
{
    General,
    Connection,
    About,
}

/// <summary>
/// 统一设置窗口：左侧导航（通用 / 连接 / 关于），右侧分组行排版，与 HA Tray 保持一致。
/// 通用设置即时生效；连接设置（RPC 地址、密钥、路径映射）经「测试并保存」校验后生效。
/// </summary>
internal sealed partial class SettingsWindow : Window
{
    private const string RepoUrl = "https://github.com/RomeliFeng/aria2-tray";
    private static readonly string[] Languages = ["auto", "zh", "en"];

    private readonly Settings _settings;
    private readonly Func<string?> _aria2Dir;
    private readonly nint _hwnd;
    private SettingsTab _tab = SettingsTab.General;

    public SettingsWindow(Settings settings, Func<string?> aria2Dir, SettingsTab initialTab = SettingsTab.General)
    {
        InitializeComponent();
        _settings = settings;
        _aria2Dir = aria2Dir;
        _hwnd = WindowNative.GetWindowHandle(this);

        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        Title = L.T("Aria2 Tray 设置", "Aria2 Tray Settings");
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Aria2Tray.ico");
        AppWindow.SetIcon(iconPath);
        TitleBarIcon.Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Aria2Tray.png")));

        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.IsMaximizable = true;
            p.IsMinimizable = true;
            p.IsResizable = true;
        }

        ApplyTitleBarTheme();
        Root.ActualThemeChanged += (_, _) =>
        {
            ApplyTitleBarTheme();
            RenderNav();
            RenderCurrentTab();
        };
        Palette.AccentChanged += () => DispatcherQueue.TryEnqueue(() =>
        {
            RenderNav();
            if (_tab != SettingsTab.Connection)
            {
                RenderCurrentTab();
            }
        });
        Root.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape)
            {
                Close();
                e.Handled = true;
            }
        };

        // 居中放在鼠标所在屏幕
        GetCursorPos(out var pt);
        var monitor = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
        GetDpiForMonitor(monitor, 0, out var dpi, out _);
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref info);
        var scale = dpi / 96.0;
        var work = info.rcWork;
        var w = Math.Min((int)Math.Round(760 * scale), work.Right - work.Left - (int)Math.Round(40 * scale));
        var h = Math.Min((int)Math.Round(560 * scale), work.Bottom - work.Top - (int)Math.Round(40 * scale));
        AppWindow.MoveAndResize(new RectInt32(
            work.Left + ((work.Right - work.Left - w) / 2),
            work.Top + ((work.Bottom - work.Top - h) / 2),
            w,
            h));

        SelectTab(initialTab);
    }

    /// <summary>设置项变更。参数为 true 表示需要重连（地址或密钥变更）。</summary>
    public event Action<bool>? SettingsChanged;

    public static string Version { get; } =
        (typeof(SettingsWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "").Split('+')[0];

    public void SelectTab(SettingsTab tab)
    {
        _tab = tab;
        RenderNav();
        RenderCurrentTab();
    }

    private void ApplyTitleBarTheme()
    {
        var dark = Root.ActualTheme != ElementTheme.Light;
        var value = dark ? 1 : 0;
        DwmSetWindowAttribute(_hwnd, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref value, sizeof(int));

        var tb = AppWindow.TitleBar;
        tb.PreferredTheme = dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
    }

    private void RenderNav()
    {
        Title = L.T("Aria2 Tray 设置", "Aria2 Tray Settings");
        NavTitle.Text = L.T("设置", "Settings");

        var p = Palette.For(Root.ActualTheme);
        var style = (Style)Application.Current.Resources["MacButtonStyle"];
        NavList.Children.Clear();

        (SettingsTab Tab, string Icon, string Label)[] items =
        [
            (SettingsTab.General, Icons.Settings, L.T("通用", "General")),
            (SettingsTab.Connection, Icons.Link, L.T("连接", "Connection")),
            (SettingsTab.About, Icons.Info, L.T("关于", "About")),
        ];

        foreach (var (tab, icon, label) in items)
        {
            var selected = tab == _tab;
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            if (selected)
            {
                var pill = new Border
                {
                    Width = 3,
                    Height = 16,
                    CornerRadius = new CornerRadius(1.5),
                    Background = p.Accent,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                grid.Children.Add(pill);
            }

            var glyph = Icons.Icon(icon, 15, selected ? p.Text1 : p.Text2);
            glyph.HorizontalAlignment = HorizontalAlignment.Center;
            glyph.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(glyph, 1);
            grid.Children.Add(glyph);

            var text = new TextBlock
            {
                Text = label,
                FontSize = 14,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = selected ? p.Text1 : p.Text2,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
            };
            Grid.SetColumn(text, 2);
            grid.Children.Add(text);

            var button = new Button
            {
                Style = style,
                Height = 36,
                Padding = new Thickness(4, 0, 10, 0),
                CornerRadius = new CornerRadius(6),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = selected ? p.Control : new SolidColorBrush(Colors.Transparent),
                Content = grid,
            };
            var target = tab;
            button.Click += (_, _) => SelectTab(target);
            NavList.Children.Add(button);
        }
    }

    private void RenderCurrentTab()
    {
        SetFooterStatus(null);
        PageScroll.ChangeView(null, 0, null, disableAnimation: true);
        PageHost.Content = _tab switch
        {
            SettingsTab.Connection => BuildConnectionPage(),
            SettingsTab.About => BuildAboutPage(),
            _ => BuildGeneralPage(),
        };
    }

    // ---------------- 通用页（即时生效） ----------------

    private UIElement BuildGeneralPage()
    {
        var page = PageContainer(L.T("通用", "General"));

        // 外观
        page.Children.Add(SectionTitle(L.T("外观", "Appearance")));
        var langBox = new ComboBox { Width = 200 };
        langBox.Items.Add(L.T("自动（跟随 Windows）", "Auto (follow Windows)"));
        langBox.Items.Add("中文");
        langBox.Items.Add("English");
        langBox.SelectedIndex = Math.Max(0, Array.IndexOf(Languages, _settings.Language));
        langBox.SelectionChanged += (_, _) =>
        {
            var next = Languages[Math.Max(0, langBox.SelectedIndex)];
            if (next == _settings.Language)
            {
                return;
            }

            _settings.Language = next;
            _settings.Save();
            SettingsChanged?.Invoke(false);
            RenderNav();
            RenderCurrentTab();
        };
        page.Children.Add(SettingRow(L.T("界面语言", "Language"), langBox));

        page.Children.Add(SectionDivider());

        // 面板
        page.Children.Add(SectionTitle(L.T("面板", "Panel")));
        var widthBox = new NumberBox
        {
            Width = 148,
            Minimum = 300,
            Maximum = 1200,
            SmallChange = 20,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
            Value = _settings.Width,
        };
        widthBox.ValueChanged += (_, _) =>
        {
            if (double.IsNaN(widthBox.Value)) return;
            var val = Math.Clamp((int)Math.Round(widthBox.Value), 300, 1200);
            if (val != _settings.Width)
            {
                _settings.Width = val;
                _settings.Save();
                SettingsChanged?.Invoke(false);
            }
        };
        page.Children.Add(SettingRow(L.T("面板宽度", "Panel width"), widthBox));

        var heightBox = new NumberBox
        {
            Width = 148,
            Minimum = 300,
            Maximum = 1600,
            SmallChange = 20,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
            Value = _settings.Height,
        };
        heightBox.ValueChanged += (_, _) =>
        {
            if (double.IsNaN(heightBox.Value)) return;
            var val = Math.Clamp((int)Math.Round(heightBox.Value), 300, 1600);
            if (val != _settings.Height)
            {
                _settings.Height = val;
                _settings.Save();
                SettingsChanged?.Invoke(false);
            }
        };
        page.Children.Add(SettingRow(L.T("面板高度", "Panel height"), heightBox));

        var pageSizeBox = new NumberBox
        {
            Width = 148,
            Minimum = 5,
            Maximum = 100,
            SmallChange = 5,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
            Value = Math.Clamp(_settings.PageSize, 5, 100),
        };
        pageSizeBox.ValueChanged += (_, _) =>
        {
            if (double.IsNaN(pageSizeBox.Value)) return;
            var val = Math.Clamp((int)Math.Round(pageSizeBox.Value), 5, 100);
            if (val != _settings.PageSize)
            {
                _settings.PageSize = val;
                _settings.Save();
                SettingsChanged?.Invoke(false);
            }
        };
        page.Children.Add(SettingRow(L.T("每页个数", "Downloads per page"), pageSizeBox));

        page.Children.Add(SectionDivider());

        // 通知与系统
        page.Children.Add(SectionTitle(L.T("通知与系统", "Notifications & System")));
        var notify = InlineToggle(_settings.Notify, on =>
        {
            _settings.Notify = on;
            _settings.Save();
        });
        page.Children.Add(SettingRow(L.T("下载完成和出错时通知", "Notify on finish or error"), notify));

        var startup = InlineToggle(Settings.StartWithWindows, on =>
        {
            try
            {
                Settings.StartWithWindows = on;
                SetFooterStatus(null);
            }
            catch (UnauthorizedAccessException ex)
            {
                SetFooterStatus(ex.Message, error: true);
            }
        });
        page.Children.Add(SettingRow(L.T("开机时启动", "Start with Windows"), startup));

        return page;
    }

    // ---------------- 连接页（显式测试并保存） ----------------

    private UIElement BuildConnectionPage()
    {
        var page = PageContainer(L.T("连接", "Connection"));

        page.Children.Add(SectionTitle("aria2 RPC"));

        var urlBox = new TextBox
        {
            Width = 280,
            Text = _settings.Url,
            PlaceholderText = "http://192.168.1.10:6800/jsonrpc",
            IsSpellCheckEnabled = false,
        };
        page.Children.Add(SettingRow(L.T("RPC 地址", "RPC address"), urlBox));

        var secretBox = new PasswordBox
        {
            Width = 280,
            PlaceholderText = _settings.ProtectedSecret.Length > 0
                ? L.T("已保存，留空不改", "Saved, leave empty to keep")
                : L.T("无密钥留空", "Leave empty if none"),
        };
        page.Children.Add(SettingRow(L.T("RPC 密钥", "RPC secret"), secretBox));

        page.Children.Add(SectionDivider());

        page.Children.Add(SectionTitle(L.T("文件位置映射", "Path mapping")));
        var localDirBox = new TextBox
        {
            Width = 280,
            Text = _settings.LocalDir,
            PlaceholderText = @"\\nas\Download",
            IsSpellCheckEnabled = false,
        };
        page.Children.Add(SettingRow(L.T("本机目录", "Local folder"), localDirBox));

        var remoteDirBox = new TextBox
        {
            Width = 280,
            Text = _settings.RemoteDir,
            PlaceholderText = _aria2Dir() ?? "/downloads",
            IsSpellCheckEnabled = false,
        };
        page.Children.Add(SettingRow(L.T("aria2 目录", "aria2 folder"), remoteDirBox));

        var busy = new ProgressRing { Width = 18, Height = 18, IsActive = false, Visibility = Visibility.Collapsed };
        var status = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var save = new Button
        {
            Content = L.T("测试并保存", "Test & save"),
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
            MinWidth = 108,
        };

        save.Click += async (_, _) =>
        {
            status.Text = "";
            var url = urlBox.Text.Trim();
            if (Aria2Connection.ToWebSocketUri(url) is not { } uri)
            {
                status.Foreground = ResourceBrush("SystemFillColorCriticalBrush", 0xFFFF453A);
                status.Text = L.T("地址需以 http:// 或 ws:// 开头", "Address must start with http:// or ws://");
                return;
            }

            var newSecret = secretBox.Password.Trim();
            var secret = newSecret.Length > 0 ? newSecret : _settings.GetSecret();
            var reconnect = url != _settings.Url || newSecret.Length > 0;
            if (reconnect)
            {
                save.IsEnabled = false;
                busy.Visibility = Visibility.Visible;
                busy.IsActive = true;
                var error = await Aria2Connection.TestAsync(uri, secret);
                busy.IsActive = false;
                busy.Visibility = Visibility.Collapsed;
                save.IsEnabled = true;
                if (error is not null)
                {
                    status.Foreground = ResourceBrush("SystemFillColorCriticalBrush", 0xFFFF453A);
                    status.Text = error;
                    return;
                }
            }

            _settings.Url = url;
            if (newSecret.Length > 0)
            {
                _settings.SetSecret(newSecret);
                secretBox.Password = "";
                secretBox.PlaceholderText = L.T("已保存，留空不改", "Saved, leave empty to keep");
            }

            _settings.LocalDir = localDirBox.Text.Trim();
            _settings.RemoteDir = remoteDirBox.Text.Trim();
            _settings.Save();
            status.Foreground = ResourceBrush("SystemFillColorSuccessBrush", 0xFF30D158);
            status.Text = L.T("已保存", "Saved");
            SettingsChanged?.Invoke(reconnect);
        };

        var actionRow = new Grid { Margin = new Thickness(0, 8, 0, 0), ColumnSpacing = 12 };
        actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actionRow.Children.Add(status);
        Grid.SetColumn(busy, 1);
        actionRow.Children.Add(busy);
        Grid.SetColumn(save, 2);
        actionRow.Children.Add(save);
        page.Children.Add(actionRow);

        return page;
    }

    // ---------------- 关于页 ----------------

    private UIElement BuildAboutPage()
    {
        var page = PageContainer(L.T("关于", "About"));

        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Margin = new Thickness(0, 4, 0, 4) };
        header.Children.Add(new Image
        {
            Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Aria2Tray.png"))),
            Stretch = Stretch.Uniform,
            Width = 48,
            Height = 48,
        });
        var titleBlock = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        titleBlock.Children.Add(new TextBlock { Text = "Aria2 Tray", FontSize = 18, FontWeight = FontWeights.SemiBold });
        titleBlock.Children.Add(new TextBlock
        {
            Text = L.T("版本 ", "Version ") + Version,
            FontSize = 13,
            Foreground = ResourceBrush("TextFillColorSecondaryBrush", 0x8CFFFFFF),
        });
        header.Children.Add(titleBlock);
        page.Children.Add(header);

        page.Children.Add(SectionDivider());

        page.Children.Add(SettingRow(
            L.T("许可证", "License"),
            new TextBlock
            {
                Text = "MIT",
                FontSize = 14,
                Foreground = ResourceBrush("TextFillColorSecondaryBrush", 0x8CFFFFFF),
                VerticalAlignment = VerticalAlignment.Center,
            }));

        page.Children.Add(SettingRow(
            L.T("源代码", "Source"),
            new HyperlinkButton
            {
                Content = "github.com/RomeliFeng/aria2-tray",
                NavigateUri = new Uri(RepoUrl),
                Padding = new Thickness(0),
            }));

        return page;
    }

    // ---------------- 共享排版积木 ----------------

    private static StackPanel PageContainer(string title)
    {
        var panel = new StackPanel { Padding = new Thickness(32, 12, 32, 28), Spacing = 12 };
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8),
        });
        return panel;
    }

    private static TextBlock SectionTitle(string text) => new()
    {
        Text = text,
        FontSize = 14,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 0, 0, 2),
    };

    private static Microsoft.UI.Xaml.Shapes.Rectangle SectionDivider() => new()
    {
        Height = 1,
        Fill = ResourceBrush("DividerStrokeColorDefaultBrush", 0x18FFFFFF),
        Margin = new Thickness(0, 8, 0, 8),
        HorizontalAlignment = HorizontalAlignment.Stretch,
    };

    private static Grid SettingRow(string label, FrameworkElement control, string? description = null)
    {
        var grid = new Grid { ColumnSpacing = 16, MinHeight = 36 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock { Text = label, FontSize = 14, TextWrapping = TextWrapping.Wrap });
        if (description is { Length: > 0 })
        {
            left.Children.Add(new TextBlock
            {
                Text = description,
                FontSize = 12,
                Foreground = ResourceBrush("TextFillColorSecondaryBrush", 0x8CFFFFFF),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        grid.Children.Add(left);
        control.VerticalAlignment = VerticalAlignment.Center;
        control.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        return grid;
    }

    private static StackPanel InlineToggle(bool isOn, Action<bool> changed)
    {
        var state = new TextBlock
        {
            Text = isOn ? L.T("开", "On") : L.T("关", "Off"),
            FontSize = 14,
            Foreground = ResourceBrush("TextFillColorSecondaryBrush", 0x8CFFFFFF),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var sw = new ToggleSwitch
        {
            IsOn = isOn,
            OnContent = "",
            OffContent = "",
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center,
        };
        sw.Toggled += (_, _) =>
        {
            state.Text = sw.IsOn ? L.T("开", "On") : L.T("关", "Off");
            changed(sw.IsOn);
        };
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { state, sw },
        };
    }

    private void SetFooterStatus(string? text, bool error = false)
    {
        if (string.IsNullOrEmpty(text))
        {
            FooterStatus.Text = "";
            FooterStatus.Visibility = Visibility.Collapsed;
            return;
        }

        FooterStatus.Foreground = error
            ? ResourceBrush("SystemFillColorCriticalBrush", 0xFFFF453A)
            : ResourceBrush("TextFillColorSecondaryBrush", 0x8CFFFFFF);
        FooterStatus.Text = text;
        FooterStatus.Visibility = Visibility.Visible;
    }

    private static Brush ResourceBrush(string key, uint fallback) =>
        Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush
            ? brush
            : new SolidColorBrush(ColorHelper.FromArgb(
                (byte)(fallback >> 24), (byte)(fallback >> 16), (byte)(fallback >> 8), (byte)fallback));
}
