using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace SimpleBrowser
{
    public partial class MainWindow : Window
    {
        // ===================== 字段 =====================
        private CoreWebView2Environment? _environment;
        private readonly SemaphoreSlim _envLock = new(1, 1);
        private string _downloadFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        private string _homeUrl = "https://www.bing.com";
        private string _searchEngine = "bing";
        private Settings _settings = new Settings();

        private readonly List<BrowserTab> _tabs = new();
        private int _tabIdCounter = 0;
        private BrowserTab? _currentTab;
        private bool _suppressSelection = false;
        private bool _recovering = false;
        private bool _devMode = false;
        private bool _safeMode = false;

        public MainWindow()
        {
            InitializeComponent();

            var args = Environment.GetCommandLineArgs();
            if (args.Length > 1 && args[1].ToLower().Contains("safe"))
            {
                _safeMode = true;
            }

            LoadSettings();
            Loaded += MainWindow_Loaded;
            PreviewKeyDown += Window_PreviewKeyDown;
            LocationChanged += (s, e) => UpdatePalettePosition();
            SizeChanged += (s, e) => UpdatePalettePosition();
        }

        // ===================== 设置 =====================
        private static string AppFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OrwtreeApps", "Shine");

        private string GetSettingsFilePath()
        {
            string appDataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OrwtreeApps", "Shine");
            if (!Directory.Exists(appDataPath))
            {
                Directory.CreateDirectory(appDataPath);
            }
            return Path.Combine(appDataPath, "settings.json");
        }

        private void LoadSettings()
        {
            string settingsFile = GetSettingsFilePath();
            if (File.Exists(settingsFile))
            {
                try
                {
                    string json = File.ReadAllText(settingsFile);
                    _settings = JsonSerializer.Deserialize<Settings>(json) ?? new Settings();
                }
                catch
                {
                    _settings = new Settings();
                }
            }
            else
            {
                _settings = new Settings();
            }
            _homeUrl = _settings.HomeUrl;
            _searchEngine = _settings.SearchEngine;
            _downloadFolder = string.IsNullOrEmpty(_settings.DownloadPath)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
                : _settings.DownloadPath;
        }

        private void SaveSettings()
        {
            try
            {
                string settingsFile = GetSettingsFilePath();
                string json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(settingsFile, json);
            }
            catch { }
        }

        // ===================== 插件 =====================
        private string GetPluginsDirectory()
        {
            string pluginsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OrwtreeApps", "Shine", "plugins");
            if (!Directory.Exists(pluginsPath))
            {
                Directory.CreateDirectory(pluginsPath);
            }
            return pluginsPath;
        }

        private List<PluginInfo> LoadPlugins()
        {
            var plugins = new List<PluginInfo>();
            string pluginsDir = GetPluginsDirectory();

            foreach (string pluginFolder in Directory.GetDirectories(pluginsDir))
            {
                string manifestPath = Path.Combine(pluginFolder, "manifest.json");
                if (!File.Exists(manifestPath)) continue;
                try
                {
                    string json = File.ReadAllText(manifestPath);
                    var plugin = JsonSerializer.Deserialize<PluginInfo>(json);
                    if (plugin == null) continue;

                    plugin.Name = Path.GetFileName(pluginFolder);
                    // 默认启用, 仅在禁用列表中的插件关闭
                    plugin.Enabled = !_settings.DisabledPlugins.Contains(plugin.Name);

                    // InjectScript 支持两种形式:
                    //   1) 以 .js / .mjs 结尾 → 当作插件目录下的脚本文件名, 读取其内容
                    //   2) 否则 → 视为内联 JS 代码
                    if (!string.IsNullOrWhiteSpace(plugin.InjectScript))
                    {
                        string trimmed = plugin.InjectScript.Trim();
                        if (trimmed.EndsWith(".js", StringComparison.OrdinalIgnoreCase) ||
                            trimmed.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase))
                        {
                            string scriptPath = Path.Combine(pluginFolder, trimmed);
                            if (File.Exists(scriptPath))
                            {
                                plugin.InjectScript = File.ReadAllText(scriptPath);
                            }
                            else
                            {
                                System.Diagnostics.Debug.WriteLine($"[Shine] 插件 {plugin.Name} 的脚本文件不存在: {scriptPath}");
                                plugin.InjectScript = "";
                            }
                        }
                    }

                    plugins.Add(plugin);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[Shine] 加载插件失败 {Path.GetFileName(pluginFolder)}: {ex.Message}");
                }
            }
            return plugins;
        }

        // 返回每个已启用插件的 (名称, 脚本) 列表, 调用方逐个独立注入以隔离错误
        private List<(string Name, string Script)> GetPluginScriptList()
        {
            var list = new List<(string, string)>();
            foreach (var plugin in LoadPlugins())
            {
                if (plugin.Enabled && !string.IsNullOrWhiteSpace(plugin.InjectScript))
                {
                    list.Add((plugin.Name, plugin.InjectScript));
                }
            }
            return list;
        }

        // ===================== 初始化 =====================
        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                UpdateStatusText("正在初始化...");
                ApplyTheme();
                await GetEnvironmentAsync();
                if (!TryRestoreSession())
                {
                    CreateNewTab(_homeUrl);
                }
                UpdateStatusText("就绪");
            }
            catch (Exception ex)
            {
                UpdateStatusText($"初始化失败: {ex.Message}");
                MessageBox.Show($"WebView2 初始化失败: {ex.Message}\n\n请确保已安装 WebView2 运行时。",
                    "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // 共享环境只创建一次(带锁防并发)
        private async Task<CoreWebView2Environment> GetEnvironmentAsync()
        {
            if (_environment != null) return _environment;
            await _envLock.WaitAsync();
            try
            {
                // 深色模式下开启 Chromium 强制暗色: 内核自动反色网页, 对 Bing/百度等所有站点生效
                var options = new CoreWebView2EnvironmentOptions();
                if (_settings.DarkMode)
                {
                    options.AdditionalBrowserArguments = "--enable-features=WebContentsForceDark";
                }
                _environment ??= await CoreWebView2Environment.CreateAsync(null, null, options);
                return _environment;
            }
            finally
            {
                _envLock.Release();
            }
        }

        // ===================== 标签管理(真标签:每个标签独立 WebView2) =====================
        private BrowserTab CreateNewTab(string? url, bool activate = true)
        {
            var tab = new BrowserTab
            {
                Id = _tabIdCounter++,
                WebView = new WebView2 { Visibility = Visibility.Collapsed },
                PendingUrl = string.IsNullOrEmpty(url) ? null : url
            };
            _tabs.Add(tab);
            WebViewHost.Children.Add(tab.WebView);
            UpdateTabList();
            if (activate) SwitchToTab(tab);
            _ = InitTabAsync(tab);
            return tab;
        }

        // 初始化某个标签自己的 WebView2 并挂接事件(事件用闭包绑定到对应标签)
        private async Task InitTabAsync(BrowserTab tab)
        {
            try
            {
                var env = await GetEnvironmentAsync();
                await tab.WebView!.EnsureCoreWebView2Async(env);
                var core = tab.WebView.CoreWebView2;

                core.Settings.IsScriptEnabled = true;
                core.Settings.AreDefaultScriptDialogsEnabled = true;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.AreDevToolsEnabled = true;
                core.Settings.IsGeneralAutofillEnabled = false;
                core.Settings.IsPasswordAutosaveEnabled = false;
                try { core.Settings.UserAgent = core.Settings.UserAgent.Replace("Microsoft", "Chrome").Replace("Edg", "Chrome"); } catch { }

                core.NavigationStarting += (s, e) => OnNavigationStarting(tab, e);
                core.SourceChanged += (s, e) => OnSourceChanged(tab);
                core.NavigationCompleted += (s, e) => OnNavigationCompleted(tab, e);
                core.DocumentTitleChanged += (s, e) => OnTitleChanged(tab);
                core.DownloadStarting += (s, e) => OnDownloadStarting(e);
                core.NewWindowRequested += (s, e) =>
                {
                    // 弹窗改为新标签打开
                    e.Handled = true;
                    if (!string.IsNullOrEmpty(e.Uri)) CreateNewTab(e.Uri);
                };
                core.DOMContentLoaded += (s, e) => OnDomContentLoaded(tab);
                core.ProcessFailed += (s, e) => OnProcessFailed(tab, e);

                tab.Ready = true;

                // 同步网页 prefers-color-scheme
                try { core.Profile.PreferredColorScheme = _settings.DarkMode ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light; } catch { }

                // Ctrl+K 命令面板: WebView2 拿到焦点时 WPF 收不到按键, 改为向每个页面注入脚本转发消息
                await core.AddScriptToExecuteOnDocumentCreatedAsync(
                    "document.addEventListener('keydown',function(e){if(e.ctrlKey&&!e.altKey&&!e.shiftKey&&(e.key==='k'||e.key==='K')){e.preventDefault();chrome.webview.postMessage('shine://palette');}},true);");
                core.WebMessageReceived += (s, e) => HandleWebMessage(e);
                if (!string.IsNullOrEmpty(tab.PendingUrl))
                {
                    string target = tab.PendingUrl;
                    tab.PendingUrl = null;
                    core.Navigate(NormalizeUrl(target));
                }
            }
            catch (Exception ex)
            {
                if (tab == _currentTab) UpdateStatusText($"初始化失败: {ex.Message}");
            }
        }

        // 切换标签:只切换可见性,不重新导航,页面状态完整保留
        private void SwitchToTab(BrowserTab tab)
        {
            if (_currentTab?.WebView != null)
            {
                _currentTab.WebView.Visibility = Visibility.Collapsed;
            }
            _currentTab = tab;
            tab.WebView!.Visibility = Visibility.Visible;
            FadeIn(tab.WebView); // 平滑过渡

            _suppressSelection = true;
            TabList.SelectedItem = tab;
            _suppressSelection = false;

            UpdateAddressBarText(tab.Url);
            bool ready = tab.WebView.CoreWebView2 != null;
            UpdateNavButtons(ready && tab.WebView.CanGoBack, ready && tab.WebView.CanGoForward);
            UpdateStatusText("就绪");
        }

        private void CloseTab(BrowserTab tab)
        {
            int idx = _tabs.IndexOf(tab);
            _tabs.Remove(tab);
            if (tab.WebView != null)
            {
                WebViewHost.Children.Remove(tab.WebView);
                try { tab.WebView.Dispose(); } catch { }
            }

            if (_tabs.Count == 0)
            {
                _currentTab = null;
                CreateNewTab(_homeUrl);
                return;
            }
            if (_currentTab == tab)
            {
                _currentTab = null;
                SwitchToTab(_tabs[Math.Min(idx, _tabs.Count - 1)]);
            }
            UpdateTabList();
        }

        private void UpdateTabList()
        {
            TabList.ItemsSource = null;
            TabList.ItemsSource = _tabs;
            _suppressSelection = true;
            TabList.SelectedItem = _currentTab;
            _suppressSelection = false;
        }

        private void TabList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelection) return;
            if (TabList.SelectedItem is BrowserTab t && t != _currentTab)
            {
                SwitchToTab(t);
            }
        }

        private void CloseTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is int tabId)
            {
                var tab = _tabs.FirstOrDefault(t => t.Id == tabId);
                if (tab != null) CloseTab(tab);
            }
        }

        private void NewTab_Click(object sender, RoutedEventArgs e)
        {
            CreateNewTab(_homeUrl);
        }

        // ===================== 每个标签的 WebView2 事件 =====================
        // 安全模式在这里拦截:覆盖地址栏输入和页面内点击的所有导航
        private void OnNavigationStarting(BrowserTab tab, CoreWebView2NavigationStartingEventArgs e)
        {
            if (!_safeMode) return;
            if (IsAllowedInSafeMode(e.Uri)) return;

            e.Cancel = true;
            Dispatcher.Invoke(() =>
            {
                try
                {
                    tab.IsInternalPage = true;
                    tab.WebView!.CoreWebView2?.NavigateToString(BlockedHtml);
                }
                catch { }
                if (tab == _currentTab) UpdateStatusText("安全模式已拦截: 仅允许 .com/.cn 域名");
            });
        }

        // 安全模式域名判断:解析 Host,而不是对整段 URL 做 EndsWith
        private static bool IsAllowedInSafeMode(string uri)
        {
            if (string.IsNullOrEmpty(uri)) return true;
            if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return true;
            if (!Uri.TryCreate(uri, UriKind.Absolute, out var u)) return true;
            if (u.Scheme != "http" && u.Scheme != "https") return true;
            string host = u.Host;
            return host.EndsWith(".com", StringComparison.OrdinalIgnoreCase) ||
                   host.EndsWith(".cn", StringComparison.OrdinalIgnoreCase);
        }

        private void OnSourceChanged(BrowserTab tab)
        {
            var core = tab.WebView?.CoreWebView2;
            if (core == null) return;
            string source = core.Source;
            // 内部页面(NavigateToString)不回写 Url
            if (source.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return;
            tab.Url = source;
            if (tab == _currentTab) UpdateAddressBarText(source);
        }

        private void OnNavigationCompleted(BrowserTab tab, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (tab != _currentTab) return;
            if (e.IsSuccess)
            {
                UpdateStatusText("加载完成");
                UpdateNavButtons(tab.WebView!.CanGoBack, tab.WebView.CanGoForward);
            }
            else
            {
                UpdateStatusText($"加载失败: {e.WebErrorStatus}");
            }
        }

        private void OnTitleChanged(BrowserTab tab)
        {
            var core = tab.WebView?.CoreWebView2;
            if (core == null) return;
            string title = core.DocumentTitle;
            if (string.IsNullOrEmpty(title)) return;
            Dispatcher.BeginInvoke(() =>
            {
                tab.Title = title;
                UpdateTabList();
            });
        }

        private void OnDownloadStarting(CoreWebView2DownloadStartingEventArgs e)
        {
            string fileName = Path.GetFileName(e.DownloadOperation.ResultFilePath);
            // 应用设置里的下载路径
            try
            {
                if (!string.IsNullOrEmpty(_downloadFolder))
                {
                    Directory.CreateDirectory(_downloadFolder);
                    e.ResultFilePath = Path.Combine(_downloadFolder, fileName);
                }
            }
            catch { }

            Dispatcher.Invoke(() => DownloadStatus.Text = $"下载: {fileName}");

            e.DownloadOperation.StateChanged += (s, args) =>
            {
                Dispatcher.Invoke(() =>
                {
                    var state = e.DownloadOperation.State;
                    if (state == CoreWebView2DownloadState.Completed)
                        DownloadStatus.Text = $"已下载: {fileName}";
                    else if (state == CoreWebView2DownloadState.InProgress)
                        DownloadStatus.Text = $"下载中: {fileName}";
                    else if (state == CoreWebView2DownloadState.Interrupted)
                        DownloadStatus.Text = "下载中断";
                });
            };
        }

        private void OnDomContentLoaded(BrowserTab tab)
        {
            var core = tab.WebView?.CoreWebView2;
            if (core == null) return;
            if (tab.IsInternalPage) return; // 内部页面不注入

            // 1) 名言注入(安全模式下禁用)
            if (!_safeMode && !string.IsNullOrEmpty(QuotesScript))
            {
                try { _ = core.ExecuteScriptAsync(QuotesScript); } catch { }
            }

            // 2) 插件逐个独立注入: 每个插件包一层 try/catch, 并单独 ExecuteScriptAsync,
            //    这样某个插件语法错误/运行时异常不会影响其它插件和名言
            foreach (var (name, script) in GetPluginScriptList())
            {
                string escapedName = name.Replace("\\", "\\\\").Replace("'", "\\'");
                string wrapped =
                    $"(function(){{try{{\n{script}\nconsole.log('[Shine Plugin] {escapedName} loaded');}}catch(e){{console.error('[Shine Plugin] {escapedName} error:', e);}}}})();";
                try { _ = core.ExecuteScriptAsync(wrapped); } catch { }
            }
        }

        private void OnProcessFailed(BrowserTab tab, CoreWebView2ProcessFailedEventArgs e)
        {
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
            {
                _ = RecoverAllAsync();
            }
            else
            {
                try { tab.WebView?.CoreWebView2?.Reload(); } catch { }
            }
        }

        // 浏览器主进程崩溃:重建环境并按保存的 URL 恢复所有标签
        private async Task RecoverAllAsync(string statusMessage = "浏览器进程崩溃, 正在恢复...")
        {
            if (_recovering) return;
            _recovering = true;
            try
            {
                UpdateStatusText(statusMessage);
                var snapshot = _tabs.Select(t => (t.Url, t.IsInternalPage)).ToList();
                int currentIndex = _currentTab != null ? _tabs.IndexOf(_currentTab) : 0;

                foreach (var t in _tabs)
                {
                    try { WebViewHost.Children.Remove(t.WebView); t.WebView?.Dispose(); } catch { }
                }
                _tabs.Clear();
                _currentTab = null;
                _environment = null;

                await GetEnvironmentAsync();
                foreach (var s in snapshot)
                {
                    var nt = CreateNewTab(null, activate: false);
                    if (!s.IsInternalPage && !string.IsNullOrEmpty(s.Url))
                    {
                        nt.PendingUrl = s.Url;
                    }
                }
                if (_tabs.Count > 0)
                {
                    SwitchToTab(_tabs[Math.Clamp(currentIndex, 0, _tabs.Count - 1)]);
                }
                UpdateStatusText("已恢复");
            }
            catch
            {
                UpdateStatusText("恢复失败, 请重启浏览器");
            }
            finally
            {
                _recovering = false;
            }
        }

        // ===================== 主题切换重启(带会话恢复) =====================
        private void RestartWithSession()
        {
            try
            {
                // 首行为活动标签序号, 其余为各标签 URL; 内部页面存空串
                Directory.CreateDirectory(AppFolder);
                var lines = new List<string> { (_currentTab != null ? _tabs.IndexOf(_currentTab) : 0).ToString() };
                lines.AddRange(_tabs.Select(t => t.IsInternalPage ? "" : t.Url));
                File.WriteAllLines(Path.Combine(AppFolder, "restart_session.txt"), lines);
            }
            catch { }

            try { Process.Start(Environment.ProcessPath!); } catch { }
            Application.Current.Shutdown();
        }

        // 启动时若存在重启会话文件则恢复标签, 返回是否已恢复
        private bool TryRestoreSession()
        {
            string file = Path.Combine(AppFolder, "restart_session.txt");
            if (!File.Exists(file)) return false;
            try
            {
                var lines = File.ReadAllLines(file);
                File.Delete(file); // 一次性文件, 读完即删
                if (lines.Length < 1) return false;

                int active = int.TryParse(lines[0], out int a) ? a : 0;
                BrowserTab? toActivate = null;
                for (int i = 1; i < lines.Length; i++)
                {
                    var t = CreateNewTab(null, activate: false);
                    if (!string.IsNullOrWhiteSpace(lines[i])) t.PendingUrl = lines[i];
                    if (i - 1 == active) toActivate = t;
                }
                if (_tabs.Count == 0) return false;
                SwitchToTab(toActivate ?? _tabs[0]);
                return true;
            }
            catch { return false; }
        }

        // ===================== 导航与 shine:// 协议 =====================
        private void NavigateToUrl(string url)
        {
            if (_currentTab == null || string.IsNullOrWhiteSpace(url)) return;
            string trimmed = url.Trim();
            var tab = _currentTab;

            if (trimmed.StartsWith("safe://", StringComparison.OrdinalIgnoreCase))
            {
                EnableSafeMode(tab);
                return;
            }
            if (trimmed.StartsWith("default://", StringComparison.OrdinalIgnoreCase))
            {
                DisableSafeMode(tab);
                return;
            }

            if (trimmed.StartsWith("shine://", StringComparison.OrdinalIgnoreCase))
            {
                string path = trimmed.Substring("shine://".Length).Trim().TrimEnd('/');

                // 终端是独立的系统窗口, 不在标签内打开
                if (path.Equals("terminal", StringComparison.OrdinalIgnoreCase))
                {
                    LaunchSystemTerminal();
                    return;
                }

                tab.Url = trimmed;

                switch (path.ToLowerInvariant())
                {
                    case "":
                    case "home":
                        NavigateCurrentTo(string.IsNullOrEmpty(_homeUrl) ? "https://www.bing.com" : _homeUrl);
                        return;
                    case "settings":
                        SettingsButton_Click(this, new RoutedEventArgs());
                        return;
                    case "safe":
                        EnableSafeMode(tab);
                        return;
                    case "dev":
                        PromptDevPassword();
                        return;
                    case "chrome":
                        ShowChromeVersion(tab);
                        return;
                    case "game":
                        tab.IsInternalPage = true;
                        ShowInternalPage(tab, GameHtml, "游戏已加载");
                        return;
                    case "plugins":
                        ShowPluginsPage(tab);
                        return;
                    case "about":
                        ShowAboutPage(tab);
                        return;
                    default:
                        if (!string.IsNullOrEmpty(_settings.CustomPageName) &&
                            path.Equals(_settings.CustomPageName, StringComparison.OrdinalIgnoreCase))
                        {
                            if (!string.IsNullOrEmpty(_settings.CustomPageHtml))
                            {
                                ShowInternalPage(tab, _settings.CustomPageHtml, "加载中...");
                            }
                            else
                            {
                                UpdateStatusText("自定义页面内容未设置");
                            }
                        }
                        else
                        {
                            ShowInternalPage(tab,
                                "<html><body style='font-family:Arial;padding:40px;text-align:center;background:#f5f5f5'><h1>Shine Protocol</h1><p>Command: <b>" +
                                System.Net.WebUtility.HtmlEncode(path) + "</b></p></body></html>",
                                "未知命令");
                        }
                        return;
                }
            }

            NavigateCurrentTo(NormalizeUrl(trimmed));
        }

        private void NavigateCurrentTo(string url)
        {
            var tab = _currentTab;
            if (tab == null) return;
            tab.IsInternalPage = false;
            if (tab.Ready && tab.WebView?.CoreWebView2 != null)
            {
                try
                {
                    UpdateStatusText("加载中...");
                    tab.WebView.CoreWebView2.Navigate(url);
                }
                catch (Exception ex)
                {
                    UpdateStatusText($"导航失败: {ex.Message}");
                }
            }
            else
            {
                tab.PendingUrl = url;
            }
        }

        private string NormalizeUrl(string input)
        {
            string t = input.Trim();
            if (t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                t.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                t.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                return t;
            }
            if (t.Contains('.') && !t.Contains(' ')) return "https://" + t;
            return GetSearchUrl(t);
        }

        private string GetSearchUrl(string query)
        {
            // 安全模式强制使用 Bing
            string engine = _safeMode ? "bing" : _searchEngine;
            return engine switch
            {
                "baidu" => $"https://www.baidu.com/s?wd={Uri.EscapeDataString(query)}",
                "google" => $"https://www.google.cn/search?q={Uri.EscapeDataString(query)}",
                "deepseek" or "Deepseek" => "https://chat.deepseek.com/",
                _ => $"https://www.bing.com/search?q={Uri.EscapeDataString(query)}"
            };
        }

        private void ShowInternalPage(BrowserTab tab, string html, string statusText)
        {
            tab.IsInternalPage = true;
            if (tab.Ready && tab.WebView?.CoreWebView2 != null)
            {
                try { tab.WebView.CoreWebView2.NavigateToString(html); } catch { }
            }
            UpdateStatusText(statusText);
        }

        private void EnableSafeMode(BrowserTab tab)
        {
            _safeMode = true;
            ShowInternalPage(tab, SafeModeHtml, "安全模式已启动");
        }

        private void DisableSafeMode(BrowserTab tab)
        {
            _safeMode = false;
            ShowInternalPage(tab, DefaultModeHtml, "已切换到原版模式");
        }

        private void PromptDevPassword()
        {
            Dispatcher.Invoke(() =>
            {
                var passwordBox = new PasswordBox { Width = 200, Margin = new Thickness(0, 10, 0, 10) };
                var panel = new StackPanel();
                panel.Children.Add(new TextBlock { Text = "请输入开发者密码:", Margin = new Thickness(0, 0, 0, 5) });
                panel.Children.Add(passwordBox);

                var dialog = new Window
                {
                    Title = "开发者模式",
                    Content = panel,
                    Width = 280,
                    Height = 150,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Owner = this,
                    ResizeMode = ResizeMode.NoResize
                };

                var okButton = new Button { Content = "确定", Width = 80, Margin = new Thickness(0, 10, 0, 0) };
                okButton.Click += (s, e) => { dialog.DialogResult = true; };
                panel.Children.Add(okButton);

                if (dialog.ShowDialog() == true)
                {
                    // 密码可在 settings.json 的 DevPassword 中修改
                    if (passwordBox.Password == _settings.DevPassword)
                    {
                        _devMode = true;
                        UpdateStatusText("开发者模式已开启");
                    }
                    else
                    {
                        UpdateStatusText("密码错误");
                    }
                }
            });
        }

        private void ShowChromeVersion(BrowserTab tab)
        {
            try
            {
                string version = CoreWebView2Environment.GetAvailableBrowserVersionString();
                string html = $@"<!DOCTYPE html>
<html>
<head>
    <meta charset='UTF-8'>
    <style>
        body {{
            font-family: Arial, sans-serif;
            display: flex;
            flex-direction: column;
            justify-content: center;
            align-items: center;
            height: 100vh;
            margin: 0;
            background: linear-gradient(135deg, #667eea 0%, #764ba2 100%);
            color: white;
        }}
        .container {{
            text-align: center;
            padding: 40px;
            background: rgba(255,255,255,0.1);
            border-radius: 20px;
        }}
        h1 {{ font-size: 48px; margin-bottom: 10px; }}
        .version {{ font-size: 24px; opacity: 0.9; }}
    </style>
</head>
<body>
    <div class='container'>
        <h1>Chrome Version</h1>
        <div class='version'>{version}</div>
    </div>
</body>
</html>";
                ShowInternalPage(tab, html, "Chrome 版本");
            }
            catch (Exception ex)
            {
                UpdateStatusText($"获取版本失败: {ex.Message}");
            }
        }

        private void ShowPluginsPage(BrowserTab tab)
        {
            var plugins = LoadPlugins();
            var sb = new StringBuilder();
            sb.Append(@"<!DOCTYPE html>
<html>
<head>
    <meta charset='UTF-8'>
    <style>
        body { font-family: Arial, sans-serif; background: #1a1a2e; color: white; padding: 20px; }
        .container { max-width: 800px; margin: 0 auto; }
        h1 { color: #00ff88; text-align: center; }
        .plugin { background: rgba(255,255,255,0.1); padding: 15px; margin: 10px 0; border-radius: 10px; }
        .plugin h3 { color: #00d9ff; margin: 0 0 5px 0; }
        .plugin p { color: #888; margin: 5px 0; }
        .plugin .enabled { color: #00ff88; }
        .plugin .disabled { color: #ff4444; }
        .plugin .author { font-size: 12px; color: #666; }
        .tip { text-align: center; color: #666; margin-top: 20px; font-size: 14px; }
    </style>
</head>
<body>
    <div class='container'>
        <h1>插件管理</h1>");

            if (plugins.Count == 0)
            {
                sb.Append("<p style='text-align:center;color:#888;'>暂无插件</p>");
            }
            else
            {
                foreach (var plugin in plugins)
                {
                    string status = plugin.Enabled ? "<span class='enabled'>已启用</span>" : "<span class='disabled'>已禁用</span>";
                    sb.Append($@"
                        <div class='plugin'>
                            <h3>{System.Net.WebUtility.HtmlEncode(plugin.Name)} {status}</h3>
                            <p>{System.Net.WebUtility.HtmlEncode(plugin.Description)}</p>
                            <p class='author'>版本: {plugin.Version} | 作者: {System.Net.WebUtility.HtmlEncode(plugin.Author)}</p>
                        </div>");
                }
            }

            sb.Append(@"
        <div class='tip'>
            插件目录: %APPDATA%\OrwtreeApps\Shine\plugins<br>
            每个插件是一个文件夹, 包含 manifest.json 文件
        </div>
    </div>
</body>
</html>");
            ShowInternalPage(tab, sb.ToString(), "插件列表");
        }

        // ===================== shine://about 关于页 =====================
        // 从 AppFolder 读取 about.html; 找不到时回退到内置页面
        private void ShowAboutPage(BrowserTab tab)
        {
            string html = null;
            try
            {
                string appFolder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "OrwtreeApps", "Shine");
                string aboutFile = Path.Combine(appFolder, "about.html");
                if (File.Exists(aboutFile))
                {
                    html = File.ReadAllText(aboutFile);
                }
                else
                {
                    // 兼容: 检查 exe 同目录
                    string baseFile = Path.Combine(AppContext.BaseDirectory, "about.html");
                    if (File.Exists(baseFile)) html = File.ReadAllText(baseFile);
                }
            }
            catch { }

            if (string.IsNullOrEmpty(html))
            {
                html = "<!DOCTYPE html><html><head><meta charset='utf-8'><title>ShineBrowser</title></head>" +
                       "<body style='font-family:Segoe UI;padding:40px;background:#0f1117;color:#e8eaf0;text-align:center'>" +
                       "<h1>ShineBrowser</h1><p>about.html 未找到, 请重新生成。</p></body></html>";
            }
            tab.IsInternalPage = true;
            ShowInternalPage(tab, html, "关于 ShineBrowser");
        }

        // ===================== shine://terminal 系统终端 =====================
        private bool _terminalServerStarted = false;

        // 打开独立的 PowerShell 窗口作为终端, 通过命名管道与浏览器通信
        private void LaunchSystemTerminal()
        {
            try
            {
                StartTerminalServer();
                string script = EnsureTerminalScript();
                Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\"",
                    UseShellExecute = true
                });
                UpdateStatusText("终端已启动");
            }
            catch (Exception ex)
            {
                UpdateStatusText($"终端启动失败: {ex.Message}");
            }
        }

        // 运行时把终端脚本写到 %APPDATA%\OrwtreeApps\Shine\terminal.ps1
        private string EnsureTerminalScript()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OrwtreeApps", "Shine");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "terminal.ps1");
            // 必须带 BOM 的 UTF-8, 否则 powershell.exe 5.1 按 GBK 解析, 中文字符会破坏引号导致语法错误
            File.WriteAllText(path, TerminalPs1, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            return path;
        }

        // 命名管道服务器: 一次连接处理一条命令并回传结果文本
        private void StartTerminalServer()
        {
            if (_terminalServerStarted) return;
            _terminalServerStarted = true;
            Task.Run(async () =>
            {
                while (true)
                {
                    try
                    {
                        using var pipe = new NamedPipeServerStream("ShineTerminal", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                        await pipe.WaitForConnectionAsync();
                        using var reader = new StreamReader(pipe);
                        using var writer = new StreamWriter(pipe) { AutoFlush = true };
                        string? cmd = await reader.ReadLineAsync();
                        if (!string.IsNullOrEmpty(cmd))
                        {
                            string resp = await HandleTerminalCommandAsync(cmd);
                            await writer.WriteAsync(resp);
                        }
                    }
                    catch { }
                    await Task.Delay(200);
                }
            });
        }

        private async Task<string> HandleTerminalCommandAsync(string raw)
        {
            string cmd = raw.Trim();
            if (cmd.Length == 0) return "";

            if (cmd.Equals("help", StringComparison.OrdinalIgnoreCase))
            {
                return "可用命令:\n" +
                       "  HELP                显示本帮助\n" +
                       "  CREAT WEB 'URL'     在新标签中打开网页 (也支持 CREATE WEB)\n" +
                       "  DEL WEB 'URL'       关闭所有网址包含该内容的标签\n" +
                       "  KILL ID <编号>      关闭指定 ID 的标签 (ID 见 PS 输出)\n" +
                       "  PS                  显示所有打开页面的资源占用\n" +
                       "  SAFE                开启安全模式 (仅允许 .com/.cn, 强制 Bing)\n" +
                       "  UNSAFE              关闭安全模式\n" +
                       "  CLEAR               清空终端\n" +
                       "  EXIT                关闭终端";
            }

            if (cmd.Equals("ps", StringComparison.OrdinalIgnoreCase))
            {
                return await BuildPsReportAsync();
            }

            // CREAT WEB 'URL' / CREATE WEB "URL" / CREATE WEB URL
            var m = Regex.Match(cmd, @"^creat(?:e)?\s+web\s+(.+)$", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                string url = m.Groups[1].Value.Trim().Trim('\'', '"');
                if (url.Length == 0) return "用法: CREAT WEB 'URL'";
                string finalUrl = NormalizeUrl(url);
                BrowserTab? nt = null;
                Dispatcher.Invoke(() => nt = CreateNewTab(finalUrl)); // 管道线程需切回 UI 线程
                return $"OK 已打开新标签 #{nt!.Id}: {finalUrl}";
            }

            // SAFE / UNSAFE: 开关安全模式
            if (cmd.Equals("safe", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => { _safeMode = true; UpdateStatusText("安全模式已启动"); });
                return "OK 安全模式已开启 (仅允许 .com/.cn, 搜索强制 Bing)";
            }
            if (cmd.Equals("unsafe", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => { _safeMode = false; UpdateStatusText("已切换到原版模式"); });
                return "OK 已退出安全模式";
            }

            // DEL WEB 'URL': 关闭所有网址包含该内容的标签
            var del = Regex.Match(cmd, @"^del\s+web\s+(.+)$", RegexOptions.IgnoreCase);
            if (del.Success)
            {
                string arg = del.Groups[1].Value.Trim().Trim('\'', '"');
                if (arg.Length == 0) return "用法: DEL WEB 'URL'";
                int closed = 0;
                Dispatcher.Invoke(() =>
                {
                    var targets = _tabs.Where(t => t.Url.Contains(arg, StringComparison.OrdinalIgnoreCase)).ToList();
                    foreach (var t in targets) { CloseTab(t); closed++; }
                });
                return closed > 0 ? $"OK 已关闭 {closed} 个标签" : $"没有找到网址包含 '{arg}' 的标签";
            }

            // KILL ID <编号>: 按 PS 输出里的 ID 关闭标签
            var kill = Regex.Match(cmd, @"^kill\s+(?:id\s+)?(.+)$", RegexOptions.IgnoreCase);
            if (kill.Success)
            {
                string arg = kill.Groups[1].Value.Trim().Trim('\'', '"');
                if (!int.TryParse(arg, out int id)) return "用法: KILL ID <编号>  (编号见 PS 输出)";
                bool ok = false;
                Dispatcher.Invoke(() =>
                {
                    var t = _tabs.FirstOrDefault(x => x.Id == id);
                    if (t != null) { CloseTab(t); ok = true; }
                });
                return ok ? $"OK 已关闭标签 #{id}" : $"没有找到 ID 为 {id} 的标签";
            }

            return $"未知命令: {cmd}\n输入 HELP 查看可用命令";
        }

        // PS: 每个页面的 JS 堆占用 + WebView2 进程总览
        private async Task<string> BuildPsReportAsync()
        {
            var sb = new StringBuilder();
            sb.AppendLine("打开的页面:");

            foreach (var t in _tabs)
            {
                string heap = "-";
                try
                {
                    var core = t.WebView?.CoreWebView2;
                    if (core != null)
                    {
                        string r = await core.ExecuteScriptAsync(
                            "(function(){try{return performance.memory?(performance.memory.usedJSHeapSize/1048576).toFixed(1)+' MB':'-';}catch(e){return '-';}})()");
                        heap = JsonSerializer.Deserialize<string>(r) ?? "-";
                    }
                }
                catch { }

                string title = t.Title.Length > 20 ? t.Title.Substring(0, 20) + "…" : t.Title;
                sb.AppendLine($"  [{t.Id}] {title}");
                sb.AppendLine($"      URL: {t.Url}");
                sb.AppendLine($"      JS堆: {heap}");
            }

            try
            {
                var procs = Process.GetProcessesByName("msedgewebview2");
                long total = 0;
                foreach (var p in procs)
                {
                    try { total += p.WorkingSet64; } catch { }
                    finally { p.Dispose(); }
                }
                sb.AppendLine($"WebView2 进程: {procs.Length} 个, 合计约 {total / 1048576} MB (系统全部 WebView2 进程, 近似值)");
            }
            catch { }

            return sb.ToString().TrimEnd();
        }

        // ===================== UI 辅助 =====================
        private static void FadeIn(UIElement el)
        {
            var anim = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            el.BeginAnimation(OpacityProperty, anim);
        }

        private void UpdateStatusText(string text)
        {
            if (Dispatcher.CheckAccess()) StatusText.Text = text;
            else Dispatcher.Invoke(() => StatusText.Text = text);
        }

        private void UpdateAddressBarText(string text)
        {
            if (Dispatcher.CheckAccess()) AddressBar.Text = text;
            else Dispatcher.Invoke(() => AddressBar.Text = text);
        }

        private void UpdateNavButtons(bool canGoBack, bool canGoForward)
        {
            if (Dispatcher.CheckAccess())
            {
                BackButton.IsEnabled = canGoBack;
                ForwardButton.IsEnabled = canGoForward;
            }
            else
            {
                Dispatcher.Invoke(() =>
                {
                    BackButton.IsEnabled = canGoBack;
                    ForwardButton.IsEnabled = canGoForward;
                });
            }
        }

        // ===================== 深色模式 =====================
        private void ApplyTheme()
        {
            bool dark = _settings.DarkMode;
            // 浅色 / 深色两套配色, 直接改共享画刷的 Color, UI 即时刷新
            var palette = dark
                ? new Dictionary<string, string>
                {
                    ["WindowBgBrush"] = "#17191D", ["PanelBrush"] = "#24272D", ["BorderBrushC"] = "#3A3E45",
                    ["TextBrush"] = "#E5E7EB", ["SubTextBrush"] = "#9CA3AF", ["FaintTextBrush"] = "#6B7280",
                    ["InputBgBrush"] = "#2B2F36", ["HoverBrush"] = "#2E323A", ["PressedBrush"] = "#383D46",
                    ["TabStripBrush"] = "#1A1D21", ["TabHoverBrush"] = "#2E323A", ["ContentBrush"] = "#24272D",
                    ["AccentBrush"] = "#818CF8"
                }
                : new Dictionary<string, string>
                {
                    ["WindowBgBrush"] = "#F3F4F6", ["PanelBrush"] = "#FFFFFF", ["BorderBrushC"] = "#E5E7EB",
                    ["TextBrush"] = "#1F2937", ["SubTextBrush"] = "#6B7280", ["FaintTextBrush"] = "#9CA3AF",
                    ["InputBgBrush"] = "#F6F6F8", ["HoverBrush"] = "#ECECF2", ["PressedBrush"] = "#E0E0EA",
                    ["TabStripBrush"] = "#E9EAEE", ["TabHoverBrush"] = "#E2E3E9", ["ContentBrush"] = "#FFFFFF",
                    ["AccentBrush"] = "#6366F1"
                };

            foreach (var kv in palette)
            {
                // XAML 里的画刷资源是冻结的, 不能改 Color, 只能整体替换; DynamicResource 引用会自动刷新
                Resources[kv.Key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(kv.Value));
            }

            // 让所有标签页跟随 prefers-color-scheme
            var scheme = dark ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
            foreach (var t in _tabs)
            {
                try { if (t.WebView?.CoreWebView2 != null) t.WebView.CoreWebView2.Profile.PreferredColorScheme = scheme; } catch { }
            }
        }

        // ===================== 工具栏事件 =====================
        private void AddressBar_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                string input = AddressBar.Text;
                UpdateStatusText($"正在访问: {input}");
                NavigateToUrl(input);
            }
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            var wv = _currentTab?.WebView;
            if (wv?.CoreWebView2 != null && wv.CanGoBack) wv.GoBack();
        }

        private void ForwardButton_Click(object sender, RoutedEventArgs e)
        {
            var wv = _currentTab?.WebView;
            if (wv?.CoreWebView2 != null && wv.CanGoForward) wv.GoForward();
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            _currentTab?.WebView?.CoreWebView2?.Reload();
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            NavigateToUrl(_homeUrl);
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            bool oldDark = _settings.DarkMode;
            var settingsWindow = new SettingsWindow(_settings, _devMode);
            settingsWindow.Owner = this;
            if (settingsWindow.ShowDialog() == true)
            {
                _settings = settingsWindow.GetSettings();
                _homeUrl = _settings.HomeUrl;
                _searchEngine = _settings.SearchEngine;
                _downloadFolder = _settings.DownloadPath;
                SaveSettings();
                ApplyTheme();
                // 强制网页暗色是进程级启动参数, 同进程换环境不可靠, 直接带会话重启
                if (_settings.DarkMode != oldDark)
                {
                    RestartWithSession();
                    return;
                }
            }
        }

        // ===================== 命令面板(Ctrl+K) =====================
        private class PaletteItem
        {
            public string Icon { get; set; } = "";
            public string Title { get; set; } = "";
            public string Hint { get; set; } = "";
            public string Keywords { get; set; } = ""; // 中文功能附带拼音/英文关键词
            public Action? Action;
            public string? TerminalCommand; // 非空则走终端命令管道

            public bool Match(string lowerQuery) =>
                Title.ToLowerInvariant().Contains(lowerQuery) ||
                Hint.ToLowerInvariant().Contains(lowerQuery) ||
                Keywords.ToLowerInvariant().Contains(lowerQuery);
        }

        private readonly ObservableCollection<PaletteItem> _paletteItems = new();

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // 焦点在 WPF 控件上时的 Ctrl+K(焦点在网页内时由加速器事件处理)
            if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
            {
                TogglePalette();
                e.Handled = true;
            }
        }

        // WebView2 内的 Ctrl+K 由注入脚本通过 WebMessage 转发(见 InitTabAsync)

        private PaletteOverlayWindow? _paletteWindow;

        private void EnsurePaletteWindow()
        {
            if (_paletteWindow != null) return;
            _paletteWindow = new PaletteOverlayWindow();
            _paletteWindow.QueryChanged += RefreshPaletteItems;
            _paletteWindow.ItemActivated += item => { if (item is PaletteItem it) ExecuteItem(it); };
            _paletteWindow.Dismissed += () => { try { _currentTab?.WebView?.Focus(); } catch { } };
            _paletteWindow.BindItems(_paletteItems);
        }

        // 处理页面发来的消息: Ctrl+K 的 shine://palette 字符串 + about 页的 JSON 命令
        private void HandleWebMessage(Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                string raw = e.TryGetWebMessageAsString();
                if (string.IsNullOrEmpty(raw)) return;

                // 旧协议: Ctrl+K
                if (raw == "shine://palette")
                {
                    Dispatcher.BeginInvoke(new Action(TogglePalette));
                    return;
                }

                // 新协议: JSON {"cmd":"terminal"}  (来自 about 页面)
                string cmd = null;
                if (raw.StartsWith("{"))
                {
                    try
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(raw);
                        if (doc.RootElement.TryGetProperty("cmd", out var p) && p.ValueKind == System.Text.Json.JsonValueKind.String)
                            cmd = p.GetString();
                    }
                    catch { }
                }
                if (string.IsNullOrEmpty(cmd)) return;

                Dispatcher.BeginInvoke(new Action(() => DispatchAboutCommand(cmd)));
            }
            catch { }
        }

        private void DispatchAboutCommand(string cmd)
        {
            var tab = _currentTab;
            switch (cmd)
            {
                case "terminal": LaunchSystemTerminal(); break;
                case "palette": TogglePalette(); break;
                case "safe": if (tab != null) EnableSafeMode(tab); break;
                case "dark": ToggleDarkMode(); break;
                case "game": NavigateToUrl("shine://game"); break;
                case "plugins": NavigateToUrl("shine://plugins"); break;
                case "settings": SettingsButton_Click(this, new RoutedEventArgs()); break;
                case "newtab": NewTab_Click(this, new RoutedEventArgs()); break;
                case "home": NavigateToUrl("shine://home"); break;
                case "chrome": NavigateToUrl("shine://chrome"); break;
                case "refresh":
                    if (tab?.WebView?.CoreWebView2 != null)
                        try { tab.WebView.CoreWebView2.Reload(); } catch { }
                    break;
                case "copyurl":
                    if (tab != null)
                    {
                        try { Clipboard.SetText(tab.Url ?? ""); UpdateStatusText("已复制网址"); }
                        catch { UpdateStatusText("复制失败"); }
                    }
                    break;
                default: break;
            }
        }

        private void TogglePalette()
        {
            if (_paletteWindow?.IsVisible == true) ClosePalette();
            else OpenPalette();
        }

        private void OpenPalette()
        {
            EnsurePaletteWindow();
            _paletteWindow!.ApplyTheme(_settings.DarkMode);
            RefreshPaletteItems("");
            _paletteWindow.ResetQuery();
            _paletteWindow.ShowOver(this);
        }

        private void ClosePalette() => _paletteWindow?.Dismiss();

        private void UpdatePalettePosition()
        {
            if (_paletteWindow?.IsVisible == true) _paletteWindow.FitTo(this);
        }

        private void RefreshPaletteItems(string query)
        {
            _paletteItems.Clear();
            string q = query.Trim();

            if (q.StartsWith(">"))
            {
                // '>' 前缀: 直通系统终端同一套命令处理器
                string cmd = q.Substring(1).Trim();
                _paletteItems.Add(new PaletteItem
                {
                    Icon = "⌨",
                    Title = string.IsNullOrEmpty(cmd) ? "输入终端命令, 如 >PS / >SAFE / >CREAT WEB 'URL'" : $"终端: {cmd}",
                    Hint = "回车执行",
                    TerminalCommand = cmd
                });
            }
            else
            {
                string lower = q.ToLowerInvariant();
                foreach (var it in BuildStaticItems())
                {
                    if (lower.Length == 0 || it.Match(lower)) _paletteItems.Add(it);
                }
                // 动态项: 已打开的标签, 按标题/网址匹配
                foreach (var t in _tabs)
                {
                    if (lower.Length == 0 || t.Title.ToLowerInvariant().Contains(lower) || t.Url.ToLowerInvariant().Contains(lower))
                    {
                        var tab = t;
                        _paletteItems.Add(new PaletteItem { Icon = "▣", Title = $"切换到: {t.Title}", Hint = t.Url, Action = () => SwitchToTab(tab) });
                    }
                }
                // 兜底: 任何输入都可以直接搜索/打开
                if (q.Length > 0)
                {
                    _paletteItems.Add(new PaletteItem { Icon = "🔍", Title = $"搜索或打开 \"{q}\"", Hint = "回车前往", Action = () => NavigateToUrl(q) });
                }
            }
            _paletteWindow?.ResetSelection();
        }

        private List<PaletteItem> BuildStaticItems()
        {
            return new List<PaletteItem>
            {
                new() { Icon = "⌂", Title = "打开主页", Keywords = "home zhuye", Hint = "shine://home", Action = () => NavigateToUrl("shine://home") },
                new() { Icon = "⚙", Title = "打开设置", Keywords = "settings shezhi", Hint = "shine://settings", Action = () => NavigateToUrl("shine://settings") },
                new() { Icon = "🎮", Title = "跑酷游戏", Keywords = "game youxi paoku", Hint = "shine://game", Action = () => NavigateToUrl("shine://game") },
                new() { Icon = "🧩", Title = "插件管理", Keywords = "plugins chajian", Hint = "shine://plugins", Action = () => NavigateToUrl("shine://plugins") },
                new() { Icon = "ℹ", Title = "关于浏览器", Keywords = "about version guanyu", Hint = "shine://chrome", Action = () => NavigateToUrl("shine://chrome") },
                new() { Icon = "✦", Title = "关于 / 控制台", Keywords = "about console aboutpage", Hint = "shine://about", Action = () => NavigateToUrl("shine://about") },
                new() { Icon = "⌨", Title = "打开系统终端", Keywords = "terminal cmd powershell zhongduan", Hint = "shine://terminal", Action = () => LaunchSystemTerminal() },
                new() { Icon = "＋", Title = "新建标签", Keywords = "new tab xinjian biaoqian", Action = () => CreateNewTab(_homeUrl) },
                new() { Icon = "✕", Title = "关闭当前标签", Keywords = "close tab guanbi", Action = () => { if (_currentTab != null) CloseTab(_currentTab); } },
                new() { Icon = "⟳", Title = "刷新页面", Keywords = "refresh reload shuaxin", Action = () => { try { _currentTab?.WebView?.CoreWebView2?.Reload(); } catch { } } },
                new() { Icon = "⧉", Title = "复制当前网址", Keywords = "copy url fuzhi wangzhi", Action = () => { try { if (!string.IsNullOrEmpty(_currentTab?.Url)) Clipboard.SetText(_currentTab.Url); } catch { } } },
                new() { Icon = _settings.DarkMode ? "☀" : "🌙", Title = _settings.DarkMode ? "切换为浅色模式" : "切换为深色模式", Keywords = "dark light theme shense qianse", Hint = "自动重启", Action = ToggleDarkMode },
                new() { Icon = "🛡", Title = _safeMode ? "关闭安全模式" : "开启安全模式", Keywords = "safe unsafe anquan", Action = () => { _safeMode = !_safeMode; UpdateStatusText(_safeMode ? "安全模式已启动" : "已切换到原版模式"); } },
            };
        }

        private void ToggleDarkMode()
        {
            _settings.DarkMode = !_settings.DarkMode;
            SaveSettings();
            ApplyTheme();
            RestartWithSession(); // 网页强制暗色需进程级参数, 带会话重启
        }

        private void ExecuteItem(PaletteItem it)
        {
            ClosePalette();
            if (it.TerminalCommand != null)
            {
                if (!string.IsNullOrWhiteSpace(it.TerminalCommand)) _ = HandleTerminalCommandAsync(it.TerminalCommand);
                else LaunchSystemTerminal();
                return;
            }
            it.Action?.Invoke();
        }

        // ===================== 内置页面内容 =====================
        private const string SafeModeHtml = @"<!DOCTYPE html>
<html>
<head>
    <meta charset='UTF-8'>
    <style>
        body {
            font-family: Arial, sans-serif;
            display: flex;
            flex-direction: column;
            justify-content: center;
            align-items: center;
            height: 100vh;
            margin: 0;
            background: linear-gradient(135deg, #1a1a2e 0%, #16213e 100%);
            color: white;
        }
        .container {
            text-align: center;
            padding: 40px;
            background: rgba(255,255,255,0.1);
            border-radius: 20px;
        }
        h1 { font-size: 48px; margin-bottom: 10px; color: #00ff88; }
        .status { font-size: 20px; opacity: 0.9; margin-top: 10px; }
        .info { font-size: 14px; opacity: 0.7; margin-top: 20px; text-align: left; }
        .rule { margin: 8px 0; padding: 8px; background: rgba(0,0,0,0.2); border-radius: 8px; }
    </style>
</head>
<body>
    <div class='container'>
        <h1>安全模式</h1>
        <div class='status'>已启用</div>
        <div class='info'>
            <div class='rule'>✓ 仅允许访问 .com 和 .cn 结尾的网站</div>
            <div class='rule'>✓ 仅允许使用 Bing 搜索</div>
            <div class='rule'>✓ 名言显示已禁用</div>
        </div>
    </div>
</body>
</html>";

        private const string DefaultModeHtml = @"<!DOCTYPE html>
<html>
<head>
    <meta charset='UTF-8'>
    <style>
        body {
            font-family: Arial, sans-serif;
            display: flex;
            flex-direction: column;
            justify-content: center;
            align-items: center;
            height: 100vh;
            margin: 0;
            background: linear-gradient(135deg, #667eea 0%, #764ba2 100%);
            color: white;
        }
        .container {
            text-align: center;
            padding: 40px;
            background: rgba(255,255,255,0.1);
            border-radius: 20px;
        }
        h1 { font-size: 48px; margin-bottom: 10px; color: #00ff88; }
        .status { font-size: 20px; opacity: 0.9; margin-top: 10px; }
        .info { font-size: 16px; opacity: 0.8; margin-top: 15px; }
    </style>
</head>
<body>
    <div class='container'>
        <h1>原版模式</h1>
        <div class='status'>已启用</div>
        <div class='info'>安全限制已解除<br>所有网站均可访问</div>
    </div>
</body>
</html>";

        private const string BlockedHtml = @"<!DOCTYPE html>
<html>
<head>
    <meta charset='UTF-8'>
    <style>
        body {
            font-family: Arial, sans-serif;
            display: flex;
            flex-direction: column;
            justify-content: center;
            align-items: center;
            height: 100vh;
            margin: 0;
            background: linear-gradient(135deg, #2d1f1f 0%, #1a1a2e 100%);
            color: white;
        }
        .container {
            text-align: center;
            padding: 40px;
            background: rgba(255,255,255,0.1);
            border-radius: 20px;
        }
        h1 { font-size: 36px; color: #ff4444; }
        .info { font-size: 18px; opacity: 0.8; margin-top: 15px; }
    </style>
</head>
<body>
    <div class='container'>
        <h1>已被安全模式拦截</h1>
        <div class='info'>仅允许访问 .com 和 .cn 结尾的网站<br>输入 default:// 可退出安全模式</div>
    </div>
</body>
</html>";

        // 终端 PowerShell 脚本(由 EnsureTerminalScript 写入 AppData 后运行)
        private const string TerminalPs1 = @"
$Host.UI.RawUI.WindowTitle = 'Shine Terminal'
Clear-Host
Write-Host 'SHINE TERMINAL (PowerShell)' -ForegroundColor Cyan
Write-Host '输入 HELP 查看命令, EXIT 退出' -ForegroundColor DarkGray
function Send-Cmd([string]$c) {
    try {
        $pipe = New-Object System.IO.Pipes.NamedPipeClientStream('.', 'ShineTerminal', [System.IO.Pipes.PipeDirection]::InOut)
        $pipe.Connect(2000)
        $sw = New-Object System.IO.StreamWriter($pipe)
        $sw.AutoFlush = $true
        $sr = New-Object System.IO.StreamReader($pipe)
        $sw.WriteLine($c)
        $resp = $sr.ReadToEnd()
        $pipe.Close()
        return $resp
    } catch {
        return '[错误] 无法连接到浏览器, 请确认 Shine Browser 正在运行'
    }
}
while ($true) {
    $cmd = Read-Host 'shine'
    $t = $cmd.Trim()
    if ($t -eq '') { continue }
    $lc = $t.ToLower()
    if ($lc -eq 'exit') { break }
    if ($lc -eq 'clear') { Clear-Host; continue }
    $r = Send-Cmd $t
    if ($r) { Write-Host $r -ForegroundColor Green }
}
";

        private const string GameHtml = @"<!DOCTYPE html>
<html>
<head>
    <meta charset='UTF-8'>
    <style>
        * { margin: 0; padding: 0; }
        body {
            background: #1a1a2e;
            display: flex;
            flex-direction: column;
            justify-content: center;
            align-items: center;
            height: 100vh;
            font-family: Arial, sans-serif;
        }
        #gameCanvas {
            background: #0f3460;
            border-radius: 10px;
            box-shadow: 0 0 30px rgba(0,255,136,0.3);
        }
        #scoreBoard {
            color: #00ff88;
            font-size: 24px;
            margin-bottom: 15px;
            text-shadow: 0 0 10px #00ff88;
        }
        #instructions {
            color: #888;
            margin-top: 15px;
            font-size: 14px;
        }
    </style>
</head>
<body>
    <div id='scoreBoard'>得分: <span id='score'>0</span> | 最高: <span id='highScore'>0</span></div>
    <canvas id='gameCanvas' width='700' height='350'></canvas>
    <div id='instructions'>按 空格键 或 点击屏幕 跳跃</div>

    <script>
        var canvas = document.getElementById('gameCanvas');
        var ctx = canvas.getContext('2d');
        var scoreEl = document.getElementById('score');
        var highScoreEl = document.getElementById('highScore');

        var score = 0;
        var highScore = parseInt(localStorage.getItem('shineHighScore')) || 0;
        var isPlaying = false;
        var gameOver = false;
        var animId;

        highScoreEl.textContent = highScore;

        var player = {
            x: 80,
            y: 280,
            w: 35,
            h: 45,
            vy: 0,
            jumpPower: -13,
            gravity: 0.55,
            grounded: true
        };

        var obstacles = [];
        var particles = [];
        var frame = 0;
        var speed = 5;

        function drawPlayer() {
            ctx.fillStyle = '#00ff88';
            ctx.fillRect(player.x, player.y, player.w, player.h);
            ctx.fillStyle = '#fff';
            ctx.fillRect(player.x + 6, player.y + 8, 6, 6);
            ctx.fillRect(player.x + 20, player.y + 8, 6, 6);
        }

        function drawObstacle(o) {
            ctx.fillStyle = o.color;
            ctx.fillRect(o.x, o.y, o.w, o.h);
            ctx.fillStyle = 'rgba(255,255,255,0.3)';
            ctx.fillRect(o.x + 3, o.y + 3, o.w - 6, 4);
        }

        function drawParticle(p) {
            ctx.globalAlpha = p.life;
            ctx.fillStyle = p.color;
            ctx.fillRect(p.x, p.y, p.size, p.size);
            ctx.globalAlpha = 1;
        }

        function spawnParticles(x, y) {
            for (var i = 0; i < 8; i++) {
                particles.push({
                    x: x,
                    y: y,
                    vx: (Math.random() - 0.5) * 6,
                    vy: (Math.random() - 0.5) * 6,
                    size: Math.random() * 5 + 2,
                    color: ['#00ff88', '#ff0080', '#00d9ff'][Math.floor(Math.random() * 3)],
                    life: 1
                });
            }
        }

        function updateParticles() {
            for (var i = particles.length - 1; i >= 0; i--) {
                var p = particles[i];
                p.x += p.vx;
                p.y += p.vy;
                p.life -= 0.04;
                if (p.life <= 0) particles.splice(i, 1);
            }
        }

        function drawParticles() {
            for (var i = 0; i < particles.length; i++) {
                drawParticle(particles[i]);
            }
        }

        function jump() {
            if (player.grounded && isPlaying && !gameOver) {
                player.vy = player.jumpPower;
                player.grounded = false;
                spawnParticles(player.x + player.w / 2, player.y + player.h);
            }
        }

        function startGame() {
            score = 0;
            gameOver = false;
            isPlaying = true;
            obstacles = [];
            particles = [];
            player.y = 280;
            player.vy = 0;
            player.grounded = true;
            frame = 0;
            speed = 5;
            scoreEl.textContent = '0';
            if (animId) cancelAnimationFrame(animId);
            gameLoop();
        }

        function gameLoop() {
            ctx.clearRect(0, 0, canvas.width, canvas.height);

            ctx.fillStyle = '#2d2d44';
            ctx.fillRect(0, 300, canvas.width, 50);
            ctx.strokeStyle = '#00ff88';
            ctx.lineWidth = 3;
            ctx.beginPath();
            ctx.moveTo(0, 300);
            ctx.lineTo(canvas.width, 300);
            ctx.stroke();

            if (isPlaying && !gameOver) {
                frame++;
                if (frame % 90 === 0) {
                    var colors = ['#ff0080', '#00d9ff', '#ffaa00'];
                    obstacles.push({
                        x: canvas.width,
                        y: 300 - (Math.random() * 40 + 30),
                        w: 25,
                        h: Math.random() * 40 + 30,
                        color: colors[Math.floor(Math.random() * colors.length)]
                    });
                }

                for (var i = obstacles.length - 1; i >= 0; i--) {
                    obstacles[i].x -= speed;
                    if (obstacles[i].x + obstacles[i].w < 0) {
                        obstacles.splice(i, 1);
                        score++;
                        scoreEl.textContent = score;
                        if (score % 20 === 0) speed += 0.5;
                    }
                }

                player.vy += player.gravity;
                player.y += player.vy;
                if (player.y >= 280) {
                    player.y = 280;
                    player.vy = 0;
                    player.grounded = true;
                }

                for (var j = 0; j < obstacles.length; j++) {
                    var o = obstacles[j];
                    if (player.x < o.x + o.w &&
                        player.x + player.w > o.x &&
                        player.y < o.y + o.h &&
                        player.y + player.h > o.y) {
                        gameOver = true;
                        spawnParticles(player.x + player.w / 2, player.y + player.h / 2);
                        if (score > highScore) {
                            highScore = score;
                            localStorage.setItem('shineHighScore', highScore);
                            highScoreEl.textContent = highScore;
                        }
                    }
                }

                if (frame % 5 === 0 && !player.grounded) {
                    spawnParticles(player.x + player.w / 2, player.y + player.h);
                }
            }

            for (var k = 0; k < obstacles.length; k++) {
                drawObstacle(obstacles[k]);
            }

            drawParticles();
            updateParticles();
            drawPlayer();

            if (gameOver) {
                ctx.fillStyle = 'rgba(0,0,0,0.7)';
                ctx.fillRect(0, 0, canvas.width, canvas.height);
                ctx.fillStyle = '#ff0080';
                ctx.font = 'bold 48px Arial';
                ctx.textAlign = 'center';
                ctx.fillText('GAME OVER', canvas.width / 2, 150);
                ctx.fillStyle = '#fff';
                ctx.font = '24px Arial';
                ctx.fillText('得分: ' + score + '  |  最高: ' + highScore, canvas.width / 2, 200);
                ctx.fillStyle = '#00ff88';
                ctx.font = '18px Arial';
                ctx.fillText('点击或按空格重新开始', canvas.width / 2, 260);
            }

            animId = requestAnimationFrame(gameLoop);
        }

        document.addEventListener('keydown', function(e) {
            if (e.code === 'Space') {
                e.preventDefault();
                if (!isPlaying || gameOver) startGame();
                else jump();
            }
        });

        canvas.addEventListener('click', function() {
            if (!isPlaying || gameOver) startGame();
            else jump();
        });

        gameLoop();
    </script>
</body>
</html>";

        // 页面注入:名言气泡(安全模式下不注入)
        private const string QuotesScript = @"
(function() {
    var quotes = [
                '所谓无底深渊，下去也是前程万里。',
'身在井隅，心向星光；眼里有诗，自在远方。',
'万物皆有裂痕，那是光照进来的地方。',
'既然无处可逃，不如喜悦；既然没有净土，不如静心；既然没有如愿，不如释然。',
'人生的意义不在于拿一手好牌，而在于打好一副烂牌。',
'与其互为人间，不如自成宇宙。',
'种一棵树最好的时间是十年前，其次是现在。',
'你若爱，生活哪里都可爱；你若恨，生活哪里都可恨。',
'温柔半两，从容一生。',
'生活明朗，万物可爱；人间值得，未来可期。',
'知足且上进，温柔而坚定。',
'慢慢来，会好的，你又不差。',
'不要否定自己，你特别好，特别值得。',
'与其在风雨中逃避，不如在雷电中舞蹈。',
'每一步荣耀，都源自于不妥协的坚持。',
'没有人能让你输，除非你不想赢。',
'眼泪不是答案，拼搏才是选择。',
'只有回不去的过往，没有到不了的明天。',
'你只管努力，剩下的交给时间。',
'当你足够努力，幸运总会与你不期而遇。',
'半山腰总是最挤的，你得去山顶看看。',
'别让平庸的生活，耗尽你所有的向往。',
'如果没有特别幸运，那就请特别努力。',
'生活原本沉闷，但跑起来就有风。',
'遗憾归遗憾，但人不能总停留在原地。',
'凡是能让你变好的事情，过程都不会太舒服。',
'人生没有白走的路，每一步都算数。',
'熬过无人问津的日子，才能拥抱诗和远方。',
'愿你以渺小启程，以伟大结束。',
'哪怕房檐和屋梁把生活压得再低，它还是有另外一片天空的希望。',
'人不是因为没有信念而失败，而是因为不能把信念化成行动，并且坚持到底。',
'无论天空如何阴霾，太阳一直都在，不在这里，就在那里。',
'只要你还愿意努力，世界就会给你惊喜。',
'别怕，暗夜之后即是黎明。',
'所有的光鲜亮丽，背后都是苦行僧般的自律。',
'人生最遗憾的，莫过于轻易放弃了不该放弃的，固执坚持了不该坚持的。',
'与其抱怨黑暗，不如提灯前行。',
'你要成为自己的光，何必在意别人的影。',
'没有人可以回到过去，但谁都可以从现在开始。',
'你的负担将变成礼物，你受的苦将照亮你的路。',
'如果你想要驯服黑暗，就要先学会在黑暗中燃烧。',
'真正的强大，不是原谅别人，而是放过自己。',
'世界以痛吻我，我要报之以歌。',
'即使翅膀折断了，心也要飞翔。',
'命运不会辜负每一个用力奔跑的人。',
'你有多努力，就有多特殊。',
'人之所以能，是因为相信能。',
'乾坤未定，你我皆是黑马。',
'只有极致的拼搏，才能配得上极致的风景。',
'别在该拼搏的年纪，选择安逸。',
'既然选择了远方，便只顾风雨兼程。',
'没有一颗心，会因为追求梦想而受伤。',
'每一个优秀的人，都有一段沉默的时光。',
'未来的你，一定会感谢现在拼命的自己。',
'别让未来的你，讨厌现在的自己。',
'与其担心未来，不如现在好好努力。',
'不要等待机会，而要创造机会。',
'生活就像海洋，只有意志坚强的人，才能到达彼岸。',
'宝剑锋从磨砺出，梅花香自苦寒来。',
'天行健，君子以自强不息。',
'千淘万漉虽辛苦，吹尽狂沙始到金。',
'长风破浪会有时，直挂云帆济沧海。',
'老骥伏枥，志在千里；烈士暮年，壮心不已。',
'盛年不重来，一日难再晨；及时当勉励，岁月不待人。',
'博观而约取，厚积而薄发。',
'不积跬步，无以至千里；不积小流，无以成江海。',
'锲而舍之，朽木不折；锲而不舍，金石可镂。',
'路漫漫其修远兮，吾将上下而求索。',
'亦余心之所善兮，虽九死其犹未悔。',
'黄沙百战穿金甲，不破楼兰终不还。',
'天生我材必有用，千金散尽还复来。',
'山重水复疑无路，柳暗花明又一村。',
'沉舟侧畔千帆过，病树前头万木春。',
'会当凌绝顶，一览众山小。',
'欲穷千里目，更上一层楼。',
'不畏浮云遮望眼，自缘身在最高层。',
'问渠那得清如许？为有源头活水来。',
'纸上得来终觉浅，绝知此事要躬行。',
'梅须逊雪三分白，雪却输梅一段香。',
'不要人夸好颜色，只留清气满乾坤。',
'千磨万击还坚劲，任尔东西南北风。',
'粉身碎骨浑不怕，要留清白在人间。',
'人生自古谁无死？留取丹心照汗青。',
'位卑未敢忘忧国，事定犹须待阖棺。',
'先天下之忧而忧，后天下之乐而乐。',
'天下兴亡，匹夫有责。',
'为天地立心，为生民立命，为往圣继绝学，为万世开太平。',
'穷则独善其身，达则兼济天下。',
'君子坦荡荡，小人长戚戚。',
'己所不欲，勿施于人。',
'三人行，必有我师焉；择其善者而从之，其不善者而改之。',
'学而不思则罔，思而不学则殆。',
'知之为知之，不知为不知，是知也。',
'欲速则不达，见小利则大事不成。',
'工欲善其事，必先利其器。',
'良药苦口利于病，忠言逆耳利于行。',
'勿以恶小而为之，勿以善小而不为。',
'静以修身，俭以养德；非淡泊无以明志，非宁静无以致远。',
'志当存高远。',
'大丈夫宁可玉碎，不能瓦全。',
'精诚所至，金石为开。',
'世上无难事，只怕有心人。',
'只要功夫深，铁杵磨成针。',
'滴水穿石，非一日之功；冰冻三尺，非一日之寒。',
'吃得苦中苦，方为人上人。',
'失败是成功之母。',
'谦虚使人进步，骄傲使人落后。',
'业精于勤，荒于嬉；行成于思，毁于随。',
'书山有路勤为径，学海无涯苦作舟。',
'读书破万卷，下笔如有神。',
'腹有诗书气自华，读书万卷始通神。',
'三更灯火五更鸡，正是男儿读书时。',
'少年易老学难成，一寸光阴不可轻。',
'劝君莫惜金缕衣，劝君惜取少年时。',
'花开堪折直须折，莫待无花空折枝。',
'莫等闲，白了少年头，空悲切。',
'少壮不努力，老大徒伤悲。',
'人生百年几今日，今日不为真可惜。',
'昨日之日不可留，今日之日多烦忧。',
'明日复明日，明日何其多；我生待明日，万事成蹉跎。',
'行到水穷处，坐看云起时。',
'宠辱不惊，看庭前花开花落；去留无意，望天上云卷云舒。',
'心安即是归处。',
'一念放下，万般自在。',
'随缘不变，不变随缘。',
'万物静观皆自得，四时佳兴与人同。',
'春有百花秋有月，夏有凉风冬有雪；若无闲事挂心头，便是人间好时节。',
'心中若有桃花源，何处不是水云间。',
'心简单，世界就简单，幸福才会生长。',
'你简单，世界就是童话；你复杂，世界就是迷宫。',
'知足常乐，终身不辱；知止常止，终身不耻。',
'幸福不是拥有的多，而是计较的少。',
'人之所以痛苦，在于追求错误的东西。',
'生气，是拿别人的错误惩罚自己。',
'一念嗔心起，百万障门开。',
'静坐常思己过，闲谈莫论人非。',
'是非审之于己，毁誉听之于人，得失安之于数。',
'尽人事，听天命。',
'谋事在人，成事在天。',
'但行好事，莫问前程。',
'只管耕耘，不问收获。',
'因上努力，果上随缘。',
'一切都是最好的安排。',
'塞翁失马，焉知非福。',
'失之东隅，收之桑榆。',
'当你紧握双手，里面什么也没有；当你打开双手，世界就在你手中。',
'舍得，舍得，有舍才有得。',
'小舍小得，大舍大得，不舍不得。',
'放得下，才能拿得起。',
'退一步，海阔天空；忍一时，风平浪静。',
'吃亏是福。',
'难得糊涂。',
'大智若愚，大巧若拙。',
'水深则流缓，人贵则语迟。',
'静水流深，智者无言。',
'桃李不言，下自成蹊。',
'厚德载物，雅量容人。',
'海纳百川，有容乃大；壁立千仞，无欲则刚。',
'上善若水，水善利万物而不争。',
'夫唯不争，故天下莫能与之争。',
'不争，乃大争。',
'柔弱胜刚强。',
'天下难事，必作于易；天下大事，必作于细。',
'合抱之木，生于毫末；九层之台，起于累土；千里之行，始于足下。',
'知人者智，自知者明；胜人者有力，自胜者强。',
'知足者富，强行者有志。',
'大直若屈，大巧若拙，大辩若讷。',
'信言不美，美言不信；善者不辩，辩者不善。',
'光而不耀。',
'功成弗居。',
'为而不恃，长而不宰。',
'生而不有，为而不恃。',
'既以为人，己愈有；既以与人，己愈多。',
'天道无亲，常与善人。',
'善行无辙迹。',
'大方无隅，大器晚成，大音希声，大象无形。',
'道可道，非常道；名可名，非常名。',
'人法地，地法天，天法道，道法自然。',
'顺其自然。',
'无为而治。',
'无为而无不为。',
'少则得，多则惑。',
'五色令人目盲，五音令人耳聋。',
'甚爱必大费，多藏必厚亡。',
'祸莫大于不知足，咎莫大于欲得。',
'知足不辱，知止不殆。',
'见素抱朴，少私寡欲。',
'绝学无忧。',
'返璞归真。',
'复归于婴儿。',
'致虚极，守静笃。',
'静为躁君。',
'重为轻根，静为躁君。',
'轻则失根，躁则失君。',
'天下之至柔，驰骋天下之至坚。',
'天下莫柔弱于水，而攻坚强者莫之能胜。',
'弱之胜强，柔之胜刚。',
'曲则全，枉则直；洼则盈，敝则新。',
'是以圣人终不为大，故能成其大。',
'夫唯不盈，故能蔽而新成。',
'知其荣，守其辱，为天下谷。',
'知其白，守其黑，为天下式。',
'和其光，同其尘。',
'挫其锐，解其纷。',
'为学日益，为道日损；损之又损，以至于无为。',
'学不学，复众人之所过。',
'圣人无常心，以百姓心为心。',
'善者吾善之，不善者吾亦善之，德善。',
'信者吾信之，不信者吾亦信之，德信。',
'圣人在天下，歙歙焉，为天下浑其心。',
'以正治国，以奇用兵，以无事取天下。',
'治大国若烹小鲜。',
'其政闷闷，其民淳淳；其政察察，其民缺缺。',
'祸兮福之所倚，福兮祸之所伏。',
'正复为奇，善复为妖。',
'民之迷，其日固久。',
'是以圣人方而不割，廉而不刿，直而不肆，光而不耀。',
'图难于其易，为大于其细。',
'轻诺必寡信，多易必多难。',
'夫轻诺必寡信，多易必多难。',
'慎终如始，则无败事。',
'民之从事，常于几成而败之。',
'欲不欲，不贵难得之货；学不学，复众人之所过。',
'是以圣人欲不欲，不贵难得之货；学不学，复众人之所过。',
'能辅万物之自然，而弗能为。',
'以辅万物之自然，而不敢为。',
'我无为而民自化，我好静而民自正，我无事而民自富，我无欲而民自朴。',
'甘其食，美其服，安其居，乐其俗。',
'小国寡民，鸡犬之声相闻，民至老死不相往来。',
'信不足焉，有不信焉。',
'悠兮其贵言，功成事遂，百姓皆谓我自然。',
'太上，不知有之；其次，亲而誉之；其次，畏之；其次，侮之。',
'大道废，有仁义；智慧出，有大伪；六亲不和，有孝慈；国家昏乱，有忠臣。',
'绝圣弃智，民利百倍；绝仁弃义，民复孝慈；绝巧弃利，盗贼无有。',
'不尚贤，使民不争；不贵难得之货，使民不为盗；不见可欲，使民心不乱。',
'虚其心，实其腹；弱其志，强其骨。',
'常使民无知无欲，使夫智者不敢为也。',
'为无为，则无不治。',
'道常无为而无不为。',
'侯王若能守之，万物将自化。',
'化而欲作，吾将镇之以无名之朴。',
'无名之朴，夫亦将无欲；不欲以静，天下将自正。',
'道生一，一生二，二生三，三生万物。',
'万物负阴而抱阳，冲气以为和。',
'反者道之动，弱者道之用。',
'天下万物生于有，有生于无。',
'有无相生，难易相成，长短相形，高下相倾，音声相和，前后相随。',
'恒也。',
'是以圣人处无为之事，行不言之教。',
'万物作焉而不辞，生而不有，为而不恃，功成而弗居。',
'夫唯弗居，是以不去。',
'不贵其师，不爱其资，虽智大迷。',
'知其要者，一言而终；不知其要，流散无穷。',
'言有宗，事有君。',
'吾言甚易知，甚易行。',
'天下莫能知，莫能行。',
'言有宗，事有君；夫唯无知，是以不我知。',
'知我者希，则我者贵。',
'是以圣人被褐怀玉。',
'和大怨，必有馀怨，安可以为善？',
'是以圣人执左契，而不责于人。',
'有德司契，无德司彻。',
'天道无亲，常与善人。',
'小善如涓流，终汇成江海；大善似无言，润物细无声。',
'善良是一种选择，而不是一种本能。',
'你付出什么，就会得到什么；你给予什么，就会收获什么。',
'爱出者爱返，福往者福来。',
'赠人玫瑰，手有余香。',
'与人方便，自己方便。',
'己欲立而立人，己欲达而达人。',
'老吾老以及人之老，幼吾幼以及人之幼。',
'爱人者，人恒爱之；敬人者，人恒敬之。',
'得道者多助，失道者寡助。',
'天时不如地利，地利不如人和。',
'上下同欲者胜。',
'人心齐，泰山移。',
'众人拾柴火焰高。',
'独行快，众行远。',
'一个人可以走得很快，但一群人才能走得更远。',
'没有人是一座孤岛。',
'没有人是自成一体、与世隔绝的孤岛，每一个人都是广袤大陆的一部分。',
'不要问丧钟为谁而鸣，它就是为你而鸣。',
'凡是拯救了一个生命，就等于拯救了整个世界。',
'勿以善小而不为。',
'积善之家，必有余庆；积不善之家，必有余殃。',
'善有善报，恶有恶报；不是不报，时候未到。',
'善恶终有报，天道好轮回；不信抬头看，苍天饶过谁。',
'举头三尺有神明。',
'人在做，天在看。',
'若要人不知，除非己莫为。',
'纸包不住火。',
'路遥知马力，日久见人心。',
'画虎画皮难画骨，知人知面不知心。',
'逢人且说三分话，未可全抛一片心。',
'害人之心不可有，防人之心不可无。',
'宁可得罪君子，不可得罪小人。',
'君子之交淡如水，小人之交甘若醴。',
'君子和而不同，小人同而不和。',
'君子周而不比，小人比而不周。',
'君子喻于义，小人喻于利。',
'君子求诸己，小人求诸人。',
'君子泰而不骄，小人骄而不泰。',
'君子坦荡荡，小人长戚戚。',
'君子成人之美，不成人之恶；小人反是。',
'君子欲讷于言而敏于行。',
'古之学者为己，今之学者为人。',
'不患人之不己知，患不知人也。',
'不患无位，患所以立；不患莫己知，求为可知也。',
'不怨天，不尤人；下学而上达。',
'知其不可而为之。',
'往者不可谏，来者犹可追。',
'逝者如斯夫，不舍昼夜。',
'后生可畏，焉知来者之不如今也。',
'三军可夺帅也，匹夫不可夺志也。',
'岁寒，然后知松柏之后凋也。',
'道不同，不相为谋。',
'道不行，乘桴浮于海。',
'饭疏食饮水，曲肱而枕之，乐亦在其中矣；不义而富且贵，于我如浮云。',
'富与贵，是人之所欲也；不以其道得之，不处也。贫与贱，是人之所恶也；不以其道去之，不去也。',
'贫而无谄，富而无骄。',
'可也，未若贫而乐，富而好礼者也。',
'不义而富且贵，于我如浮云。',
'士志于道，而耻恶衣恶食者，未足与议也。',
'士不可以不弘毅，任重而道远。',
'仁以为己任，不亦重乎？死而后已，不亦远乎？',
'志士仁人，无求生以害仁，有杀身以成仁。',
'当仁不让于师。',
'见义不为，无勇也。',
'见贤思齐焉，见不贤而内自省也。',
'三人行，必有我师焉；择其善者而从之，其不善者而改之。',
'敏而好学，不耻下问。',
'知之为知之，不知为不知，是知也。',
'学而不思则罔，思而不学则殆。',
'学而时习之，不亦说乎？',
'温故而知新，可以为师矣。',
'学而不厌，诲人不倦。',
'发愤忘食，乐以忘忧，不知老之将至云尔。',
'我非生而知之者，好古，敏以求之者也。',
'吾尝终日不食，终夜不寝，以思，无益，不如学也。',
'饱食终日，无所用心，难矣哉！',
'工欲善其事，必先利其器。',
'人无远虑，必有近忧。',
'凡事豫则立，不豫则废。',
'言必信，行必果。',
'人而无信，不知其可也。',
'民无信不立。',
'信近于义，言可复也。',
'恭而无礼则劳，慎而无礼则葸，勇而无礼则乱，直而无礼则绞。',
'礼之用，和为贵。',
'不学礼，无以立。',
'非礼勿视，非礼勿听，非礼勿言，非礼勿动。',
'己所不欲，勿施于人。',
'己欲立而立人，己欲达而达人。',
'夫子之道，忠恕而已矣。',
'其恕乎！己所不欲，勿施于人。',
'以直报怨，以德报德。',
'何以报德？以直报怨，以德报德。',
'爱之欲其生，恶之欲其死，既欲其生，又欲其死，是惑也。',
'不迁怒，不贰过。',
'有则改之，无则加勉。',
'过而不改，是谓过矣。',
'小人之过也必文。',
'君子之过也，如日月之食焉；过也，人皆见之；更也，人皆仰之。',
'吾日三省吾身：为人谋而不忠乎？与朋友交而不信乎？传不习乎？',
'见善如不及，见不善如探汤。',
'躬自厚而薄责于人，则远怨矣。',
'群居终日，言不及义，好行小慧，难矣哉！',
'道听而途说，德之弃也。',
'古者言之不出，耻躬之不逮也。',
'君子耻其言而过其行。',
'先行其言而后从之。',
'讷于言而敏于行。',
'巧言令色，鲜矣仁。',
'刚、毅、木、讷，近仁。',
'有德者必有言，有言者不必有德；仁者必有勇，勇者不必有仁。',
    ];
    var p = document.createElement('p');
    p.textContent = quotes[Math.floor(Math.random() * quotes.length)];
    p.style.cssText = 'position:fixed;bottom:10px;right:10px;background:#00ff88;color:#000;padding:8px 16px;border-radius:20px;font-family:Arial;font-size:14px;z-index:999999;box-shadow:0 4px 12px rgba(0,0,0,0.3);max-width:300px;text-align:center;';
    document.body.appendChild(p);
    setInterval(function() {
        p.textContent = quotes[Math.floor(Math.random() * quotes.length)];
    }, 60000);
})();
";
    }

    // ===================== 数据模型 =====================
    public class BrowserTab
    {
        public int Id { get; set; }
        public string Title { get; set; } = "新标签";
        public string Url { get; set; } = "";
        public bool IsInternalPage { get; set; }
        public bool Ready { get; set; }
        public string? PendingUrl { get; set; }
        public WebView2? WebView { get; set; }
    }

    public class Settings
    {
        public string HomeUrl { get; set; } = "https://www.bing.com";
        public string SearchEngine { get; set; } = "bing";
        public string DownloadPath { get; set; } = "";
        public bool OpenHomeOnStart { get; set; } = true;
        public bool DarkMode { get; set; } = false;
        public string CustomPageName { get; set; } = "custom";
        public string CustomPageHtml { get; set; } = "";
        // 开发者密码, 可在 settings.json 中修改
        public string DevPassword { get; set; } = "awa1234";
        // 插件默认全部启用, 只有在此列表中的被禁用
        public List<string> DisabledPlugins { get; set; } = new List<string>();
    }

    public class PluginInfo
    {
        public string Name { get; set; } = "";
        public string Version { get; set; } = "1.0";
        public string Description { get; set; } = "";
        public string Author { get; set; } = "";
        public bool Enabled { get; set; } = true;
        public string InjectScript { get; set; } = "";
    }
}
