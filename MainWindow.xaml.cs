using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;

namespace SimpleBrowser
{
    public partial class MainWindow : Window
    {
        private string _downloadFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        private bool _webViewInitialized = false;
        private string _homeUrl = "https://www.bing.com";
        private string _searchEngine = "bing";
        private Settings _settings = new Settings();

        private List<TabInfo> _tabs = new List<TabInfo>();
        private int _tabIdCounter = 0;
        private TabInfo? _currentTab;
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
        }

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

            if (!Directory.Exists(pluginsDir))
            {
                Directory.CreateDirectory(pluginsDir);
                CreateSamplePlugin(pluginsDir);
            }

            foreach (string pluginFolder in Directory.GetDirectories(pluginsDir))
            {
                string manifestPath = Path.Combine(pluginFolder, "manifest.json");
                if (File.Exists(manifestPath))
                {
                    try
                    {
                        string json = File.ReadAllText(manifestPath);
                        var plugin = JsonSerializer.Deserialize<PluginInfo>(json);
                        if (plugin != null)
                        {
                            plugin.Name = Path.GetFileName(pluginFolder);
                            if (_settings.EnabledPlugins.Contains(plugin.Name) || _settings.EnabledPlugins.Count == 0)
                            {
                                plugin.Enabled = true;
                            }
                            else
                            {
                                plugin.Enabled = false;
                            }
                            plugins.Add(plugin);
                        }
                    }
                    catch { }
                }
            }
            return plugins;
        }

        private void CreateSamplePlugin(string pluginsDir)
        {
            string samplePluginDir = Path.Combine(pluginsDir, "SamplePlugin");
            Directory.CreateDirectory(samplePluginDir);

            var manifest = new PluginInfo
            {
                Name = "SamplePlugin",
                Version = "1.0",
                Description = "示例插件 - 在页面右下角显示自定义文字",
                Author = "OrwtreeApps",
                InjectScript = @"
                    (function() {
                        var info = document.createElement('div');
                        info.textContent = '插件已加载: SamplePlugin v1.0';
                        info.style.cssText = 'position:fixed;bottom:50px;right:10px;background:#ff6b6b;color:#fff;padding:8px 16px;border-radius:20px;font-family:Arial;font-size:12px;z-index:999998;';
                        document.body.appendChild(info);
                    })();
                "
            };

            string manifestJson = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(Path.Combine(samplePluginDir, "manifest.json"), manifestJson);
        }

        private string GetPluginScripts()
        {
            var scripts = new List<string>();
            var plugins = LoadPlugins();

            foreach (var plugin in plugins)
            {
                if (plugin.Enabled && !string.IsNullOrEmpty(plugin.InjectScript))
                {
                    scripts.Add(plugin.InjectScript);
                }
            }

            if (scripts.Count > 0)
            {
                return string.Join("\n", scripts);
            }
            return "";
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (_webViewInitialized) return;
            _webViewInitialized = true;

            try
            {
                UpdateStatusText("正在初始化...");

                var environment = await CoreWebView2Environment.CreateAsync();
                await WebView.EnsureCoreWebView2Async(environment);

                WebView.CoreWebView2.Settings.IsScriptEnabled = true;
                WebView.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = true;
                WebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
                WebView.CoreWebView2.Settings.AreDevToolsEnabled = true;
                WebView.CoreWebView2.Settings.IsGeneralAutofillEnabled = false;
                WebView.CoreWebView2.Settings.IsPasswordAutosaveEnabled = false;

                string newUserAgent = WebView.CoreWebView2.Settings.UserAgent.Replace("Microsoft", "Chrome").Replace("Edg", "Chrome");
                WebView.CoreWebView2.Settings.UserAgent = newUserAgent;

                WebView.CoreWebView2.DownloadStarting += CoreWebView2_DownloadStarting;
                WebView.CoreWebView2.NavigationCompleted += CoreWebView2_NavigationCompleted;
                WebView.CoreWebView2.SourceChanged += CoreWebView2_SourceChanged;
                WebView.CoreWebView2.NewWindowRequested += CoreWebView2_NewWindowRequested;
                WebView.CoreWebView2.ProcessFailed += CoreWebView2_ProcessFailed;
                
                if (!_safeMode)
                {
                    WebView.CoreWebView2.DOMContentLoaded += CoreWebView2_DOMContentLoaded;
                }

                CreateNewTab(_homeUrl);

                UpdateStatusText("就绪");
            }
            catch (Exception ex)
            {
                UpdateStatusText($"初始化失败: {ex.Message}");
                MessageBox.Show($"WebView2 初始化失败: {ex.Message}\n\n请确保已安装 WebView2 运行时。",
                    "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CreateNewTab(string url)
        {
            if (_currentTab != null)
            {
                _currentTab.Url = WebView.CoreWebView2?.Source ?? _currentTab.Url;
            }

            var tab = new TabInfo
            {
                Id = _tabIdCounter++,
                Title = "新标签",
                Url = url ?? _homeUrl
            };
            _tabs.Add(tab);
            _currentTab = tab;
            UpdateTabList();
            TabList.SelectedItem = TabList.Items.Cast<TabInfo>().FirstOrDefault(t => t.Id == tab.Id);

            if (WebView.CoreWebView2 != null && !string.IsNullOrEmpty(url))
            {
                try
                {
                    WebView.CoreWebView2.Navigate(url);
                }
                catch { }
            }
        }

        private void UpdateTabList()
        {
            TabList.ItemsSource = null;
            TabList.ItemsSource = _tabs;
        }

        private void TabList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TabList.SelectedItem is TabInfo selectedTab)
            {
                if (_currentTab != null && WebView.CoreWebView2 != null)
                {
                    _currentTab.Url = WebView.CoreWebView2.Source;
                }

                _currentTab = selectedTab;

                if (WebView.CoreWebView2 != null && !string.IsNullOrEmpty(selectedTab.Url))
                {
                    try
                    {
                        WebView.CoreWebView2.Navigate(selectedTab.Url);
                    }
                    catch { }
                }
            }
        }

        private void CloseTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is int tabId)
            {
                var tabToRemove = _tabs.FirstOrDefault(t => t.Id == tabId);
                if (tabToRemove != null)
                {
                    _tabs.Remove(tabToRemove);

                    if (_tabs.Count == 0)
                    {
                        CreateNewTab(_homeUrl);
                    }
                    else if (_currentTab?.Id == tabId)
                    {
                        _currentTab = _tabs.LastOrDefault();
                        TabList.SelectedItem = _currentTab;
                        if (WebView.CoreWebView2 != null && !string.IsNullOrEmpty(_currentTab?.Url))
                        {
                            try
                            {
                                WebView.CoreWebView2.Navigate(_currentTab.Url);
                            }
                            catch { }
                        }
                    }

                    UpdateTabList();
                }
            }
        }

        private void NewTab_Click(object sender, RoutedEventArgs e)
        {
            CreateNewTab(_homeUrl);
        }

        private void UpdateStatusText(string text)
        {
            if (Dispatcher.CheckAccess())
            {
                StatusText.Text = text;
            }
            else
            {
                Dispatcher.Invoke(() => StatusText.Text = text);
            }
        }

        private void UpdateAddressBarText(string text)
        {
            if (Dispatcher.CheckAccess())
            {
                AddressBar.Text = text;
            }
            else
            {
                Dispatcher.Invoke(() => AddressBar.Text = text);
            }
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

        private void CoreWebView2_SourceChanged(object? sender, CoreWebView2SourceChangedEventArgs e)
        {
            if (WebView.CoreWebView2 != null)
            {
                string source = WebView.CoreWebView2.Source;
                UpdateAddressBarText(source);

                if (_currentTab != null)
                {
                    _currentTab.Url = source;

                    string title = WebView.CoreWebView2.DocumentTitle;
                    if (!string.IsNullOrEmpty(title))
                    {
                        Dispatcher.Invoke(() =>
                        {
                            _currentTab.Title = title;
                            UpdateTabList();
                        });
                    }
                }
            }
        }

        private void CoreWebView2_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (e.IsSuccess)
            {
                UpdateStatusText("加载完成");
                UpdateNavButtons(WebView.CanGoBack, WebView.CanGoForward);

                if (_currentTab != null && WebView.CoreWebView2 != null)
                {
                    string title = WebView.CoreWebView2.DocumentTitle;
                    if (!string.IsNullOrEmpty(title))
                    {
                        _currentTab.Title = title;
                        UpdateTabList();
                    }
                }
            }
            else
            {
                UpdateStatusText($"加载失败: {e.WebErrorStatus}");
            }
        }

        private void CoreWebView2_DownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
        {
            string fileName = System.IO.Path.GetFileName(e.DownloadOperation.ResultFilePath);

            Dispatcher.Invoke(() =>
            {
                DownloadStatus.Text = $"下载: {fileName}";
            });

            e.DownloadOperation.StateChanged += (s, args) =>
            {
                Dispatcher.Invoke(() =>
                {
                    var downloadState = e.DownloadOperation.State;
                    if (downloadState == CoreWebView2DownloadState.Completed)
                    {
                        DownloadStatus.Text = $"已下载: {fileName}";
                    }
                    else if (downloadState == CoreWebView2DownloadState.InProgress)
                    {
                        DownloadStatus.Text = $"下载中: {fileName}";
                    }
                    else if (downloadState == CoreWebView2DownloadState.Interrupted)
                    {
                        DownloadStatus.Text = "下载中断";
                    }
                });
            };
        }

        private string GetSearchUrl(string query)
        {
            return _searchEngine switch
            {
                "baidu" => $"https://www.baidu.com/s?wd={Uri.EscapeDataString(query)}",
                "google" => $"https://www.google.cn/search?q={Uri.EscapeDataString(query)}",
                _ => $"https://www.bing.com/search?q={Uri.EscapeDataString(query)}"
            };
        }

        private void CoreWebView2_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            e.Handled = true;
            if (!string.IsNullOrEmpty(e.Uri))
            {
                NavigateToUrl(e.Uri);
            }
        }

        private void CoreWebView2_ProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
        {
            UpdateStatusText("浏览器进程崩溃，正在重新初始化...");
            _webViewInitialized = false;
            Task.Run(async () =>
            {
                await Task.Delay(500);
                Dispatcher.Invoke(() => MainWindow_Loaded(this, new RoutedEventArgs()));
            });
        }

        private void CoreWebView2_DOMContentLoaded(object? sender, CoreWebView2DOMContentLoadedEventArgs e)
        {
            string script = @"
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
            
            string pluginScripts = GetPluginScripts();
            if (!string.IsNullOrEmpty(pluginScripts))
            {
                script = script.Replace("})();", "})();\n" + pluginScripts);
            }
            
            WebView.CoreWebView2.ExecuteScriptAsync(script);
        }

        private void NavigateToUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url) || WebView.CoreWebView2 == null) return;

            string trimmedUrl = url.Trim();

            if (trimmedUrl.StartsWith("safe://"))
            {
                _safeMode = true;
                if (!WebView.CoreWebView2.Source.StartsWith("data:text/html"))
                {
                    string safeHtml = @"<!DOCTYPE html>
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
            backdrop-filter: blur(10px);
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
                    WebView.CoreWebView2.NavigateToString(safeHtml);
                    UpdateStatusText("安全模式已启动");
                }
                return;
            }
            
            if (trimmedUrl.StartsWith("default://") || (trimmedUrl.StartsWith("shine://") && trimmedUrl.Replace("shine://","").Trim() == "default"))
            {
                _safeMode = false;
                string defaultHtml = @"<!DOCTYPE html>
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
            backdrop-filter: blur(10px);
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
                WebView.CoreWebView2.NavigateToString(defaultHtml);
                UpdateStatusText("已切换到原版模式");
                return;
            }
            
            if (trimmedUrl.Replace("shine://","").Trim() == "plugins")
            {
                var plugins = LoadPlugins();
                var pluginListHtml = new System.Text.StringBuilder();
                pluginListHtml.Append(@"<!DOCTYPE html>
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
                    pluginListHtml.Append("<p style='text-align:center;color:#888;'>暂无插件</p>");
                }
                else
                {
                    foreach (var plugin in plugins)
                    {
                        string status = plugin.Enabled ? "<span class='enabled'>已启用</span>" : "<span class='disabled'>已禁用</span>";
                        pluginListHtml.Append($@"
                        <div class='plugin'>
                            <h3>{System.Web.HttpUtility.HtmlEncode(plugin.Name)} {status}</h3>
                            <p>{System.Web.HttpUtility.HtmlEncode(plugin.Description)}</p>
                            <p class='author'>版本: {plugin.Version} | 作者: {System.Web.HttpUtility.HtmlEncode(plugin.Author)}</p>
                        </div>");
                    }
                }
                
                pluginListHtml.Append(@"
        <div class='tip'>
            插件目录: %APPDATA%\OrwtreeApps\Shine\plugins<br>
            每个插件是一个文件夹，包含 manifest.json 文件
        </div>
    </div>
</body>
</html>");
                WebView.CoreWebView2.NavigateToString(pluginListHtml.ToString());
                UpdateStatusText("插件列表");
                return;
            }
            
            if (_safeMode)
            {
                bool isAllowed = trimmedUrl.EndsWith(".com", StringComparison.OrdinalIgnoreCase) ||
                                 trimmedUrl.EndsWith(".cn", StringComparison.OrdinalIgnoreCase) ||
                                 trimmedUrl.StartsWith("data:text/html") ||
                                 trimmedUrl.StartsWith("about:blank");
                
                if (!isAllowed)
                {
                    string blockedHtml = @"<!DOCTYPE html>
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
        <h1>安全模式已禁用</h1>
        <div class='info'>该网站已被安全模式拦截<br>仅允许访问 .com 和 .cn 结尾的网站</div>
    </div>
</body>
</html>";
                    WebView.CoreWebView2.NavigateToString(blockedHtml);
                    UpdateStatusText("安全模式已禁用：仅允许 .com/.cn 域名");
                    return;
                }
            }
            
            if (trimmedUrl.StartsWith("shine://"))
            {
                string path = trimmedUrl.Replace("shine://", "").Trim();
                if (string.IsNullOrEmpty(path) || path == "home")
                {
                    string home = _homeUrl;
                    if (string.IsNullOrEmpty(home)) home = "https://www.bing.com";
                    try
                    {
                        UpdateStatusText("加载中...");
                        WebView.CoreWebView2.Navigate(home);
                    }
                    catch (Exception ex)
                    {
                        UpdateStatusText($"导航失败: {ex.Message}");
                    }
                    return;
                }
                else if (path == "settings")
                {
                    Dispatcher.Invoke(() => SettingsButton_Click(new object(), new RoutedEventArgs()));
                    return;
                }
                else if (path == "safe")
                {
                    _safeMode = true;
                    string safeHtml = @"<!DOCTYPE html>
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
            backdrop-filter: blur(10px);
        }
        h1 { font-size: 48px; margin-bottom: 10px; color: #00ff88; }
        .status { font-size: 20px; opacity: 0.9; margin-top: 10px; }
        .info { font-size: 14px; opacity: 0.7; margin-top: 20px; }
    </style>
</head>
<body>
    <div class='container'>
        <h1>安全模式</h1>
        <div class='status'>已启动</div>
        <div class='info'>名言显示已禁用<br>自定义页面保持可用</div>
    </div>
</body>
</html>";
                    WebView.CoreWebView2.NavigateToString(safeHtml);
                    UpdateStatusText("安全模式已启动");
                    return;
                }
                else if (path == "dev")
                {
                    Dispatcher.Invoke(() =>
                    {
                        var passwordBox = new System.Windows.Controls.PasswordBox();
                        passwordBox.Width = 200;
                        passwordBox.Margin = new Thickness(0, 10, 0, 10);

                        var panel = new StackPanel();
                        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = "请输入开发者密码:", Margin = new Thickness(0, 0, 0, 5) });
                        panel.Children.Add(passwordBox);

                        var dialog = new Window
                        {
                            Title = "开发者模式",
                            Content = panel,
                            Width = 280,
                            Height = 150,
                            WindowStartupLocation = WindowStartupLocation.CenterScreen,
                            ResizeMode = ResizeMode.NoResize
                        };

                        var okButton = new System.Windows.Controls.Button { Content = "确定", Width = 80, Margin = new Thickness(0, 10, 0, 0) };
                        okButton.Click += (s, e) => { dialog.DialogResult = true; };
                        panel.Children.Add(okButton);

                        if (dialog.ShowDialog() == true)
                        {
                            if (passwordBox.Password == "awa1234")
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
                    return;
                }
                else if (path == "chrome")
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
            backdrop-filter: blur(10px);
        }}
        h1 {{
            font-size: 48px;
            margin-bottom: 10px;
        }}
        .version {{
            font-size: 24px;
            opacity: 0.9;
        }}
        .label {{
            font-size: 14px;
            opacity: 0.7;
            margin-top: 20px;
        }}
    </style>
</head>
<body>
    <div class='container'>
        <h1>Chrome Version</h1>
        <div class='version'>{version}</div>
    </div>
</body>
</html>";
                        WebView.CoreWebView2.NavigateToString(html);
                    }
                    catch (Exception ex)
                    {
                        UpdateStatusText($"获取版本失败: {ex.Message}");
                    }
                    return;
                }
                else if (!string.IsNullOrEmpty(_settings.CustomPageName) && path == _settings.CustomPageName)
                {
                    if (!string.IsNullOrEmpty(_settings.CustomPageHtml))
                    {
                        try
                        {
                            UpdateStatusText("加载中...");
                            WebView.CoreWebView2.NavigateToString(_settings.CustomPageHtml);
                        }
                        catch (Exception ex)
                        {
                            UpdateStatusText($"导航失败: {ex.Message}");
                        }
                    }
                    else
                    {
                        UpdateStatusText("自定义页面内容未设置");
                    }
                    return;
                }
                else if (path == "game")
                {
                    try
                    {
                        UpdateStatusText("加载中...");
                        string gameHtml = @"<!DOCTYPE html>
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
                        WebView.CoreWebView2.NavigateToString(gameHtml);
                    }
                    catch (Exception ex)
                    {
                        UpdateStatusText($"导航失败: {ex.Message}");
                    }
                    return;
                }
                else
                {
                    try
                    {
                        UpdateStatusText("加载中...");
                        WebView.CoreWebView2.NavigateToString("<html><body style='font-family:Arial;padding:40px;text-align:center;background:#f5f5f5'><h1>Shine Protocol</h1><p>Command: <b>" + path + "</b></p></body></html>");
                    }
                    catch (Exception ex)
                    {
                        UpdateStatusText($"导航失败: {ex.Message}");
                    }
                    return;
                }
            }
            else if (trimmedUrl.StartsWith("file://"))
            {
            }
            else if (!trimmedUrl.StartsWith("http://") && !trimmedUrl.StartsWith("https://"))
            {
                if (trimmedUrl.Contains(".") && !trimmedUrl.Contains(" "))
                {
                    trimmedUrl = "https://" + trimmedUrl;
                }
                else
                {
                    trimmedUrl = GetSearchUrl(trimmedUrl);
                }
            }

            try
            {
                UpdateStatusText("加载中...");
                WebView.CoreWebView2.Navigate(trimmedUrl);
            }
            catch (Exception ex)
            {
                UpdateStatusText($"导航失败: {ex.Message}");
            }
        }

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
            if (WebView.CanGoBack)
            {
                WebView.GoBack();
            }
        }

        private void ForwardButton_Click(object sender, RoutedEventArgs e)
        {
            if (WebView.CanGoForward)
            {
                WebView.GoForward();
            }
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            WebView.Reload();
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            NavigateToUrl(_homeUrl);
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            var settingsWindow = new SettingsWindow(_settings, _devMode);
            settingsWindow.Owner = this;
            if (settingsWindow.ShowDialog() == true)
            {
                _settings = settingsWindow.GetSettings();
                _homeUrl = _settings.HomeUrl;
                _searchEngine = _settings.SearchEngine;
                _downloadFolder = _settings.DownloadPath;
                SaveSettings();
            }
        }
    }

    public class TabInfo
    {
        public int Id { get; set; }
        public string Title { get; set; } = "新标签";
        public string Url { get; set; } = "";
    }

    public class Settings
    {
        public string HomeUrl { get; set; } = "https://www.bing.com";
        public string SearchEngine { get; set; } = "bing";
        public string DownloadPath { get; set; } = "";
        public bool OpenHomeOnStart { get; set; } = true;
        public string CustomPageName { get; set; } = "custom";
        public string CustomPageHtml { get; set; } = "";
        public List<string> EnabledPlugins { get; set; } = new List<string>();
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