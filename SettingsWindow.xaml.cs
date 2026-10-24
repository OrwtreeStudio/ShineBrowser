using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using System.IO;
using System.Text.Json;

namespace SimpleBrowser
{
    public partial class SettingsWindow : Window
    {
        private Settings _settings;
        private bool _devMode;

        public SettingsWindow(Settings settings, bool devMode = false)
        {
            InitializeComponent();
            _settings = settings;
            _devMode = devMode;
            ApplyTheme(_settings.DarkMode);
            LoadSettings();
            if (_devMode)
            {
                LoadPlugins();
            }
        }

        private void LoadSettings()
        {
            HomeUrlTextBox.Text = _settings.HomeUrl;
            DownloadPathTextBox.Text = string.IsNullOrEmpty(_settings.DownloadPath)
                ? System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), "Downloads")
                : _settings.DownloadPath;
            OpenHomeCheckBox.IsChecked = _settings.OpenHomeOnStart;
            DarkModeCheckBox.IsChecked = _settings.DarkMode;

            if (_devMode)
            {
                CustomPageNameTextBox.Text = _settings.CustomPageName;
                CustomPageHtmlTextBox.Text = _settings.CustomPageHtml;
                PluginManagementLabel.Visibility = Visibility.Visible;
                PluginListBox.Visibility = Visibility.Visible;
                EnablePluginButton.Visibility = Visibility.Visible;
                DisablePluginButton.Visibility = Visibility.Visible;
                RefreshPluginsButton.Visibility = Visibility.Visible;
            }
            else
            {
                var customPageNameLabel = FindName("CustomPageNameLabel") as TextBlock;
                var customPageHtmlLabel = FindName("CustomPageHtmlLabel") as TextBlock;
                if (customPageNameLabel != null) customPageNameLabel.Visibility = Visibility.Collapsed;
                if (customPageHtmlLabel != null) customPageHtmlLabel.Visibility = Visibility.Collapsed;
                if (CustomPageNameTextBox != null) CustomPageNameTextBox.Visibility = Visibility.Collapsed;
                if (CustomPageHtmlTextBox != null) CustomPageHtmlTextBox.Visibility = Visibility.Collapsed;
                PluginManagementLabel.Visibility = Visibility.Collapsed;
                PluginListBox.Visibility = Visibility.Collapsed;
                EnablePluginButton.Visibility = Visibility.Collapsed;
                DisablePluginButton.Visibility = Visibility.Collapsed;
                RefreshPluginsButton.Visibility = Visibility.Collapsed;
            }

            foreach (ComboBoxItem item in SearchEngineComboBox.Items)
            {
                if (item.Tag?.ToString() == _settings.SearchEngine)
                {
                    SearchEngineComboBox.SelectedItem = item;
                    break;
                }
            }

            if (SearchEngineComboBox.SelectedItem == null)
            {
                SearchEngineComboBox.SelectedIndex = 0;
            }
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

        private void LoadPlugins()
        {
            PluginListBox.Items.Clear();
            string pluginsDir = GetPluginsDirectory();

            if (!Directory.Exists(pluginsDir))
            {
                Directory.CreateDirectory(pluginsDir);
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
                            // 默认启用, 仅在禁用列表中的插件显示为禁用
                            bool isEnabled = !_settings.DisabledPlugins.Contains(plugin.Name);
                            string display = $"{(isEnabled ? "[✓]" : "[✗]")} {plugin.Name} v{plugin.Version} - {plugin.Description}";
                            var listItem = new ListBoxItem { Content = display, Tag = plugin.Name };
                            PluginListBox.Items.Add(listItem);
                        }
                    }
                    catch { }
                }
            }

            if (PluginListBox.Items.Count == 0)
            {
                PluginListBox.Items.Add(new ListBoxItem { Content = "暂无插件，请查看插件目录", IsEnabled = false });
            }
        }

        private void EnablePluginButton_Click(object sender, RoutedEventArgs e)
        {
            if (PluginListBox.SelectedItem is ListBoxItem selected && selected.Tag is string pluginName)
            {
                // 启用 = 从禁用列表移除
                if (_settings.DisabledPlugins.Remove(pluginName))
                {
                    LoadPlugins();
                }
            }
        }

        private void DisablePluginButton_Click(object sender, RoutedEventArgs e)
        {
            if (PluginListBox.SelectedItem is ListBoxItem selected && selected.Tag is string pluginName)
            {
                // 禁用 = 加入禁用列表
                if (!_settings.DisabledPlugins.Contains(pluginName))
                {
                    _settings.DisabledPlugins.Add(pluginName);
                    LoadPlugins();
                }
            }
        }

        private void RefreshPluginsButton_Click(object sender, RoutedEventArgs e)
        {
            LoadPlugins();
        }

        public Settings GetSettings()
        {
            return _settings;
        }

        private void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog
            {
                Title = "选择下载保存路径"
            };

            if (dialog.ShowDialog() == true)
            {
                DownloadPathTextBox.Text = dialog.FolderName;
            }
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            _settings.HomeUrl = HomeUrlTextBox.Text.Trim();
            _settings.DownloadPath = DownloadPathTextBox.Text.Trim();
            _settings.OpenHomeOnStart = OpenHomeCheckBox.IsChecked == true;
            _settings.DarkMode = DarkModeCheckBox.IsChecked == true;

            if (_devMode)
            {
                _settings.CustomPageName = CustomPageNameTextBox.Text.Trim();
                _settings.CustomPageHtml = CustomPageHtmlTextBox.Text.Trim();
            }

            if (SearchEngineComboBox.SelectedItem is ComboBoxItem selectedItem)
            {
                _settings.SearchEngine = selectedItem.Tag?.ToString() ?? "bing";
            }

            DialogResult = true;
            Close();
        }

        // 设置窗口自身主题(与主窗口同一套配色)
        private void ApplyTheme(bool dark)
        {
            var palette = dark
                ? new Dictionary<string, string>
                {
                    ["WinBgBrush"] = "#1B1E24", ["SPanelBrush"] = "#2B2F36", ["SBorderBrush"] = "#3A3E45",
                    ["STextBrush"] = "#E5E7EB", ["SHoverBrush"] = "#383D46"
                }
                : new Dictionary<string, string>
                {
                    ["WinBgBrush"] = "#F5F5F7", ["SPanelBrush"] = "#FFFFFF", ["SBorderBrush"] = "#E0E0E0",
                    ["STextBrush"] = "#333333", ["SHoverBrush"] = "#F5F5F5"
                };
            foreach (var kv in palette)
            {
                // XAML 画刷资源是冻结的, 整体替换而不是改 Color
                Resources[kv.Key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(kv.Value));
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
