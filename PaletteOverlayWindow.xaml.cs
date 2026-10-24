using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SimpleBrowser
{
    /// <summary>
    /// 命令面板浮层。必须独立成窗口: WebView2 是原生 HWND 子窗口,
    /// 永远绘制在主窗口所有 WPF 元素之上, 同窗口内的遮罩会被网页盖住。
    /// </summary>
    public partial class PaletteOverlayWindow : Window
    {
        public event Action<string>? QueryChanged;
        public event Action<object>? ItemActivated;
        public event Action? Dismissed;

        private bool _suppressTextChanged;
        private bool _closing;
        private bool _canDeactivate;

        public PaletteOverlayWindow()
        {
            InitializeComponent();
        }

        public void BindItems(IEnumerable items) => PaletteList.ItemsSource = items;

        /// <summary>清空输入框且不触发查询事件</summary>
        public void ResetQuery()
        {
            _suppressTextChanged = true;
            PaletteInput.Text = "";
            _suppressTextChanged = false;
        }

        public void ResetSelection()
        {
            PaletteList.SelectedIndex = PaletteList.Items.Count > 0 ? 0 : -1;
        }

        /// <summary>贴住主窗口并显示(带淡入动画)</summary>
        public void ShowOver(Window owner)
        {
            if (Owner == null) Owner = owner;
            FitTo(owner);

            _closing = false;
            _canDeactivate = false;
            RootGrid.Opacity = 0;
            if (!IsVisible) Show();

            Activate();
            // 刚显示时的 Deactivated 是激活过程产生的, 延迟后才允许点击外部关闭
            Dispatcher.BeginInvoke(new Action(() => _canDeactivate = true),
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                PaletteInput.Focus();
                Keyboard.Focus(PaletteInput);
            }), System.Windows.Threading.DispatcherPriority.Input);

            RootGrid.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
            PalettePanel.RenderTransform = new TranslateTransform(0, -12);
            PalettePanel.RenderTransform.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(-12, 0, TimeSpan.FromMilliseconds(180))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        /// <summary>跟随主窗口位置/大小(主窗口移动或缩放时调用)</summary>
        public void FitTo(Window owner)
        {
            Left = owner.Left;
            Top = owner.Top;
            Width = owner.ActualWidth;
            Height = owner.ActualHeight;
        }

        public void Dismiss()
        {
            if (_closing || !IsVisible) return;
            _closing = true;

            var fade = new DoubleAnimation(RootGrid.Opacity, 0, TimeSpan.FromMilliseconds(110));
            fade.Completed += (s, e) =>
            {
                Hide();
                RootGrid.BeginAnimation(OpacityProperty, null);
                RootGrid.Opacity = 0;
                _closing = false;
                Dismissed?.Invoke();
            };
            RootGrid.BeginAnimation(OpacityProperty, fade);
        }

        // 深色/浅色: 整体替换画刷资源(独立窗口不继承主窗口主题)
        public void ApplyTheme(bool dark)
        {
            var palette = dark
                ? new Dictionary<string, string>
                {
                    ["PanelBrush"] = "#24272D", ["BorderBrushC"] = "#3A3E45", ["TextBrush"] = "#E5E7EB",
                    ["FaintTextBrush"] = "#6B7280", ["HoverBrush"] = "#2E323A", ["AccentBrush"] = "#818CF8"
                }
                : new Dictionary<string, string>
                {
                    ["PanelBrush"] = "#FFFFFF", ["BorderBrushC"] = "#E5E7EB", ["TextBrush"] = "#1F2937",
                    ["FaintTextBrush"] = "#9CA3AF", ["HoverBrush"] = "#ECECF2", ["AccentBrush"] = "#6366F1"
                };

            foreach (var kv in palette)
            {
                Resources[kv.Key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(kv.Value));
            }
        }

        private void PaletteInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressTextChanged) return;
            QueryChanged?.Invoke(PaletteInput.Text);
            ResetSelection();
        }

        private void Root_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // 面板内再按 Ctrl+K 收起
            if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                Dismiss();
                return;
            }

            switch (e.Key)
            {
                case Key.Escape:
                    e.Handled = true;
                    Dismiss();
                    break;
                case Key.Down:
                    Move(1);
                    e.Handled = true;
                    break;
                case Key.Up:
                    Move(-1);
                    e.Handled = true;
                    break;
                case Key.Enter:
                    e.Handled = true;
                    if (PaletteList.SelectedItem is { } sel) ItemActivated?.Invoke(sel);
                    break;
            }
        }

        private void Move(int delta)
        {
            if (PaletteList.Items.Count == 0) return;
            int next = Math.Clamp(PaletteList.SelectedIndex + delta, 0, PaletteList.Items.Count - 1);
            PaletteList.SelectedIndex = next;
            PaletteList.ScrollIntoView(PaletteList.SelectedItem);
        }

        private void Item_Click(object sender, MouseButtonEventArgs e)
        {
            if ((sender as ListBoxItem)?.DataContext is { } item)
            {
                e.Handled = true;
                ItemActivated?.Invoke(item);
            }
        }

        private void Backdrop_Click(object sender, MouseButtonEventArgs e) => Dismiss();

        private void Root_Deactivated(object? sender, EventArgs e)
        {
            if (_canDeactivate) Dismiss();
        }
    }
}
