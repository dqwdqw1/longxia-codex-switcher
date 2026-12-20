using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace CodexLongxiaSwitcher
{
    /// <summary>
    /// 主工作台窗口（960x650 侧边栏双页架构）：集成「密钥与模型无损切换」与「龙虾账户在线直充 / 卡密核销」，所有异步回调均受生命周期守卫保护。
    /// </summary>
    internal sealed class MainWindow : Window
    {
        private readonly string _codexHome;
        private readonly bool _skipStartupNetwork;
        private AppPersistedState _appState;
        private UpdateManifestInfo _latestUpdateInfo;
        private CodexExecutable _codex;
        private readonly ResourceDictionary _themeResources;
        private bool _isDarkTheme;

        // Shell & lifecycle
        private Border _outerFrame;
        private Button _maxRestoreBtn;
        private Path _maxRestoreIcon;
        private volatile bool _isClosing;

        // Sidebar navigation & theme
        private string _activeTab = "switch";
        private Border _navSwitchItem;
        private Border _navSwitchBar;
        private TextBlock _navSwitchLabel;
        private Path _navSwitchIcon;

        private Border _navRechargeItem;
        private Border _navRechargeBar;
        private TextBlock _navRechargeLabel;
        private Path _navRechargeIcon;

        private Path _themeToggleIcon;
        private TextBlock _themeToggleLabel;
        private Border _updateBannerPill;
        private Path _updateBannerIcon;
        private TextBlock _updateBannerText;

        private Grid _switchPage;
        private ScrollViewer _rechargePage;

        // Sidebar Codex environment card
        private Ellipse _codexStatusDot;
        private TextBlock _codexStatusText;
        private Button _refreshCodexBtn;
        private Button _installCodexBtn;
        private TextBlock _currentModelText;

        // Page 1: Key Switcher controls
        private PasswordBox _passwordBox;
        private TextBox _plainKeyBox;
        private Button _eyeToggleBtn;
        private Path _eyeToggleIcon;
        private bool _showPlainKey;
        private bool _syncingKeyBoxes;

        private Button _confirmKeyBtn;
        private Button _clearKeyBtn;
        private ComboBox _historyKeysCombo;
        private bool _syncingHistoryCombo;
        private Button _copyKeyBtn;
        private Button _removeHistoryKeyBtn;
        private Button _connTestBtn;
        private Ellipse _balanceDot;
        private TextBlock _balanceText;
        private StackPanel _tab1GroupPanel;
        private ComboBox _tab1GroupCombo;
        private Button _tab1ApplyGroupBtn;
        private Button _tab1LoginForGroupBtn;
        private Button _goRechargeMiniBtn;

        private TextBlock _checkedCountText;
        private Button _selectChatBtn;
        private Button _selectAllBtn;
        private Button _selectNoneBtn;
        private TextBox _modelSearchBox;
        private UniformGrid _modelGrid;
        private StackPanel _modelEmptyState;
        private TextBlock _modelEmptyHint;

        private ComboBox _defaultModelCombo;
        private Button _switchLoginBtn;
        private TextBlock _statusText;

        private string _verifiedKey = string.Empty;
        private readonly List<ModelItemViewModel> _modelItems = new List<ModelItemViewModel>();
        private readonly Dictionary<string, Border> _modelCardMap = new Dictionary<string, Border>(StringComparer.Ordinal);
        private bool _updatingCheckStates;
        private bool _isBusy;

        // Page 2: Account & Recharge controls
        private PortalSession _portalSession;
        private string _pending2FaTempToken;

        private StackPanel _loginFormPanel;
        private TextBox _loginEmailBox;
        private PasswordBox _loginPasswordBox;
        private StackPanel _twoFaPanel;
        private TextBox _twoFaCodeBox;
        private Button _loginSubmitBtn;
        private Button _twoFaSubmitBtn;

        private Border _accountInfoPanel;
        private TextBlock _accountEmailText;
        private TextBlock _accountBalanceValueText;
        private List<AccountApiKeyItem> _accountKeys = new List<AccountApiKeyItem>();
        private List<UserGroupItem> _availableGroups = new List<UserGroupItem>();
        private ComboBox _accountKeysCombo;
        private Button _applyAccountKeyBtn;
        private ComboBox _accountGroupCombo;
        private Button _saveAccountGroupBtn;
        private Button _createKeyQuickBtn;
        private Button _refreshProfileBtn;
        private Button _logoutAccountBtn;

        private int _selectedAmountYuan = 50;
        private string _selectedPayMethod = "alipay";
        private bool _alipayAvailable = true;
        private bool _wxpayAvailable = true;
        private bool _balanceDisabled;
        private bool _cancellingOrder;
        private readonly Dictionary<int, Border> _amountTierCards = new Dictionary<int, Border>();
        private Border _alipayMethodCard;
        private Border _wxpayMethodCard;
        private Button _createOrderBtn;

        private Border _activeOrderCard;
        private TextBlock _activeOrderTitleText;
        private TextBlock _activeOrderDetailText;
        private Button _reopenPayUrlBtn;
        private Button _verifyOrderNowBtn;
        private Button _cancelOrderBtn;
        private CreatedOrderInfo _activeOrder;
        private DispatcherTimer _orderPollTimer;
        private int _orderPollTicks;
        private bool _pollingInFlight;

        private TextBox _redeemCodeBox;
        private Button _redeemBtn;
        private TextBlock _rechargeStatusText;

        public MainWindow(bool skipStartupNetwork = false)
        {
            _skipStartupNetwork = skipStartupNetwork;
            _codexHome = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".codex");
            string envHome = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (!string.IsNullOrWhiteSpace(envHome)) _codexHome = envHome.Trim();

            _appState = _skipStartupNetwork
                ? new AppPersistedState()
                : AppStateStore.Load(null, _codexHome);

            Title = "龙虾助手 · Codex Desktop";
            Width = 980;
            Height = 670;
            MinWidth = 880;
            MinHeight = 610;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI, Segoe UI");
            FontSize = 13;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            _isDarkTheme = _appState.IsDarkTheme;
            _themeResources = ThemeControls.BuildThemeResources(_isDarkTheme);
            Resources.MergedDictionaries.Add(_themeResources);

            SetResourceReference(Control.BackgroundProperty, "WindowBg");
            SetResourceReference(Control.ForegroundProperty, "TextPrimary");

            WindowChrome chrome = new WindowChrome
            {
                CaptionHeight = 0,
                ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(1),
                CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false
            };
            WindowChrome.SetWindowChrome(this, chrome);

            BuildShell();
            InitOrderPollTimer();
            ApplyMaximizedFramePadding();

            StateChanged += delegate { ApplyMaximizedFramePadding(); };
            Closed += delegate
            {
                _isClosing = true;
                _updateTimer.Stop();
                StopOrderPolling();
            };

            InitializeFromPersistedState();
        }

        public void SelectTabForTest(int tabIndex)
        {
            SwitchTab(tabIndex == 1 ? "recharge" : "switch");
        }

        public void SetDarkThemeForTest(bool dark)
        {
            if (_isDarkTheme != dark)
            {
                ToggleTheme();
            }
        }

        private void ToggleTheme()
        {
            _isDarkTheme = !_isDarkTheme;
            ThemeControls.ApplyPalette(_themeResources, _isDarkTheme);
            UpdateThemeButtonVisual();
            if (_appState != null && !_skipStartupNetwork)
            {
                _appState.IsDarkTheme = _isDarkTheme;
                PersistStateBestEffort();
            }
        }

        private void UpdateThemeButtonVisual()
        {
            if (_themeToggleIcon != null)
            {
                _themeToggleIcon.Data = Geometry.Parse(_isDarkTheme ? ThemeControls.IconSun : ThemeControls.IconMoon);
            }
            if (_themeToggleLabel != null)
            {
                _themeToggleLabel.Text = _isDarkTheme ? "浅色外观" : "深色外观";
            }
        }

        // ==================== STUDIO SHELL ====================

        private void BuildShell()
        {
            _outerFrame = new Border
            {
                BorderThickness = new Thickness(1)
            };
            _outerFrame.SetResourceReference(Border.BackgroundProperty, "WindowBg");
            _outerFrame.SetResourceReference(Border.BorderBrushProperty, "WindowBorder");

            Grid rootGrid = new Grid();
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(224) });
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            UIElement sidebar = BuildSidebar();
            Grid.SetColumn(sidebar, 0);
            rootGrid.Children.Add(sidebar);

            Grid rightArea = new Grid();
            rightArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });
            rightArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            UIElement topWindowBar = BuildRightTopWindowBar();
            Grid.SetRow(topWindowBar, 0);
            rightArea.Children.Add(topWindowBar);

            Grid pageHost = new Grid { Margin = new Thickness(28, 0, 28, 22) };
            _switchPage = BuildSwitchTabPage();
            _rechargePage = BuildRechargeTabPage();
            _rechargePage.Visibility = Visibility.Collapsed;
            pageHost.Children.Add(_switchPage);
            pageHost.Children.Add(_rechargePage);

            Grid.SetRow(pageHost, 1);
            rightArea.Children.Add(rightArea.Children.Contains(pageHost) ? new UIElement() : pageHost);

            Grid.SetColumn(rightArea, 1);
            rootGrid.Children.Add(rightArea);

            _outerFrame.Child = rootGrid;
            Content = _outerFrame;

            SwitchTab("switch");
            UpdateThemeButtonVisual();
        }

        private void AttachDragRegion(FrameworkElement el)
        {
            el.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.OriginalSource is Border || e.OriginalSource is TextBlock || e.OriginalSource is Grid || e.OriginalSource is StackPanel || e.OriginalSource is DockPanel)
                {
                    if (e.ClickCount == 2)
                    {
                        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                    }
                    else if (e.LeftButton == MouseButtonState.Pressed)
                    {
                        try { DragMove(); } catch { }
                    }
                }
            };
        }

        private UIElement BuildRightTopWindowBar()
        {
            Border bar = new Border
            {
                Background = Brushes.Transparent,
                Padding = new Thickness(28, 8, 12, 0)
            };
            AttachDragRegion(bar);

            DockPanel dock = new DockPanel();
            StackPanel winBtns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };

            Button minBtn = ThemeControls.CreateWindowIconButton("M 0,5 L 10,5", false);
            minBtn.ToolTip = "最小化";
            minBtn.Click += delegate { WindowState = WindowState.Minimized; };

            _maxRestoreBtn = ThemeControls.CreateWindowIconButton("M 1,1 L 9,1 L 9,9 L 1,9 Z", false);
            _maxRestoreIcon = _maxRestoreBtn.Content as Path;
            _maxRestoreBtn.Margin = new Thickness(2, 0, 0, 0);
            _maxRestoreBtn.ToolTip = "最大化 / 还原";
            _maxRestoreBtn.Click += delegate
            {
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            };

            Button closeBtn = ThemeControls.CreateWindowIconButton("M 1,1 L 9,9 M 9,1 L 1,9", true);
            closeBtn.Margin = new Thickness(2, 0, 0, 0);
            closeBtn.ToolTip = "关闭";
            closeBtn.Click += delegate { Close(); };

            winBtns.Children.Add(minBtn);
            winBtns.Children.Add(_maxRestoreBtn);
            winBtns.Children.Add(closeBtn);
            DockPanel.SetDock(winBtns, Dock.Right);

            Border dragSpacer = new Border { Background = Brushes.Transparent };
            dock.Children.Add(winBtns);
            dock.Children.Add(dragSpacer);
            bar.Child = dock;
            return bar;
        }

        private UIElement BuildSidebar()
        {
            Border side = new Border
            {
                BorderThickness = new Thickness(0, 0, 1, 0)
            };
            side.SetResourceReference(Border.BackgroundProperty, "SidebarBg");
            side.SetResourceReference(Border.BorderBrushProperty, "SidebarBorder");

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Brand
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Nav
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Env & Footer

            // 1. Brand Header
            Border brandWrap = new Border
            {
                Background = Brushes.Transparent,
                Padding = new Thickness(18, 20, 16, 18)
            };
            AttachDragRegion(brandWrap);

            StackPanel brandRow = new StackPanel { Orientation = Orientation.Horizontal };
            Border logoMark = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(9.5),
                Background = ThemeControls.BrandGradient(),
                Margin = new Thickness(0, 0, 11, 0)
            };
            logoMark.Child = ThemeControls.CreateIcon(ThemeControls.IconClawSpark, 19, Brushes.White);

            StackPanel brandTextCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            StackPanel titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock appName = new TextBlock
            {
                Text = "龙虾助手",
                FontSize = 15.5,
                FontWeight = FontWeights.Bold
            };
            appName.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            titleRow.Children.Add(appName);

            Border verPill = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            verPill.SetResourceReference(Border.BackgroundProperty, "TagRecBg");
            TextBlock verTxt = new TextBlock
            {
                Text = Constants.AppVersion,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold
            };
            verTxt.SetResourceReference(TextBlock.ForegroundProperty, "TagRecText");
            verPill.Child = verTxt;
            titleRow.Children.Add(verPill);

            TextBlock subTitle = new TextBlock
            {
                Text = "Codex 专属配置与直充",
                FontSize = 11,
                Margin = new Thickness(0, 1, 0, 0)
            };
            subTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");

            brandTextCol.Children.Add(titleRow);
            brandTextCol.Children.Add(subTitle);
            brandRow.Children.Add(logoMark);
            brandRow.Children.Add(brandTextCol);
            brandWrap.Child = brandRow;
            Grid.SetRow(brandWrap, 0);
            g.Children.Add(brandWrap);

            // 2. Navigation Menu
            StackPanel navStack = new StackPanel { Margin = new Thickness(12, 2, 12, 0) };
            TextBlock navSecTitle = new TextBlock
            {
                Text = "工作台",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(10, 0, 0, 6)
            };
            navSecTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            navStack.Children.Add(navSecTitle);

            _navSwitchItem = CreateSidebarNavItem(
                ThemeControls.IconKeySwitch,
                "密钥与模型",
                out _navSwitchBar,
                out _navSwitchIcon,
                out _navSwitchLabel);
            _navSwitchItem.MouseLeftButtonUp += delegate { SwitchTab("switch"); };

            _navRechargeItem = CreateSidebarNavItem(
                ThemeControls.IconWallet,
                "账户与充值",
                out _navRechargeBar,
                out _navRechargeIcon,
                out _navRechargeLabel);
            _navRechargeItem.Margin = new Thickness(0, 4, 0, 0);
            _navRechargeItem.MouseLeftButtonUp += delegate { SwitchTab("recharge"); };

            navStack.Children.Add(_navSwitchItem);
            navStack.Children.Add(_navRechargeItem);
            Grid.SetRow(navStack, 1);
            g.Children.Add(navStack);

            // 3. Bottom Environment & Theme Dock
            StackPanel bottomDock = new StackPanel { Margin = new Thickness(12, 0, 12, 14) };

            Border envCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 9)
            };
            envCard.SetResourceReference(Border.BackgroundProperty, "CardBg");
            envCard.SetResourceReference(Border.BorderBrushProperty, "CardBorder");

            StackPanel envStack = new StackPanel();
            DockPanel envHead = new DockPanel();
            _refreshCodexBtn = new Button
            {
                Width = 22,
                Height = 22,
                Cursor = Cursors.Hand,
                ToolTip = "重新检测本机 Codex",
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Content = ThemeControls.CreateDynamicIcon(ThemeControls.IconRefresh, 13, "TextMuted")
            };
            ControlTemplate iconBtnTpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory iconBd = new FrameworkElementFactory(typeof(Border));
            iconBd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            iconBd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            FrameworkElementFactory iconCp = new FrameworkElementFactory(typeof(ContentPresenter));
            iconCp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            iconCp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            iconBd.AppendChild(iconCp);
            iconBtnTpl.VisualTree = iconBd;
            Style iconBtnStyle = new Style(typeof(Button));
            iconBtnStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            iconBtnStyle.Setters.Add(new Setter(Control.TemplateProperty, iconBtnTpl));
            Trigger iconHover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            iconHover.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("NavHoverBg")));
            iconBtnStyle.Triggers.Add(iconHover);
            _refreshCodexBtn.Style = iconBtnStyle;
            _refreshCodexBtn.Click += delegate { RefreshCodexDetection(true); };
            DockPanel.SetDock(_refreshCodexBtn, Dock.Right);

            StackPanel envTitleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _codexStatusDot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = ThemeControls.Brush("#9CA3AF"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            TextBlock envLabel = new TextBlock
            {
                Text = "本机 Codex",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold
            };
            envLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            envTitleRow.Children.Add(_codexStatusDot);
            envTitleRow.Children.Add(envLabel);
            envHead.Children.Add(_refreshCodexBtn);
            envHead.Children.Add(envTitleRow);
            envStack.Children.Add(envHead);

            _codexStatusText = new TextBlock
            {
                Text = "正在识别环境…",
                FontSize = 11.5,
                Margin = new Thickness(0, 3, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _codexStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            envStack.Children.Add(_codexStatusText);

            _installCodexBtn = ThemeControls.CreateAccentCoralButton("一键安装 Codex", new Thickness(10, 5, 10, 5), 6);
            _installCodexBtn.FontSize = 11.5;
            _installCodexBtn.Margin = new Thickness(0, 6, 0, 2);
            _installCodexBtn.Visibility = Visibility.Collapsed;
            _installCodexBtn.Click += OnInstallCodexClick;
            envStack.Children.Add(_installCodexBtn);

            Border envDiv = new Border { Height = 1, Margin = new Thickness(0, 8, 0, 7) };
            envDiv.SetResourceReference(Border.BackgroundProperty, "Divider");
            envStack.Children.Add(envDiv);

            string initModel = CodexConfigEditor.ReadCurrentModel(System.IO.Path.Combine(_codexHome, "config.toml"));
            _currentModelText = new TextBlock
            {
                Text = "当前模型：" + (string.IsNullOrWhiteSpace(initModel) ? "未配置" : initModel),
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _currentModelText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            envStack.Children.Add(_currentModelText);

            TextBlock nodeText = new TextBlock
            {
                Text = "节点：api.longxiadev.store",
                FontSize = 11,
                Margin = new Thickness(0, 3, 0, 0)
            };
            nodeText.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            envStack.Children.Add(nodeText);

            envCard.Child = envStack;
            bottomDock.Children.Add(envCard);

            // Update check + Open .codex folder row
            Grid utilRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            utilRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            utilRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            utilRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _updateBannerPill = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 6, 7, 6),
                Cursor = Cursors.Hand,
                ToolTip = "检查客户端新版本并支持免重装一键热更新"
            };
            _updateBannerPill.SetResourceReference(Border.BackgroundProperty, "CardBg");
            _updateBannerPill.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
            StackPanel updInner = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            _updateBannerIcon = ThemeControls.CreateDynamicIcon(ThemeControls.IconDownload, 12.5, "TextSecondary");
            _updateBannerIcon.Margin = new Thickness(0, 0, 4, 0);
            _updateBannerText = new TextBlock
            {
                Text = "检查更新",
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _updateBannerText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            updInner.Children.Add(_updateBannerIcon);
            updInner.Children.Add(_updateBannerText);
            _updateBannerPill.Child = updInner;
            _updateBannerPill.MouseEnter += delegate
            {
                if (_latestUpdateInfo == null || !_latestUpdateInfo.HasNewerVersion)
                    _updateBannerPill.SetResourceReference(Border.BackgroundProperty, "NavHoverBg");
            };
            _updateBannerPill.MouseLeave += delegate
            {
                if (_latestUpdateInfo == null || !_latestUpdateInfo.HasNewerVersion)
                    _updateBannerPill.SetResourceReference(Border.BackgroundProperty, "CardBg");
            };
            _updateBannerPill.MouseLeftButtonUp += OnCheckUpdateClick;

            Border openDirPill = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 6, 7, 6),
                Cursor = Cursors.Hand,
                ToolTip = "打开本机 Codex 配置目录 (.codex)"
            };
            openDirPill.SetResourceReference(Border.BackgroundProperty, "CardBg");
            openDirPill.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
            StackPanel dirInner = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            Path folderIcon = ThemeControls.CreateDynamicIcon(ThemeControls.IconFolder, 12.5, "TextSecondary");
            folderIcon.Margin = new Thickness(0, 0, 5, 0);
            TextBlock dirLbl = new TextBlock { Text = "配置目录", FontSize = 11.5, FontWeight = FontWeights.Medium };
            dirLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            dirInner.Children.Add(folderIcon);
            dirInner.Children.Add(dirLbl);
            openDirPill.Child = dirInner;
            openDirPill.MouseEnter += delegate { openDirPill.SetResourceReference(Border.BackgroundProperty, "NavHoverBg"); };
            openDirPill.MouseLeave += delegate { openDirPill.SetResourceReference(Border.BackgroundProperty, "CardBg"); };
            openDirPill.MouseLeftButtonUp += OnOpenCodexDirClick;

            Grid.SetColumn(_updateBannerPill, 0);
            Grid.SetColumn(openDirPill, 2);
            utilRow.Children.Add(_updateBannerPill);
            utilRow.Children.Add(openDirPill);
            bottomDock.Children.Add(utilRow);

            // Theme toggle + Official Site row
            Grid toolRow = new Grid();
            toolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            toolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border themePill = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 6, 8, 6),
                Cursor = Cursors.Hand
            };
            themePill.SetResourceReference(Border.BackgroundProperty, "CardBg");
            themePill.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
            StackPanel themeInner = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            _themeToggleIcon = ThemeControls.CreateDynamicIcon(ThemeControls.IconMoon, 13, "TextSecondary");
            _themeToggleIcon.Margin = new Thickness(0, 0, 5, 0);
            _themeToggleLabel = new TextBlock { Text = "深色外观", FontSize = 11.5, FontWeight = FontWeights.Medium };
            _themeToggleLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            themeInner.Children.Add(_themeToggleIcon);
            themeInner.Children.Add(_themeToggleLabel);
            themePill.Child = themeInner;
            themePill.MouseEnter += delegate { themePill.SetResourceReference(Border.BackgroundProperty, "NavHoverBg"); };
            themePill.MouseLeave += delegate { themePill.SetResourceReference(Border.BackgroundProperty, "CardBg"); };
            themePill.MouseLeftButtonUp += delegate { ToggleTheme(); };

            Border sitePill = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 6, 8, 6),
                Cursor = Cursors.Hand
            };
            sitePill.SetResourceReference(Border.BackgroundProperty, "CardBg");
            sitePill.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
            StackPanel siteInner = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            TextBlock siteLbl = new TextBlock { Text = "官网后台", FontSize = 11.5, FontWeight = FontWeights.Medium, Margin = new Thickness(0, 0, 4, 0) };
            siteLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            Path extIcon = ThemeControls.CreateDynamicIcon(ThemeControls.IconExternal, 11.5, "TextMuted");
            siteInner.Children.Add(siteLbl);
            siteInner.Children.Add(extIcon);
            sitePill.Child = siteInner;
            sitePill.MouseEnter += delegate { sitePill.SetResourceReference(Border.BackgroundProperty, "NavHoverBg"); };
            sitePill.MouseLeave += delegate { sitePill.SetResourceReference(Border.BackgroundProperty, "CardBg"); };
            sitePill.MouseLeftButtonUp += delegate { OpenUrlSafely(Constants.SiteOrigin); };

            Grid.SetColumn(themePill, 0);
            Grid.SetColumn(sitePill, 2);
            toolRow.Children.Add(themePill);
            toolRow.Children.Add(sitePill);
            bottomDock.Children.Add(toolRow);

            Grid.SetRow(bottomDock, 2);
            g.Children.Add(bottomDock);

            side.Child = g;
            return side;
        }

        private Border CreateSidebarNavItem(
            string iconPath,
            string title,
            out Border indicatorBar,
            out Path icon,
            out TextBlock label)
        {
            Border item = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 9, 12, 9),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent
            };

            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            indicatorBar = new Border
            {
                Width = 3,
                Height = 16,
                CornerRadius = new CornerRadius(1.5),
                Margin = new Thickness(0, 0, 8, 0),
                Visibility = Visibility.Hidden
            };
            indicatorBar.SetResourceReference(Border.BackgroundProperty, "AccentCoral");

            icon = ThemeControls.CreateDynamicIcon(iconPath, 16, "NavIdleText");
            icon.Margin = new Thickness(0, 0, 10, 0);

            label = new TextBlock
            {
                Text = title,
                FontSize = 13.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "NavIdleText");

            Grid.SetColumn(indicatorBar, 0);
            Grid.SetColumn(icon, 1);
            Grid.SetColumn(label, 2);
            row.Children.Add(indicatorBar);
            row.Children.Add(icon);
            row.Children.Add(label);
            item.Child = row;

            item.MouseEnter += delegate
            {
                bool active = (item == _navSwitchItem && _activeTab == "switch") || (item == _navRechargeItem && _activeTab == "recharge");
                if (!active) item.SetResourceReference(Border.BackgroundProperty, "NavHoverBg");
            };
            item.MouseLeave += delegate
            {
                bool active = (item == _navSwitchItem && _activeTab == "switch") || (item == _navRechargeItem && _activeTab == "recharge");
                if (!active) item.Background = Brushes.Transparent;
            };

            return item;
        }

        private void SwitchTab(string tab)
        {
            _activeTab = tab;
            bool isSwitch = (tab == "switch");
            _switchPage.Visibility = isSwitch ? Visibility.Visible : Visibility.Collapsed;
            _rechargePage.Visibility = isSwitch ? Visibility.Collapsed : Visibility.Visible;

            ApplyNavVisual(_navSwitchItem, _navSwitchBar, _navSwitchIcon, _navSwitchLabel, isSwitch);
            ApplyNavVisual(_navRechargeItem, _navRechargeBar, _navRechargeIcon, _navRechargeLabel, !isSwitch);
        }

        private static void ApplyNavVisual(Border item, Border bar, Path icon, TextBlock label, bool active)
        {
            if (active)
            {
                item.SetResourceReference(Border.BackgroundProperty, "NavActiveBg");
                bar.Visibility = Visibility.Visible;
                icon.SetResourceReference(Shape.FillProperty, "AccentCoral");
                label.SetResourceReference(TextBlock.ForegroundProperty, "NavActiveText");
                label.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                item.Background = Brushes.Transparent;
                bar.Visibility = Visibility.Hidden;
                icon.SetResourceReference(Shape.FillProperty, "NavIdleText");
                label.SetResourceReference(TextBlock.ForegroundProperty, "NavIdleText");
                label.FontWeight = FontWeights.Normal;
            }
        }

        private void ApplyMaximizedFramePadding()
        {
            bool isMax = (WindowState == WindowState.Maximized);
            if (_outerFrame != null)
            {
                _outerFrame.Padding = isMax ? new Thickness(7) : new Thickness(0);
                _outerFrame.BorderThickness = isMax ? new Thickness(0) : new Thickness(1);
            }
            if (_maxRestoreIcon != null)
            {
                _maxRestoreIcon.Data = Geometry.Parse(isMax
                    ? "M 2.5,0.5 L 9.5,0.5 L 9.5,7.5 M 0.5,2.5 L 7.5,2.5 L 7.5,9.5 L 0.5,9.5 Z"
                    : "M 1,1 L 9,1 L 9,9 L 1,9 Z");
            }
        }

        private void RunOnUi(Action action)
        {
            if (action == null || _isClosing) return;
            Dispatcher disp = Dispatcher;
            if (disp == null || disp.HasShutdownStarted || disp.HasShutdownFinished) return;
            try
            {
                disp.BeginInvoke(DispatcherPriority.Normal, new Action(delegate
                {
                    if (_isClosing || disp.HasShutdownStarted || disp.HasShutdownFinished) return;
                    action();
                }));
            }
            catch { }
        }

        // ==================== PAGE 1: KEY & MODEL STUDIO ====================

        private Grid BuildSwitchTabPage()
        {
            Grid page = new Grid();
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Key & Balance Card
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Model Workspace
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Bottom Action Bar

            // 1. Page Header
            StackPanel header = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            TextBlock hTitle = new TextBlock
            {
                Text = "切换密钥与模型",
                FontSize = 20,
                FontWeight = FontWeights.Bold
            };
            hTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            TextBlock hSub = new TextBlock
            {
                Text = "输入中转站密钥探测可用模型，勾选什么就写入什么；自动无损保留本机沙盒权限、思考强度与 MCP 配置。",
                FontSize = 12,
                Margin = new Thickness(0, 4, 0, 0)
            };
            hSub.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            header.Children.Add(hTitle);
            header.Children.Add(hSub);
            Grid.SetRow(header, 0);
            page.Children.Add(header);

            // 2. Unified API Key + History + Group + Connectivity Card
            Border keyCard = ThemeControls.CreateStudioCard(new Thickness(0, 0, 0, 11), new Thickness(16, 12, 16, 11));
            StackPanel keyCardStack = new StackPanel();

            DockPanel keyMetaBar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            _connTestBtn = ThemeControls.CreateCompactChipButton("⚡ 连通性测试");
            _connTestBtn.ToolTip = "实测网关鉴权耗时 + 当前所选模型的流式首字响应延迟 (TTFT)";
            _connTestBtn.Click += OnConnectivityTestClick;
            DockPanel.SetDock(_connTestBtn, Dock.Right);

            StackPanel historyLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock histLbl = new TextBlock
            {
                Text = "历史记忆",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            histLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");

            _historyKeysCombo = new ComboBox
            {
                Width = 235,
                FontSize = 12,
                IsEnabled = false
            };
            _historyKeysCombo.SelectionChanged += OnHistoryKeySelectionChanged;

            _copyKeyBtn = ThemeControls.CreateCompactChipButton("复制 Key");
            _copyKeyBtn.Margin = new Thickness(6, 0, 0, 0);
            _copyKeyBtn.Click += OnCopyTypedKeyClick;

            _removeHistoryKeyBtn = ThemeControls.CreateCompactChipButton("忘却");
            _removeHistoryKeyBtn.Margin = new Thickness(5, 0, 0, 0);
            _removeHistoryKeyBtn.ToolTip = "从本地加密记忆中移除当前密钥记录";
            _removeHistoryKeyBtn.IsEnabled = false;
            _removeHistoryKeyBtn.Click += OnRemoveHistoryKeyClick;

            historyLeft.Children.Add(histLbl);
            historyLeft.Children.Add(_historyKeysCombo);
            historyLeft.Children.Add(_copyKeyBtn);
            historyLeft.Children.Add(_removeHistoryKeyBtn);

            keyMetaBar.Children.Add(_connTestBtn);
            keyMetaBar.Children.Add(historyLeft);
            keyCardStack.Children.Add(keyMetaBar);

            Grid keyInputRow = new Grid();
            keyInputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            keyInputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            keyInputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid inputOverlayBox = new Grid();
            _passwordBox = ThemeControls.CreateStudioPasswordBox("粘贴您的龙虾中转站 API Key (sk-...)，按回车或点右侧确定", new Thickness(12, 8.5, 38, 8.5));
            _passwordBox.PasswordChanged += OnPasswordBoxChanged;
            _passwordBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) OnConfirmKeyClick(s, e);
            };

            _plainKeyBox = ThemeControls.CreateStudioTextBox("粘贴您的龙虾中转站 API Key (sk-...)，按回车或点右侧确定", new Thickness(12, 8.5, 38, 8.5));
            _plainKeyBox.Visibility = Visibility.Collapsed;
            _plainKeyBox.TextChanged += OnPlainKeyBoxChanged;
            _plainKeyBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) OnConfirmKeyClick(s, e);
            };

            _eyeToggleIcon = ThemeControls.CreateDynamicIcon(ThemeControls.IconEye, 15, "TextMuted");
            _eyeToggleBtn = new Button
            {
                Width = 28,
                Height = 26,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                Cursor = Cursors.Hand,
                ToolTip = "显示 / 隐藏明文密钥",
                Focusable = false,
                Content = _eyeToggleIcon
            };
            ControlTemplate eyeTpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory eyeBd = new FrameworkElementFactory(typeof(Border));
            eyeBd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            eyeBd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            FrameworkElementFactory eyeCp = new FrameworkElementFactory(typeof(ContentPresenter));
            eyeCp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            eyeCp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            eyeBd.AppendChild(eyeCp);
            eyeTpl.VisualTree = eyeBd;
            _eyeToggleBtn.Template = eyeTpl;
            _eyeToggleBtn.Click += delegate { ToggleShowPlainKey(); };

            inputOverlayBox.Children.Add(_passwordBox);
            inputOverlayBox.Children.Add(_plainKeyBox);
            inputOverlayBox.Children.Add(_eyeToggleBtn);

            _clearKeyBtn = ThemeControls.CreateSecondaryButton("清空", new Thickness(15, 8.5, 15, 8.5));
            _clearKeyBtn.Margin = new Thickness(8, 0, 0, 0);
            _clearKeyBtn.Click += OnClearKeyClick;

            _confirmKeyBtn = ThemeControls.CreatePrimaryButton("确定 · 探测模型", new Thickness(20, 8.5, 20, 8.5));
            _confirmKeyBtn.Margin = new Thickness(8, 0, 0, 0);
            _confirmKeyBtn.Click += OnConfirmKeyClick;

            Grid.SetColumn(inputOverlayBox, 0);
            Grid.SetColumn(_clearKeyBtn, 1);
            Grid.SetColumn(_confirmKeyBtn, 2);
            keyInputRow.Children.Add(inputOverlayBox);
            keyInputRow.Children.Add(_clearKeyBtn);
            keyInputRow.Children.Add(_confirmKeyBtn);
            keyCardStack.Children.Add(keyInputRow);

            Border keyDiv = new Border { Height = 1, Margin = new Thickness(0, 11, 0, 9) };
            keyDiv.SetResourceReference(Border.BackgroundProperty, "Divider");
            keyCardStack.Children.Add(keyDiv);

            DockPanel balRow = new DockPanel();
            StackPanel rightKeyActions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            _tab1GroupPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            TextBlock grpInlineLbl = new TextBlock
            {
                Text = "分组",
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            };
            grpInlineLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            _tab1GroupCombo = new ComboBox { Width = 150, FontSize = 11.5 };
            _tab1ApplyGroupBtn = ThemeControls.CreateCompactChipButton("切换分组");
            _tab1ApplyGroupBtn.Margin = new Thickness(5, 0, 0, 0);
            _tab1ApplyGroupBtn.Click += OnTab1ApplyGroupClick;
            _tab1GroupPanel.Children.Add(grpInlineLbl);
            _tab1GroupPanel.Children.Add(_tab1GroupCombo);
            _tab1GroupPanel.Children.Add(_tab1ApplyGroupBtn);

            _tab1LoginForGroupBtn = ThemeControls.CreateCompactChipButton("切换分组 (需登录)");
            _tab1LoginForGroupBtn.ToolTip = "登录龙虾账户后可直接切换此 API Key 的上游分组";
            _tab1LoginForGroupBtn.Click += delegate
            {
                SwitchTab("recharge");
                _rechargeStatusText.Text = "请登录您的龙虾账户，登录成功后即可直接切换任意 API Key 的所属分组。";
                _loginEmailBox.Focus();
            };

            _goRechargeMiniBtn = ThemeControls.CreateCompactChipButton("去充值 / 取 Key →");
            _goRechargeMiniBtn.Margin = new Thickness(6, 0, 0, 0);
            _goRechargeMiniBtn.Click += delegate { SwitchTab("recharge"); };

            rightKeyActions.Children.Add(_tab1GroupPanel);
            rightKeyActions.Children.Add(_tab1LoginForGroupBtn);
            rightKeyActions.Children.Add(_goRechargeMiniBtn);
            DockPanel.SetDock(rightKeyActions, Dock.Right);

            StackPanel balLeft = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            _balanceDot = new Ellipse
            {
                Width = 6.5,
                Height = 6.5,
                Fill = ThemeControls.Brush("#9CA3AF"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 8, 0)
            };
            _balanceText = new TextBlock
            {
                Text = "尚未验证密钥 · 点击「确定 · 探测模型」将自动查询余额与可用模型",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _balanceText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            balLeft.Children.Add(_balanceDot);
            balLeft.Children.Add(_balanceText);

            balRow.Children.Add(rightKeyActions);
            balRow.Children.Add(balLeft);
            keyCardStack.Children.Add(balRow);

            keyCard.Child = keyCardStack;
            Grid.SetRow(keyCard, 1);
            page.Children.Add(keyCard);

            // 3. Model Selection Studio Card
            Border modelCard = ThemeControls.CreateStudioCard(new Thickness(0, 0, 0, 12), new Thickness(16, 13, 16, 10));
            Grid modelCardGrid = new Grid();
            modelCardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            modelCardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            modelCardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            DockPanel mToolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };

            StackPanel rightTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Grid searchWrap = new Grid { Width = 175, Margin = new Thickness(0, 0, 8, 0) };
            _modelSearchBox = ThemeControls.CreateStudioTextBox("搜索模型…", new Thickness(28, 5, 10, 5));
            _modelSearchBox.FontSize = 12;
            _modelSearchBox.TextChanged += delegate { ApplyModelFilter(); };
            Path sIcon = ThemeControls.CreateDynamicIcon(ThemeControls.IconSearch, 12.5, "TextMuted");
            sIcon.HorizontalAlignment = HorizontalAlignment.Left;
            sIcon.Margin = new Thickness(10, 0, 0, 0);
            sIcon.IsHitTestVisible = false;
            searchWrap.Children.Add(_modelSearchBox);
            searchWrap.Children.Add(sIcon);

            _selectChatBtn = ThemeControls.CreateCompactChipButton("全选对话");
            _selectChatBtn.Click += delegate { SetSelectionMode("chat"); };
            _selectAllBtn = ThemeControls.CreateCompactChipButton("全选");
            _selectAllBtn.Margin = new Thickness(5, 0, 0, 0);
            _selectAllBtn.Click += delegate { SetSelectionMode("all"); };
            _selectNoneBtn = ThemeControls.CreateCompactChipButton("清空");
            _selectNoneBtn.Margin = new Thickness(5, 0, 0, 0);
            _selectNoneBtn.Click += delegate { SetSelectionMode("none"); };
            _selectChatBtn.IsEnabled = false;
            _selectAllBtn.IsEnabled = false;
            _selectNoneBtn.IsEnabled = false;

            rightTools.Children.Add(searchWrap);
            rightTools.Children.Add(_selectChatBtn);
            rightTools.Children.Add(_selectAllBtn);
            rightTools.Children.Add(_selectNoneBtn);
            DockPanel.SetDock(rightTools, Dock.Right);

            StackPanel leftTitleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock mTitle = new TextBlock
            {
                Text = "勾选要加入 Codex 的模型",
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            mTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");

            Border countPill = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(9, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            countPill.SetResourceReference(Border.BackgroundProperty, "SubtleBg");
            _checkedCountText = new TextBlock
            {
                Text = "等待探测",
                FontSize = 11.5,
                FontWeight = FontWeights.Medium
            };
            _checkedCountText.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            countPill.Child = _checkedCountText;

            leftTitleRow.Children.Add(mTitle);
            leftTitleRow.Children.Add(countPill);
            mToolbar.Children.Add(rightTools);
            mToolbar.Children.Add(leftTitleRow);
            Grid.SetRow(mToolbar, 0);
            modelCardGrid.Children.Add(mToolbar);

            Border mDiv = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 8) };
            mDiv.SetResourceReference(Border.BackgroundProperty, "Divider");
            Grid.SetRow(mDiv, 1);
            modelCardGrid.Children.Add(mDiv);

            ScrollViewer modelScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(0, 2, 2, 2)
            };
            Grid scrollInner = new Grid();

            _modelEmptyState = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(20, 32, 20, 32)
            };
            Border emptyCircle = new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(20),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 10)
            };
            emptyCircle.SetResourceReference(Border.BackgroundProperty, "SubtleBg");
            emptyCircle.Child = ThemeControls.CreateDynamicIcon(ThemeControls.IconKeySwitch, 18, "TextMuted");
            _modelEmptyHint = new TextBlock
            {
                Text = "先在上方输入 API Key 点击「确定 · 探测模型」，此处将展示该密钥支持的全部上游模型。",
                FontSize = 12.5,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            _modelEmptyHint.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            _modelEmptyState.Children.Add(emptyCircle);
            _modelEmptyState.Children.Add(_modelEmptyHint);

            _modelGrid = new UniformGrid { Columns = 2, VerticalAlignment = VerticalAlignment.Top };

            scrollInner.Children.Add(_modelEmptyState);
            scrollInner.Children.Add(_modelGrid);
            modelScroll.Content = scrollInner;
            Grid.SetRow(modelScroll, 2);
            modelCardGrid.Children.Add(modelScroll);

            modelCard.Child = modelCardGrid;
            Grid.SetRow(modelCard, 2);
            page.Children.Add(modelCard);

            // 4. Bottom Action Bar
            Border bottomCard = ThemeControls.CreateStudioCard(new Thickness(0), new Thickness(16, 11, 16, 11));
            StackPanel bottomStack = new StackPanel();
            Grid actionGrid = new Grid();
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock defLbl = new TextBlock
            {
                Text = "默认模型",
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            defLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");

            _defaultModelCombo = new ComboBox { IsEnabled = false };
            _defaultModelCombo.SelectionChanged += OnDefaultModelSelectionChanged;

            _statusText = new TextBlock
            {
                Text = "切换后重启 Codex 即可生效",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 0, 14, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _statusText.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");

            _switchLoginBtn = ThemeControls.CreateAccentCoralButton("应用并登录 Codex", new Thickness(24, 9.5, 24, 9.5), 8);
            _switchLoginBtn.IsEnabled = false;
            _switchLoginBtn.Click += OnSwitchLoginClick;

            Grid.SetColumn(defLbl, 0);
            Grid.SetColumn(_defaultModelCombo, 1);
            Grid.SetColumn(_statusText, 2);
            Grid.SetColumn(_switchLoginBtn, 3);
            actionGrid.Children.Add(defLbl);
            actionGrid.Children.Add(_defaultModelCombo);
            actionGrid.Children.Add(_statusText);
            actionGrid.Children.Add(_switchLoginBtn);
            bottomStack.Children.Add(actionGrid);

            bottomCard.Child = bottomStack;
            Grid.SetRow(bottomCard, 3);
            page.Children.Add(bottomCard);

            return page;
        }

        // ==================== PAGE 2: ACCOUNT, RECHARGE & REDEEM ====================

        private ScrollViewer BuildRechargeTabPage()
        {
            ScrollViewer sv = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            StackPanel stack = new StackPanel { Margin = new Thickness(0, 0, 2, 0) };

            // Header
            DockPanel header = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            Button webPayBtn = ThemeControls.CreateSecondaryButton("打开网页充值中心 ↗", new Thickness(13, 6.5, 13, 6.5));
            webPayBtn.FontSize = 12;
            webPayBtn.VerticalAlignment = VerticalAlignment.Center;
            webPayBtn.Click += delegate { OpenUrlSafely(Constants.WebPurchaseUrl); };
            DockPanel.SetDock(webPayBtn, Dock.Right);

            StackPanel hLeft = new StackPanel();
            TextBlock hTitle = new TextBlock
            {
                Text = "账户直充与卡密",
                FontSize = 20,
                FontWeight = FontWeights.Bold
            };
            hTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            TextBlock hSub = new TextBlock
            {
                Text = "连接龙虾账户即可发起支付宝 / 微信 1:1 零手续费扫码直充，或一键提取账号下的 API Key。",
                FontSize = 12,
                Margin = new Thickness(0, 4, 0, 0)
            };
            hSub.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            hLeft.Children.Add(hTitle);
            hLeft.Children.Add(hSub);
            header.Children.Add(webPayBtn);
            header.Children.Add(hLeft);
            stack.Children.Add(header);

            // Card A: Account Session
            Border acctCard = ThemeControls.CreateStudioCard(new Thickness(0, 0, 0, 12), new Thickness(16, 13, 16, 13));
            StackPanel acctWrap = new StackPanel();

            _loginFormPanel = new StackPanel();
            DockPanel loginCap = new DockPanel { Margin = new Thickness(0, 0, 0, 9) };
            TextBlock lTitle = new TextBlock
            {
                Text = "连接龙虾账户",
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold
            };
            lTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            TextBlock lNote = new TextBlock
            {
                Text = "密码绝不落盘 · 会话经 Windows DPAPI 本机加密记忆",
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            lNote.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            DockPanel.SetDock(lNote, Dock.Right);
            loginCap.Children.Add(lNote);
            loginCap.Children.Add(lTitle);
            _loginFormPanel.Children.Add(loginCap);

            Grid loginGrid = new Grid();
            loginGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            loginGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            loginGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _loginEmailBox = ThemeControls.CreateStudioTextBox("注册邮箱 (例如 user@qq.com)");
            _loginEmailBox.Margin = new Thickness(0, 0, 8, 0);
            _loginEmailBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    if (string.IsNullOrEmpty(_loginPasswordBox.Password)) _loginPasswordBox.Focus();
                    else OnPortalLoginClick(s, e);
                }
            };

            _loginPasswordBox = ThemeControls.CreateStudioPasswordBox("账户登录密码");
            _loginPasswordBox.Margin = new Thickness(0, 0, 8, 0);
            _loginPasswordBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) OnPortalLoginClick(s, e);
            };

            _loginSubmitBtn = ThemeControls.CreatePrimaryButton("登录账户", new Thickness(20, 8, 20, 8));
            _loginSubmitBtn.Click += OnPortalLoginClick;

            Grid.SetColumn(_loginEmailBox, 0);
            Grid.SetColumn(_loginPasswordBox, 1);
            Grid.SetColumn(_loginSubmitBtn, 2);
            loginGrid.Children.Add(_loginEmailBox);
            loginGrid.Children.Add(_loginPasswordBox);
            loginGrid.Children.Add(_loginSubmitBtn);
            _loginFormPanel.Children.Add(loginGrid);

            _twoFaPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 9, 0, 0), Visibility = Visibility.Collapsed };
            TextBlock tfaLbl = new TextBlock { Text = "两步验证码 (6位)：", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), FontSize = 12.5 };
            tfaLbl.SetResourceReference(TextBlock.ForegroundProperty, "WarningText");
            _twoFaCodeBox = ThemeControls.CreateStudioTextBox("6 位动态码");
            _twoFaCodeBox.MaxLength = 6;
            _twoFaCodeBox.Width = 140;
            _twoFaCodeBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) OnPortal2FaClick(s, e);
            };
            _twoFaSubmitBtn = ThemeControls.CreatePrimaryButton("完成验证", new Thickness(14, 6.5, 14, 6.5));
            _twoFaSubmitBtn.Margin = new Thickness(8, 0, 0, 0);
            _twoFaSubmitBtn.Click += OnPortal2FaClick;
            _twoFaPanel.Children.Add(tfaLbl);
            _twoFaPanel.Children.Add(_twoFaCodeBox);
            _twoFaPanel.Children.Add(_twoFaSubmitBtn);
            _loginFormPanel.Children.Add(_twoFaPanel);

            acctWrap.Children.Add(_loginFormPanel);

            // Logged-in Compact Profile + Key Picker
            _accountInfoPanel = new Border
            {
                Visibility = Visibility.Collapsed
            };
            StackPanel loggedStack = new StackPanel();
            DockPanel topProfRow = new DockPanel();
            StackPanel profBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _createKeyQuickBtn = ThemeControls.CreateCompactChipButton("+ 新建密钥");
            _createKeyQuickBtn.ToolTip = "按下方所选分组一键创建新的 API Key";
            _createKeyQuickBtn.Click += OnCreateNewAccountKeyClick;
            _refreshProfileBtn = ThemeControls.CreateCompactChipButton("刷新余额");
            _refreshProfileBtn.Margin = new Thickness(6, 0, 0, 0);
            _refreshProfileBtn.Click += delegate { RefreshLoggedPortalAccount(true); };
            _logoutAccountBtn = ThemeControls.CreateCompactChipButton("退出");
            _logoutAccountBtn.Margin = new Thickness(6, 0, 0, 0);
            _logoutAccountBtn.Click += OnPortalLogoutClick;
            profBtns.Children.Add(_createKeyQuickBtn);
            profBtns.Children.Add(_refreshProfileBtn);
            profBtns.Children.Add(_logoutAccountBtn);
            DockPanel.SetDock(profBtns, Dock.Right);

            StackPanel userStats = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Ellipse onlineDot = new Ellipse { Width = 7.5, Height = 7.5, Fill = ThemeControls.Brush("#10B981"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
            _accountEmailText = new TextBlock
            {
                Text = "已连接",
                FontWeight = FontWeights.SemiBold,
                FontSize = 13.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 16, 0)
            };
            _accountEmailText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");

            TextBlock wLbl = new TextBlock { Text = "钱包余额 ", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
            wLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            _accountBalanceValueText = new TextBlock
            {
                Text = "$0.00",
                FontSize = 16.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _accountBalanceValueText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessText");

            userStats.Children.Add(onlineDot);
            userStats.Children.Add(_accountEmailText);
            userStats.Children.Add(wLbl);
            userStats.Children.Add(_accountBalanceValueText);
            topProfRow.Children.Add(profBtns);
            topProfRow.Children.Add(userStats);
            loggedStack.Children.Add(topProfRow);

            Border profDiv = new Border { Height = 1, Margin = new Thickness(0, 10, 0, 10) };
            profDiv.SetResourceReference(Border.BackgroundProperty, "Divider");
            loggedStack.Children.Add(profDiv);

            Grid keyPickRow = new Grid();
            keyPickRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            keyPickRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            keyPickRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock kpLabel = new TextBlock
            {
                Text = "我的密钥",
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            kpLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");

            _accountKeysCombo = new ComboBox();
            _accountKeysCombo.SelectionChanged += OnAccountKeySelectionChanged;
            _applyAccountKeyBtn = ThemeControls.CreatePrimaryButton("填入切号页并探测 →", new Thickness(16, 7.5, 16, 7.5));
            _applyAccountKeyBtn.Margin = new Thickness(10, 0, 0, 0);
            _applyAccountKeyBtn.Click += OnApplyAccountKeyToSwitcherClick;

            Grid.SetColumn(kpLabel, 0);
            Grid.SetColumn(_accountKeysCombo, 1);
            Grid.SetColumn(_applyAccountKeyBtn, 2);
            keyPickRow.Children.Add(kpLabel);
            keyPickRow.Children.Add(_accountKeysCombo);
            keyPickRow.Children.Add(_applyAccountKeyBtn);
            loggedStack.Children.Add(keyPickRow);

            Grid groupSwitchRow = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            groupSwitchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            groupSwitchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            groupSwitchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock gsLabel = new TextBlock
            {
                Text = "所属分组",
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            gsLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");

            _accountGroupCombo = new ComboBox();
            _saveAccountGroupBtn = ThemeControls.CreateSecondaryButton("切换该 Key 分组", new Thickness(16, 7, 16, 7));
            _saveAccountGroupBtn.Margin = new Thickness(10, 0, 0, 0);
            _saveAccountGroupBtn.Click += OnSaveAccountKeyGroupClick;

            Grid.SetColumn(gsLabel, 0);
            Grid.SetColumn(_accountGroupCombo, 1);
            Grid.SetColumn(_saveAccountGroupBtn, 2);
            groupSwitchRow.Children.Add(gsLabel);
            groupSwitchRow.Children.Add(_accountGroupCombo);
            groupSwitchRow.Children.Add(_saveAccountGroupBtn);
            loggedStack.Children.Add(groupSwitchRow);

            _accountInfoPanel.Child = loggedStack;
            acctWrap.Children.Add(_accountInfoPanel);
            acctCard.Child = acctWrap;
            stack.Children.Add(acctCard);

            // Card B: Online 1:1 Balance Top-up
            Border payCard = ThemeControls.CreateStudioCard(new Thickness(0, 0, 0, 12), new Thickness(16, 13, 16, 14));
            StackPanel payStack = new StackPanel();

            DockPanel payHead = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            TextBlock pTitle = new TextBlock
            {
                Text = "在线余额充值",
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            pTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");

            Border ratioBadge = new Border
            {
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 2, 8, 2),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            ratioBadge.SetResourceReference(Border.BackgroundProperty, "SuccessSoftBg");
            ratioBadge.SetResourceReference(Border.BorderBrushProperty, "SuccessBorder");
            TextBlock ratioTxt = new TextBlock
            {
                Text = "1:1 零手续费 · 实时自动到账",
                FontSize = 11,
                FontWeight = FontWeights.Medium
            };
            ratioTxt.SetResourceReference(TextBlock.ForegroundProperty, "SuccessText");
            ratioBadge.Child = ratioTxt;
            DockPanel.SetDock(ratioBadge, Dock.Right);
            payHead.Children.Add(ratioBadge);
            payHead.Children.Add(pTitle);
            payStack.Children.Add(payHead);

            UniformGrid tierGrid = new UniformGrid { Columns = 3, Margin = new Thickness(-4, 0, -4, 11) };
            for (int i = 0; i < Constants.RechargeTiers.Length; i++)
            {
                int yuan = Constants.RechargeTiers[i];
                Border card = CreateAmountTierCard(yuan);
                int captured = yuan;
                card.MouseLeftButtonUp += delegate { SelectAmountTier(captured); };
                _amountTierCards[yuan] = card;
                tierGrid.Children.Add(card);
            }
            payStack.Children.Add(tierGrid);

            Grid payActionGrid = new Grid();
            payActionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            payActionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            payActionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _alipayMethodCard = CreatePayMethodCard("支付宝 Alipay", "花呗 / 余额扫码", "#0284C7");
            _alipayMethodCard.Margin = new Thickness(0, 0, 8, 0);
            _alipayMethodCard.MouseLeftButtonUp += delegate { SelectPayMethod("alipay"); };

            _wxpayMethodCard = CreatePayMethodCard("微信支付 WeChat", "微信扫一扫", "#10B981");
            _wxpayMethodCard.Margin = new Thickness(0, 0, 10, 0);
            _wxpayMethodCard.MouseLeftButtonUp += delegate { SelectPayMethod("wxpay"); };

            _createOrderBtn = ThemeControls.CreateAccentCoralButton("立即充值 ¥50", new Thickness(26, 10.5, 26, 10.5), 8);
            _createOrderBtn.FontSize = 13.5;
            _createOrderBtn.Click += OnCreateRechargeOrderClick;

            Grid.SetColumn(_alipayMethodCard, 0);
            Grid.SetColumn(_wxpayMethodCard, 1);
            Grid.SetColumn(_createOrderBtn, 2);
            payActionGrid.Children.Add(_alipayMethodCard);
            payActionGrid.Children.Add(_wxpayMethodCard);
            payActionGrid.Children.Add(_createOrderBtn);
            payStack.Children.Add(payActionGrid);

            // Active Order Polling Banner
            _activeOrderCard = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(13, 10, 13, 10),
                Margin = new Thickness(0, 11, 0, 0),
                Visibility = Visibility.Collapsed
            };
            _activeOrderCard.SetResourceReference(Border.BackgroundProperty, "SubtleBg");
            _activeOrderCard.SetResourceReference(Border.BorderBrushProperty, "CardBorder");

            DockPanel orderDock = new DockPanel();
            StackPanel orderBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _reopenPayUrlBtn = ThemeControls.CreateCompactChipButton("打开收银台 ↗");
            _reopenPayUrlBtn.Click += delegate
            {
                string targetUrl = GetOrderLaunchUrl(_activeOrder);
                if (!string.IsNullOrEmpty(targetUrl)) OpenUrlSafely(targetUrl);
            };
            _verifyOrderNowBtn = ThemeControls.CreatePrimaryButton("我已支付", new Thickness(12, 5, 12, 5), 6);
            _verifyOrderNowBtn.FontSize = 12;
            _verifyOrderNowBtn.Margin = new Thickness(6, 0, 0, 0);
            _verifyOrderNowBtn.Click += OnVerifyOrderNowClick;

            _cancelOrderBtn = ThemeControls.CreateCompactChipButton("取消");
            _cancelOrderBtn.Margin = new Thickness(6, 0, 0, 0);
            _cancelOrderBtn.Click += OnCancelActiveOrderClick;

            orderBtns.Children.Add(_reopenPayUrlBtn);
            orderBtns.Children.Add(_verifyOrderNowBtn);
            orderBtns.Children.Add(_cancelOrderBtn);
            DockPanel.SetDock(orderBtns, Dock.Right);

            StackPanel orderTexts = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
            _activeOrderTitleText = new TextBlock
            {
                Text = "等待扫码支付…",
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap
            };
            _activeOrderTitleText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            _activeOrderDetailText = new TextBlock
            {
                Text = "",
                FontSize = 11.5,
                Margin = new Thickness(0, 2, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            _activeOrderDetailText.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            orderTexts.Children.Add(_activeOrderTitleText);
            orderTexts.Children.Add(_activeOrderDetailText);

            orderDock.Children.Add(orderBtns);
            orderDock.Children.Add(orderTexts);
            _activeOrderCard.Child = orderDock;
            payStack.Children.Add(_activeOrderCard);

            payCard.Child = payStack;
            stack.Children.Add(payCard);

            // Card C: Redeem Code & Support
            Border redeemCard = ThemeControls.CreateStudioCard(new Thickness(0), new Thickness(16, 12, 16, 12));
            StackPanel redeemStack = new StackPanel();
            Grid redeemGrid = new Grid();
            redeemGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            redeemGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            redeemGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock rLabel = new TextBlock
            {
                Text = "卡密兑换",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            rLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");

            _redeemCodeBox = ThemeControls.CreateStudioTextBox("输入兑换码 / 充值卡密（需先在上方登录账户）");
            _redeemCodeBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) OnRedeemCodeClick(s, e);
            };
            _redeemBtn = ThemeControls.CreatePrimaryButton("立即核销", new Thickness(18, 8, 18, 8));
            _redeemBtn.Margin = new Thickness(8, 0, 0, 0);
            _redeemBtn.Click += OnRedeemCodeClick;

            Grid.SetColumn(rLabel, 0);
            Grid.SetColumn(_redeemCodeBox, 1);
            Grid.SetColumn(_redeemBtn, 2);
            redeemGrid.Children.Add(rLabel);
            redeemGrid.Children.Add(_redeemCodeBox);
            redeemGrid.Children.Add(_redeemBtn);
            redeemStack.Children.Add(redeemGrid);

            DockPanel supportRow = new DockPanel { Margin = new Thickness(0, 9, 0, 0) };
            StackPanel supportBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Button copyQqBtn = ThemeControls.CreateCompactChipButton("复制客服 QQ：" + Constants.SupportQq);
            copyQqBtn.Click += delegate
            {
                try
                {
                    Clipboard.SetText(Constants.SupportQq);
                    _rechargeStatusText.Text = "已复制官方客服 QQ：" + Constants.SupportQq;
                }
                catch { }
            };
            Button ordersWebBtn = ThemeControls.CreateCompactChipButton("历史订单 ↗");
            ordersWebBtn.Margin = new Thickness(6, 0, 0, 0);
            ordersWebBtn.Click += delegate { OpenUrlSafely(Constants.WebOrdersUrl); };
            supportBtns.Children.Add(copyQqBtn);
            supportBtns.Children.Add(ordersWebBtn);
            DockPanel.SetDock(supportBtns, Dock.Right);

            _rechargeStatusText = new TextBlock
            {
                Text = "登录账户后可直接发起扫码充值或兑换卡密，支付完成后余额自动刷新。",
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 10, 0)
            };
            _rechargeStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            supportRow.Children.Add(supportBtns);
            supportRow.Children.Add(_rechargeStatusText);
            redeemStack.Children.Add(supportRow);

            redeemCard.Child = redeemStack;
            stack.Children.Add(redeemCard);

            SelectAmountTier(50);
            SelectPayMethod("alipay");

            sv.Content = stack;
            return sv;
        }

        private Border CreateAmountTierCard(int yuan)
        {
            Border b = new Border
            {
                BorderThickness = new Thickness(1.3),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(13, 9, 13, 9),
                Margin = new Thickness(4),
                Cursor = Cursors.Hand
            };
            b.SetResourceReference(Border.BackgroundProperty, "TileIdleBg");
            b.SetResourceReference(Border.BorderBrushProperty, "TileIdleBorder");

            Grid g = new Grid();
            StackPanel sp = new StackPanel();
            TextBlock yTxt = new TextBlock
            {
                Text = string.Format(CultureInfo.InvariantCulture, "¥ {0}", yuan),
                FontSize = 17.5,
                FontWeight = FontWeights.Bold
            };
            yTxt.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");

            TextBlock dTxt = new TextBlock
            {
                Text = string.Format(CultureInfo.InvariantCulture, "实到账 ${0}.00", yuan),
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Margin = new Thickness(0, 2, 0, 0)
            };
            dTxt.SetResourceReference(TextBlock.ForegroundProperty, "SuccessText");

            sp.Children.Add(yTxt);
            sp.Children.Add(dTxt);
            g.Children.Add(sp);

            if (yuan == 50 || yuan == 100)
            {
                Border badge = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5.5, 1, 5.5, 1),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top
                };
                badge.SetResourceReference(Border.BackgroundProperty, "TagRecBg");
                TextBlock bt = new TextBlock
                {
                    Text = yuan == 100 ? "主力档" : "热门",
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold
                };
                bt.SetResourceReference(TextBlock.ForegroundProperty, "TagRecText");
                badge.Child = bt;
                g.Children.Add(badge);
            }

            b.Child = g;
            return b;
        }

        private static Border CreatePayMethodCard(string title, string sub, string dotHex)
        {
            Border b = new Border
            {
                BorderThickness = new Thickness(1.3),
                CornerRadius = new CornerRadius(8.5),
                Padding = new Thickness(12, 7.5, 12, 7.5),
                Cursor = Cursors.Hand
            };
            b.SetResourceReference(Border.BackgroundProperty, "TileIdleBg");
            b.SetResourceReference(Border.BorderBrushProperty, "TileIdleBorder");

            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Ellipse dot = new Ellipse
            {
                Width = 9,
                Height = 9,
                Fill = ThemeControls.Brush(dotHex),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 9, 0)
            };
            StackPanel col = new StackPanel();
            TextBlock t = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 12.5 };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            TextBlock s = new TextBlock { Text = sub, FontSize = 11, Margin = new Thickness(0, 1, 0, 0) };
            s.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            col.Children.Add(t);
            col.Children.Add(s);
            row.Children.Add(dot);
            row.Children.Add(col);
            b.Child = row;
            return b;
        }

        private void SelectAmountTier(int yuan)
        {
            _selectedAmountYuan = yuan;
            foreach (KeyValuePair<int, Border> kv in _amountTierCards)
            {
                bool active = (kv.Key == yuan);
                kv.Value.SetResourceReference(Border.BackgroundProperty, active ? "TileSelectedBg" : "TileIdleBg");
                kv.Value.SetResourceReference(Border.BorderBrushProperty, active ? "TileSelectedBorder" : "TileIdleBorder");
            }
            if (_createOrderBtn != null)
            {
                _createOrderBtn.Content = string.Format(CultureInfo.InvariantCulture, "立即充值 ¥{0}", yuan);
            }
        }

        private void SelectPayMethod(string method)
        {
            if (method == "alipay" && !_alipayAvailable && _wxpayAvailable)
            {
                if (_rechargeStatusText != null) _rechargeStatusText.Text = "当前支付宝通道暂未开放，已为您保持微信支付。";
                method = "wxpay";
            }
            else if (method == "wxpay" && !_wxpayAvailable && _alipayAvailable)
            {
                if (_rechargeStatusText != null) _rechargeStatusText.Text = "当前微信支付通道暂未开放，已为您保持支付宝。";
                method = "alipay";
            }

            _selectedPayMethod = method;
            bool isAli = (method == "alipay");
            _alipayMethodCard.SetResourceReference(Border.BackgroundProperty, isAli ? "TileSelectedBg" : "TileIdleBg");
            _alipayMethodCard.SetResourceReference(Border.BorderBrushProperty, isAli ? "TileSelectedBorder" : "TileIdleBorder");

            _wxpayMethodCard.SetResourceReference(Border.BackgroundProperty, !isAli ? "TileSelectedBg" : "TileIdleBg");
            _wxpayMethodCard.SetResourceReference(Border.BorderBrushProperty, !isAli ? "TileSelectedBorder" : "TileIdleBorder");
        }

        // ==================== PAGE 1 LOGIC ====================

        private void ToggleShowPlainKey()
        {
            _showPlainKey = !_showPlainKey;
            _eyeToggleIcon.Data = Geometry.Parse(_showPlainKey ? ThemeControls.IconEyeOff : ThemeControls.IconEye);
            _syncingKeyBoxes = true;
            try
            {
                if (_showPlainKey)
                {
                    _plainKeyBox.Text = _passwordBox.Password;
                    _passwordBox.Visibility = Visibility.Collapsed;
                    _plainKeyBox.Visibility = Visibility.Visible;
                    _plainKeyBox.Focus();
                    _plainKeyBox.CaretIndex = _plainKeyBox.Text.Length;
                }
                else
                {
                    _passwordBox.Password = _plainKeyBox.Text;
                    _plainKeyBox.Visibility = Visibility.Collapsed;
                    _passwordBox.Visibility = Visibility.Visible;
                    _passwordBox.Focus();
                }
            }
            finally
            {
                _syncingKeyBoxes = false;
            }
        }

        private string GetTypedKey()
        {
            return (_showPlainKey ? _plainKeyBox.Text : _passwordBox.Password).Trim();
        }

        private void SetTypedKeyProgrammatically(string key)
        {
            _syncingKeyBoxes = true;
            try
            {
                _passwordBox.Password = key ?? string.Empty;
                _plainKeyBox.Text = key ?? string.Empty;
            }
            finally
            {
                _syncingKeyBoxes = false;
            }
        }

        private void OnPasswordBoxChanged(object sender, RoutedEventArgs e)
        {
            if (_syncingKeyBoxes) return;
            OnKeyEdited(_passwordBox.Password);
        }

        private void OnPlainKeyBoxChanged(object sender, TextChangedEventArgs e)
        {
            if (_syncingKeyBoxes) return;
            OnKeyEdited(_plainKeyBox.Text);
        }

        private void OnKeyEdited(string raw)
        {
            string trimmed = (raw ?? string.Empty).Trim();
            if (!string.Equals(trimmed, _verifiedKey, StringComparison.Ordinal) && !string.IsNullOrEmpty(_verifiedKey))
            {
                _statusText.Text = "密钥已修改，请重新点击「确定 · 探测模型」验证。";
            }
            SyncTab1GroupBarVisual();
            UpdateSwitchButtonState();
        }

        private void OnClearKeyClick(object sender, RoutedEventArgs e)
        {
            SetTypedKeyProgrammatically(string.Empty);
            _verifiedKey = string.Empty;
            _modelItems.Clear();
            _modelCardMap.Clear();
            _modelGrid.Children.Clear();
            _modelEmptyState.Visibility = Visibility.Visible;
            _modelEmptyHint.Text = "输入已清空 · 请粘贴 API Key 并点击「确定 · 探测模型」。";
            _defaultModelCombo.ItemsSource = null;
            _defaultModelCombo.IsEnabled = false;
            _selectChatBtn.IsEnabled = false;
            _selectAllBtn.IsEnabled = false;
            _selectNoneBtn.IsEnabled = false;
            _checkedCountText.Text = "等待探测";
            _checkedCountText.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            _balanceDot.Fill = ThemeControls.Brush("#9CA3AF");
            _balanceText.Text = "尚未验证密钥 · 点击「确定 · 探测模型」将自动查询余额与可用模型";
            _balanceText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            _statusText.Text = "已清空输入。";
            UpdateSwitchButtonState();
        }

        private void RefreshCodexDetection(bool announce)
        {
            if (announce) _statusText.Text = "正在检测本机 Codex 环境…";
            Task.Run(delegate
            {
                CodexExecutable found = CodexEnvironment.ResolveCodex();
                RunOnUi(delegate
                {
                    _codex = found;
                    if (_codex != null)
                    {
                        _codexStatusDot.Fill = ThemeControls.Brush("#10B981");
                        _codexStatusText.Text = _codex.Version;
                        _installCodexBtn.Visibility = Visibility.Collapsed;
                        if (announce)
                        {
                            _statusText.Text = "已识别本机 Codex：" + _codex.Version;
                        }
                    }
                    else
                    {
                        _codexStatusDot.Fill = ThemeControls.Brush("#F59E0B");
                        _codexStatusText.Text = "未检测到 Codex";
                        _installCodexBtn.Visibility = Visibility.Visible;
                        _statusText.Text = "尚未安装 Codex，可点击左下角「一键安装 Codex」。";
                    }
                    UpdateSwitchButtonState();
                });
            });
        }

        private void OnInstallCodexClick(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;

            SetBusy(true, "正在重新扫描本机 Codex 环境…");
            Task.Run(delegate
            {
                CodexExecutable alreadyInstalled = CodexEnvironment.ResolveCodex();
                RunOnUi(delegate
                {
                    if (alreadyInstalled != null)
                    {
                        _codex = alreadyInstalled;
                        SetBusy(false, null);
                        _codexStatusDot.Fill = ThemeControls.Brush("#10B981");
                        _codexStatusText.Text = _codex.Version;
                        _installCodexBtn.Visibility = Visibility.Collapsed;
                        _statusText.Text = "已识别本机 Codex：" + _codex.Version;
                        UpdateSwitchButtonState();
                        return;
                    }

                    SetBusy(false, null);
                    MessageBoxResult confirm = MessageBox.Show(
                        this,
                        "将打开安装窗口为您自动安装官方 OpenAI Codex 内核（优先走国内高速镜像，无需配置 Node.js 与代理；安装完成后自动识别）。\n\n是否立即开始安装？",
                        "一键安装官方 Codex",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);
                    if (confirm != MessageBoxResult.Yes) return;

                    SetBusy(true, "正在拉起国内加速安装器安装官方 Codex CLI…");
                    Task.Run(delegate
                    {
                        string err = string.Empty;
                        string tempScript = null;
                        try
                        {
                            tempScript = CodexEnvironment.WriteTemporaryInstallScript();
                            ProcessStartInfo psi = new ProcessStartInfo
                            {
                                FileName = "powershell.exe",
                                Arguments = "-NoProfile -ExecutionPolicy Bypass -File " + CodexEnvironment.QuoteWindowsArg(tempScript),
                                UseShellExecute = true
                            };
                            using (Process p = Process.Start(psi))
                            {
                                if (p != null) p.WaitForExit();
                            }
                        }
                        catch (Exception ex)
                        {
                            err = ex.Message;
                        }
                        finally
                        {
                            if (!string.IsNullOrEmpty(tempScript))
                            {
                                try { if (File.Exists(tempScript)) File.Delete(tempScript); } catch { }
                            }
                        }

                        CodexExecutable detected = CodexEnvironment.ResolveCodex();
                        RunOnUi(delegate
                        {
                            _codex = detected;
                            SetBusy(false, null);
                            if (_codex != null)
                            {
                                _codexStatusDot.Fill = ThemeControls.Brush("#10B981");
                                _codexStatusText.Text = _codex.Version;
                                _installCodexBtn.Visibility = Visibility.Collapsed;
                                _statusText.Text = "Codex 安装成功：" + _codex.Version;
                            }
                            else
                            {
                                string msg = string.IsNullOrWhiteSpace(err)
                                    ? "安装窗口已结束，但暂未识别到 codex 可执行文件。您可以检查网络连接后重试，或直接在微软商店（Microsoft Store）搜索安装 ChatGPT 桌面端后再点左下角刷新按钮。"
                                    : "启动安装器失败：" + err;
                                _statusText.Text = msg;
                                MessageBox.Show(this, msg, "安装未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
                            }
                            UpdateSwitchButtonState();
                        });
                    });
                });
            });
        }

        private void OnConfirmKeyClick(object sender, RoutedEventArgs e)
        {
            ProbeKeyModelsAndBalance(GetTypedKey(), false);
        }

        private void ProbeKeyModelsAndBalance(string key, bool silentOnError = false)
        {
            if (_isBusy) return;
            key = (key ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(key))
            {
                if (!silentOnError)
                    MessageBox.Show(this, "请先输入中转站 API Key。", "缺少 API Key", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (key.Length < 8)
            {
                if (!silentOnError)
                    MessageBox.Show(this, "API Key 长度不完整，请粘贴完整的密钥。", "Key 格式不完整", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SetTypedKeyProgrammatically(key);
            SyncTab1GroupBarVisual();
            SetBusy(true, "正在向中转站探测可用模型并同步余额…");
            _balanceText.Text = "正在自动同步账户余额与额度…";
            _balanceText.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");

            Task.Run(delegate
            {
                Task<ApiResult<List<string>>> modelsTask = Task.Run(() => LongxiaApiClient.FetchModels(key));
                Task<ApiResult<string>> balanceTask = Task.Run(() => LongxiaApiClient.FetchBalanceSummary(key));
                Task.WaitAll(modelsTask, balanceTask);

                ApiResult<List<string>> modelsRes = modelsTask.Result;
                ApiResult<string> balanceRes = balanceTask.Result;

                RunOnUi(delegate
                {
                    SetBusy(false, null);

                    if (balanceRes.Ok)
                    {
                        _balanceDot.Fill = ThemeControls.Brush("#10B981");
                        _balanceText.Text = balanceRes.Data;
                        _balanceText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
                    }
                    else
                    {
                        _balanceDot.Fill = ThemeControls.Brush("#EF4444");
                        _balanceText.Text = "余额查询：" + balanceRes.ErrorMessage;
                        _balanceText.SetResourceReference(TextBlock.ForegroundProperty, "DangerText");
                    }

                    if (!modelsRes.Ok)
                    {
                        _verifiedKey = string.Empty;
                        _statusText.Text = modelsRes.ErrorMessage;
                        UpdateSwitchButtonState();
                        if (!silentOnError)
                        {
                            MessageBox.Show(this, modelsRes.ErrorMessage, "模型探测失败", MessageBoxButton.OK, MessageBoxImage.Error);
                        }
                        return;
                    }

                    _verifiedKey = key;
                    PopulateModelChecklist(modelsRes.Data, key);
                    RememberCurrentVerifiedKeyState(balanceRes.Ok ? balanceRes.Data : null);
                    SyncTab1GroupBarVisual();
                    _statusText.Text = string.Format(
                        CultureInfo.InvariantCulture,
                        "已探测 {0} 个可用模型 · 勾选记忆已同步，可随时「应用并登录 Codex」",
                        modelsRes.Data.Count);
                    UpdateSwitchButtonState();
                });
            });
        }

        private void RefreshVerifiedKeyBalanceSilently()
        {
            string key = _verifiedKey;
            if (string.IsNullOrWhiteSpace(key)) return;
            Task.Run(delegate
            {
                ApiResult<string> bRes = LongxiaApiClient.FetchBalanceSummary(key);
                if (bRes.Ok)
                {
                    RunOnUi(delegate
                    {
                        _balanceDot.Fill = ThemeControls.Brush("#10B981");
                        _balanceText.Text = bRes.Data;
                        _balanceText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
                    });
                }
            });
        }

        private void PopulateModelChecklist(List<string> models, string keyForMemory = null)
        {
            if (models == null) models = new List<string>();
            SavedKeyEntry remembered = !string.IsNullOrEmpty(keyForMemory)
                ? AppStateStore.FindKeyEntry(_appState, keyForMemory)
                : null;
            HashSet<string> rememberedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (remembered != null && remembered.SelectedModels != null)
            {
                for (int r = 0; r < remembered.SelectedModels.Count; r++)
                {
                    rememberedSet.Add(remembered.SelectedModels[r]);
                }
            }

            _updatingCheckStates = true;
            try
            {
                _modelItems.Clear();
                _modelCardMap.Clear();
                _modelGrid.Children.Clear();
                _modelEmptyState.Visibility = models.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

                for (int i = 0; i < models.Count; i++)
                {
                    string slug = models[i];
                    ModelItemViewModel vm = new ModelItemViewModel
                    {
                        Slug = slug,
                        IsAuxModel = LongxiaApiClient.IsNonChatOrAuxModel(slug),
                        TagText = LongxiaApiClient.GetModelBadge(slug),
                        IsSelected = rememberedSet.Contains(slug)
                    };
                    vm.PropertyChanged += OnModelItemCheckedChanged;
                    _modelItems.Add(vm);

                    Border card = CreateModelCardControl(vm);
                    _modelCardMap[slug] = card;
                    _modelGrid.Children.Add(card);
                }
            }
            finally
            {
                _updatingCheckStates = false;
            }

            _selectChatBtn.IsEnabled = _modelItems.Count > 0;
            _selectAllBtn.IsEnabled = _modelItems.Count > 0;
            _selectNoneBtn.IsEnabled = _modelItems.Count > 0;
            ApplyModelFilter();
            RefreshSelectedModelsSummary(remembered != null ? remembered.DefaultModel : null);
        }

        private Border CreateModelCardControl(ModelItemViewModel vm)
        {
            Border card = new Border
            {
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(8.5),
                Padding = new Thickness(11, 8, 11, 8),
                Margin = new Thickness(4, 0, 4, 7),
                Cursor = Cursors.Hand
            };
            card.SetResourceReference(Border.BackgroundProperty, "TileIdleBg");
            card.SetResourceReference(Border.BorderBrushProperty, "TileIdleBorder");

            DockPanel dock = new DockPanel();
            Border checkBoxVisual = ThemeControls.CreateVectorCheckIndicator(vm.IsSelected);
            dock.Children.Add(checkBoxVisual);

            if (!string.IsNullOrEmpty(vm.TagText))
            {
                bool isRec = (vm.TagText == "主力推荐");
                Border badge = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1.5, 6, 1.5),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, 0, 0)
                };
                badge.SetResourceReference(Border.BackgroundProperty, isRec ? "TagRecBg" : "TagAuxBg");

                TextBlock bt = new TextBlock
                {
                    Text = isRec ? "推荐" : vm.TagText,
                    FontSize = 10.5,
                    FontWeight = isRec ? FontWeights.SemiBold : FontWeights.Normal
                };
                bt.SetResourceReference(TextBlock.ForegroundProperty, isRec ? "TagRecText" : "TagAuxText");
                badge.Child = bt;
                DockPanel.SetDock(badge, Dock.Right);
                dock.Children.Add(badge);
            }

            TextBlock slugLabel = new TextBlock
            {
                Text = vm.Slug,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            slugLabel.SetResourceReference(TextBlock.ForegroundProperty, vm.IsAuxModel ? "TextSecondary" : "TextPrimary");
            dock.Children.Add(slugLabel);
            card.Child = dock;

            Action syncVisual = delegate
            {
                ThemeControls.UpdateVectorCheckIndicator(checkBoxVisual, vm.IsSelected);
                card.SetResourceReference(Border.BackgroundProperty, vm.IsSelected ? "TileSelectedBg" : "TileIdleBg");
                card.SetResourceReference(Border.BorderBrushProperty, vm.IsSelected ? "TileSelectedBorder" : "TileIdleBorder");
                slugLabel.FontWeight = vm.IsSelected ? FontWeights.SemiBold : FontWeights.Medium;
                slugLabel.SetResourceReference(TextBlock.ForegroundProperty, vm.IsSelected ? "TextPrimary" : (vm.IsAuxModel ? "TextSecondary" : "TextPrimary"));
            };

            vm.PropertyChanged += delegate { syncVisual(); };
            card.MouseEnter += delegate
            {
                if (!vm.IsSelected) card.SetResourceReference(Border.BorderBrushProperty, "TileHoverBorder");
            };
            card.MouseLeave += delegate
            {
                if (!vm.IsSelected) card.SetResourceReference(Border.BorderBrushProperty, "TileIdleBorder");
            };
            card.MouseLeftButtonUp += delegate
            {
                vm.IsSelected = !vm.IsSelected;
            };

            return card;
        }

        private void ApplyModelFilter()
        {
            if (_modelItems.Count == 0) return;
            string kw = (_modelSearchBox.Text ?? string.Empty).Trim();
            int visibleCount = 0;
            foreach (ModelItemViewModel item in _modelItems)
            {
                Border card;
                if (_modelCardMap.TryGetValue(item.Slug, out card))
                {
                    bool show = string.IsNullOrEmpty(kw) || item.Slug.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0;
                    card.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                    if (show) visibleCount++;
                }
            }
            if (visibleCount == 0)
            {
                _modelEmptyHint.Text = "未找到包含“" + kw + "”的模型。";
                _modelEmptyState.Visibility = Visibility.Visible;
            }
            else
            {
                _modelEmptyState.Visibility = Visibility.Collapsed;
            }
        }

        private void SetSelectionMode(string mode)
        {
            _updatingCheckStates = true;
            try
            {
                foreach (ModelItemViewModel item in _modelItems)
                {
                    if (mode == "all") item.IsSelected = true;
                    else if (mode == "none") item.IsSelected = false;
                    else if (mode == "chat") item.IsSelected = !item.IsAuxModel;
                }
            }
            finally
            {
                _updatingCheckStates = false;
            }
            RefreshSelectedModelsSummary(null);
            RememberCurrentVerifiedKeyState(null);
        }

        private void OnModelItemCheckedChanged(object sender, PropertyChangedEventArgs e)
        {
            if (_updatingCheckStates) return;
            RefreshSelectedModelsSummary(null);
            RememberCurrentVerifiedKeyState(null);
        }

        private void OnDefaultModelSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingCheckStates) return;
            RememberCurrentVerifiedKeyState(null);
        }

        private void RefreshSelectedModelsSummary(string preferredRememberedDefault = null)
        {
            List<string> selected = _modelItems.Where(m => m.IsSelected).Select(m => m.Slug).ToList();
            _checkedCountText.Text = string.Format(
                CultureInfo.InvariantCulture,
                "已选 {0} / {1}",
                selected.Count,
                _modelItems.Count);
            _checkedCountText.SetResourceReference(TextBlock.ForegroundProperty, selected.Count > 0 ? "AccentCoral" : "TextMuted");

            string prevDefault = !string.IsNullOrEmpty(preferredRememberedDefault)
                ? preferredRememberedDefault
                : (_defaultModelCombo.SelectedItem as string);
            string currentCfgModel = CodexConfigEditor.ReadCurrentModel(System.IO.Path.Combine(_codexHome, "config.toml"));

            _defaultModelCombo.ItemsSource = selected;
            _defaultModelCombo.IsEnabled = selected.Count > 0;

            if (selected.Count > 0)
            {
                if (!string.IsNullOrEmpty(prevDefault) && selected.Contains(prevDefault))
                    _defaultModelCombo.SelectedItem = prevDefault;
                else if (!string.IsNullOrEmpty(currentCfgModel) && selected.Contains(currentCfgModel))
                    _defaultModelCombo.SelectedItem = currentCfgModel;
                else
                    _defaultModelCombo.SelectedIndex = 0;
            }
            else
            {
                _defaultModelCombo.SelectedIndex = -1;
            }

            UpdateSwitchButtonState();
        }

        private void UpdateSwitchButtonState()
        {
            if (_switchLoginBtn == null) return;
            string currentKey = GetTypedKey();
            bool keyVerified = !string.IsNullOrEmpty(_verifiedKey) && string.Equals(currentKey, _verifiedKey, StringComparison.Ordinal);
            bool hasChecked = _modelItems.Any(m => m.IsSelected);
            _switchLoginBtn.IsEnabled = !_isBusy && keyVerified && hasChecked;
        }

        private void OnSwitchLoginClick(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;

            string key = GetTypedKey();
            if (string.IsNullOrEmpty(_verifiedKey) || !string.Equals(key, _verifiedKey, StringComparison.Ordinal))
            {
                MessageBox.Show(this, "请先点击「确定 · 探测模型」验证当前 API Key 并勾选模型。", "请先验证密钥", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            List<string> selectedModels = _modelItems.Where(m => m.IsSelected).Select(m => m.Slug).ToList();
            if (selectedModels.Count == 0)
            {
                MessageBox.Show(this, "请至少勾选 1 个需要加入 Codex 的模型。", "未勾选模型", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string defaultModel = (_defaultModelCombo.SelectedItem as string) ?? selectedModels[0];
            if (!selectedModels.Contains(defaultModel)) defaultModel = selectedModels[0];

            List<string> envConflicts = CodexConfigEditor.DetectConflictingUserEnvVars();
            if (envConflicts.Count > 0)
            {
                MessageBoxResult cleanChoice = MessageBox.Show(
                    this,
                    "检测到您的 Windows 用户环境变量中存在旧的 " + string.Join(" / ", envConflicts.ToArray()) +
                    "，这可能会覆盖 Codex 配置导致中转站或新 Key 不生效。\n\n是否一并清理这些冲突的用户环境变量？（推荐选“是”）",
                    "发现环境变量冲突",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Warning);
                if (cleanChoice == MessageBoxResult.Cancel) return;
                if (cleanChoice == MessageBoxResult.Yes)
                {
                    try { CodexConfigEditor.ClearUserEnvVars(envConflicts); }
                    catch (Exception ex) { MessageBox.Show(this, "清理环境变量出错：" + ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning); }
                }
            }

            SetBusy(true, "正在生成所选模型目录并无损写入 Codex…");

            Task.Run(delegate
            {
                bool ok = false;
                string msg;
                try
                {
                    CodexExecutable codex = CodexEnvironment.ResolveCodex();
                    if (codex == null)
                    {
                        msg = "未检测到本机 Codex，请先点击左下角「一键安装 Codex」完成安装后再登录。";
                    }
                    else
                    {
                        string catalogPath = ModelCatalogBuilder.BuildAndWriteCatalog(codex.Path, _codexHome, selectedModels);
                        string configPath = System.IO.Path.Combine(_codexHome, "config.toml");
                        bool hadOriginalCfg = false;
                        string cfgBackup = null;
                        string authBackup = null;
                        bool modifiedFiles = false;
                        try
                        {
                            cfgBackup = CodexConfigEditor.UpdateConfigFileWithBackup(configPath, defaultModel, catalogPath, out hadOriginalCfg);
                            modifiedFiles = true;
                            authBackup = CodexConfigEditor.BackupAndResetAuthFile(_codexHome);

                            ApiResult<string> loginRes = CodexAuthRunner.RunLoginWithApiKey(codex.Path, _codexHome, key);
                            ok = loginRes.Ok;
                            if (!ok)
                            {
                                CodexConfigEditor.RestoreFromBackups(configPath, hadOriginalCfg, cfgBackup, _codexHome, authBackup);
                                msg = loginRes.ErrorMessage + "\n\n（已自动回滚恢复切换前的 config.toml 与 auth.json 登录状态，原有环境不受影响）";
                            }
                            else
                            {
                                msg = string.Format(
                                    CultureInfo.InvariantCulture,
                                    "切换成功！已指向龙虾 API，仅写入您勾选的 {0} 个模型（默认模型：{1}），并完整保留了原有个性化设置。\n\n请完全退出并重新打开 Codex 客户端生效。",
                                    selectedModels.Count,
                                    defaultModel);
                            }
                        }
                        catch
                        {
                            if (modifiedFiles)
                            {
                                CodexConfigEditor.RestoreFromBackups(configPath, hadOriginalCfg, cfgBackup, _codexHome, authBackup);
                            }
                            throw;
                        }
                    }
                }
                catch (Exception ex)
                {
                    ok = false;
                    msg = "切换失败：" + ex.Message;
                }

                RunOnUi(delegate
                {
                    SetBusy(false, ok ? "切换成功 · 重启 Codex 客户端即可生效" : "切换未完成");
                    if (ok)
                    {
                        _currentModelText.Text = "当前模型：" + defaultModel;
                        RememberCurrentVerifiedKeyState(null);
                        MessageBox.Show(this, msg, "切换成功", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else
                    {
                        RefreshCodexDetection(false);
                        MessageBox.Show(this, msg, "切换失败", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                });
            });
        }

        // ==================== PAGE 2 LOGIC (PORTAL / RECHARGE / REDEEM) ====================

        private async void OnPortalLoginClick(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            string email = (_loginEmailBox.Text ?? string.Empty).Trim();
            string pwd = _loginPasswordBox.Password ?? string.Empty;
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(pwd))
            {
                MessageBox.Show(this, "请输入您的龙虾 API 注册邮箱和登录密码。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            SetBusy(true, null);
            _pending2FaTempToken = null;
            _twoFaCodeBox.Clear();
            _twoFaPanel.Visibility = Visibility.Collapsed;
            _rechargeStatusText.Text = "正在读取官网验证设置…";
            var settings = await Task.Run(() => LongxiaPortalClient.VerificationKey());
            if (_isClosing) return;
            if (!settings.Ok)
            {
                SetBusy(false, null);
                _rechargeStatusText.Text = settings.ErrorMessage;
                return;
            }
            string proof = null;
            if (!string.IsNullOrEmpty(settings.Data))
            {
                try
                {
                    _rechargeStatusText.Text = "请在弹窗中完成安全验证…";
                    WebRuntime.Initialize();
                    var dialog = new PortalVerification(settings.Data) { Owner = this };
                    if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.Proof))
                    {
                        SetBusy(false, null);
                        _rechargeStatusText.Text = dialog.Failure ?? "已取消，本次未提交账户信息。";
                        return;
                    }
                    proof = dialog.Proof;
                }
                catch
                {
                    SetBusy(false, null);
                    _rechargeStatusText.Text = "无法打开验证窗口，请安装或修复 Microsoft Edge WebView2 运行时。";
                    return;
                }
            }
            if (_isClosing) return;
            _loginPasswordBox.Clear();
            _rechargeStatusText.Text = "正在登录龙虾账户并拉取密钥列表…";

            await Task.Run(delegate
            {
                ApiResult<PortalSession> res = LongxiaPortalClient.Login(email, pwd, proof);
                proof = null;
                pwd = null;
                List<AccountApiKeyItem> keys = null;
                List<UserGroupItem> groups = null;
                PortalCheckoutInfo checkout = null;
                if (res.Ok && !res.Data.Requires2FA)
                {
                    ApiResult<List<AccountApiKeyItem>> kRes = LongxiaPortalClient.FetchUserKeys(res.Data.AccessToken);
                    if (kRes.Ok) keys = kRes.Data;
                    ApiResult<List<UserGroupItem>> gRes = LongxiaPortalClient.FetchAvailableGroups(res.Data.AccessToken);
                    if (gRes.Ok) groups = gRes.Data;
                    ApiResult<PortalCheckoutInfo> cRes = LongxiaPortalClient.FetchCheckoutInfo(res.Data.AccessToken);
                    if (cRes.Ok) checkout = cRes.Data;
                }

                RunOnUi(delegate
                {
                    SetBusy(false, null);
                    if (!res.Ok)
                    {
                        if (res.ErrorCode == "TURNSTILE_VERIFICATION_FAILED")
                        {
                            _rechargeStatusText.Text = "网站未接受本次验证，请重新输入密码并点击登录，获取新的验证。";
                            return;
                        }
                        _rechargeStatusText.Text = "登录失败：" + res.ErrorMessage;
                        MessageBox.Show(this, res.ErrorMessage, "登录失败", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    if (res.Data.Requires2FA)
                    {
                        _pending2FaTempToken = res.Data.TempToken;
                        _twoFaPanel.Visibility = Visibility.Visible;
                        _twoFaCodeBox.Focus();
                        _rechargeStatusText.Text = "请输入 6 位两步验证码完成登录。";
                        return;
                    }

                    _loginPasswordBox.Password = string.Empty;
                    ApplyLoggedPortalSession(res.Data, keys, groups, checkout);
                });
            });
        }

        private void OnPortal2FaClick(object sender, RoutedEventArgs e)
        {
            if (_isBusy || string.IsNullOrEmpty(_pending2FaTempToken)) return;
            string code = (_twoFaCodeBox.Text ?? string.Empty).Trim();
            if (code.Length != 6)
            {
                MessageBox.Show(this, "请输入完整的 6 位两步验证码。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SetBusy(true, null);
            Task.Run(delegate
            {
                ApiResult<PortalSession> res = LongxiaPortalClient.Login2FA(_pending2FaTempToken, code);
                List<AccountApiKeyItem> keys = null;
                List<UserGroupItem> groups = null;
                PortalCheckoutInfo checkout = null;
                if (res.Ok)
                {
                    ApiResult<List<AccountApiKeyItem>> kRes = LongxiaPortalClient.FetchUserKeys(res.Data.AccessToken);
                    if (kRes.Ok) keys = kRes.Data;
                    ApiResult<List<UserGroupItem>> gRes = LongxiaPortalClient.FetchAvailableGroups(res.Data.AccessToken);
                    if (gRes.Ok) groups = gRes.Data;
                    ApiResult<PortalCheckoutInfo> cRes = LongxiaPortalClient.FetchCheckoutInfo(res.Data.AccessToken);
                    if (cRes.Ok) checkout = cRes.Data;
                }

                RunOnUi(delegate
                {
                    SetBusy(false, null);
                    if (!res.Ok)
                    {
                        _rechargeStatusText.Text = "两步验证失败：" + res.ErrorMessage;
                        MessageBox.Show(this, res.ErrorMessage, "两步验证失败", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }
                    _pending2FaTempToken = null;
                    _twoFaCodeBox.Text = string.Empty;
                    _twoFaPanel.Visibility = Visibility.Collapsed;
                    _loginPasswordBox.Password = string.Empty;
                    ApplyLoggedPortalSession(res.Data, keys, groups, checkout);
                });
            });
        }

        private void ApplyLoggedPortalSession(
            PortalSession session,
            List<AccountApiKeyItem> keys,
            List<UserGroupItem> groups,
            PortalCheckoutInfo checkout)
        {
            _portalSession = session;
            _loginFormPanel.Visibility = Visibility.Collapsed;
            _accountInfoPanel.Visibility = Visibility.Visible;

            _accountEmailText.Text = string.IsNullOrWhiteSpace(session.Email) ? ("UID #" + session.UserId) : session.Email;
            _accountBalanceValueText.Text = string.Format(CultureInfo.InvariantCulture, "${0:F2}", session.Balance);

            if (_appState != null && !_skipStartupNetwork)
            {
                if (!string.IsNullOrWhiteSpace(session.Email)) _appState.PortalEmail = session.Email;
                _appState.PortalAccessToken = session.AccessToken ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(session.RefreshToken)) _appState.PortalRefreshToken = session.RefreshToken;
                PersistStateBestEffort();
            }

            UpdateAvailableGroupsBinding(groups);
            UpdateAccountKeysBinding(keys, null);

            if (checkout != null)
            {
                _balanceDisabled = checkout.BalanceDisabled;
                _alipayAvailable = checkout.AlipayAvailable;
                _wxpayAvailable = checkout.WxpayAvailable;
                _alipayMethodCard.Opacity = _alipayAvailable ? 1.0 : 0.45;
                _wxpayMethodCard.Opacity = _wxpayAvailable ? 1.0 : 0.45;
                if (!_alipayAvailable && _wxpayAvailable)
                {
                    SelectPayMethod("wxpay");
                }
                else if (_alipayAvailable && !_wxpayAvailable)
                {
                    SelectPayMethod("alipay");
                }
            }
            else
            {
                _balanceDisabled = false;
                _alipayAvailable = true;
                _wxpayAvailable = true;
                _alipayMethodCard.Opacity = 1.0;
                _wxpayMethodCard.Opacity = 1.0;
            }

            SyncTab1GroupBarVisual();
            _rechargeStatusText.Text = _balanceDisabled
                ? "账户已连接（可自由切换密钥分组、使用卡密兑换或一键提取 API Key）。"
                : "账户已连接 · 支持切换任意 Key 所属分组、发起扫码充值，或一键将 Key 填入切号页。";
        }

        private bool IsAuthExpiredError(string errorCode)
        {
            if (string.IsNullOrEmpty(errorCode)) return false;
            return string.Equals(errorCode, "HTTP_401", StringComparison.OrdinalIgnoreCase)
                || string.Equals(errorCode, "UNAUTHORIZED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(errorCode, "INVALID_TOKEN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(errorCode, "TOKEN_EXPIRED", StringComparison.OrdinalIgnoreCase);
        }

        private void HandlePortalSessionExpired(string detail)
        {
            StopOrderPolling();
            _portalSession = null;
            _activeOrder = null;
            _accountKeys.Clear();
            _availableGroups.Clear();
            if (_appState != null && !_skipStartupNetwork)
            {
                _appState.PortalAccessToken = string.Empty;
                _appState.PortalRefreshToken = string.Empty;
                PersistStateBestEffort();
            }
            _activeOrderCard.Visibility = Visibility.Collapsed;
            _accountInfoPanel.Visibility = Visibility.Collapsed;
            _loginFormPanel.Visibility = Visibility.Visible;
            _accountKeysCombo.ItemsSource = null;
            _accountGroupCombo.ItemsSource = null;
            SyncTab1GroupBarVisual();
            _rechargeStatusText.Text = "登录会话已过期，请重新登录。";
            MessageBox.Show(this, string.IsNullOrWhiteSpace(detail) ? "龙虾账户登录已过期，请重新登录。" : detail, "登录已过期", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void RefreshLoggedPortalAccount(bool announce)
        {
            if (_portalSession == null || string.IsNullOrEmpty(_portalSession.AccessToken)) return;
            string token = _portalSession.AccessToken;
            long? keepKeyId = (_accountKeysCombo.SelectedItem as AccountApiKeyItem) != null
                ? (long?)((AccountApiKeyItem)_accountKeysCombo.SelectedItem).Id
                : null;

            Task.Run(delegate
            {
                ApiResult<PortalSession> prof = LongxiaPortalClient.FetchProfile(token);
                ApiResult<List<AccountApiKeyItem>> keys = LongxiaPortalClient.FetchUserKeys(token);
                ApiResult<List<UserGroupItem>> groups = LongxiaPortalClient.FetchAvailableGroups(token);
                RunOnUi(delegate
                {
                    if (!prof.Ok && IsAuthExpiredError(prof.ErrorCode))
                    {
                        HandlePortalSessionExpired(prof.ErrorMessage);
                        return;
                    }
                    if (prof.Ok && _portalSession != null)
                    {
                        _portalSession.Balance = prof.Data.Balance;
                        _accountBalanceValueText.Text = string.Format(CultureInfo.InvariantCulture, "${0:F2}", prof.Data.Balance);
                        if (announce)
                        {
                            _rechargeStatusText.Text = string.Format(CultureInfo.InvariantCulture, "余额与密钥列表已刷新：当前可用余额 ${0:F2}。", prof.Data.Balance);
                        }
                    }
                    if (groups.Ok) UpdateAvailableGroupsBinding(groups.Data);
                    if (keys.Ok) UpdateAccountKeysBinding(keys.Data, keepKeyId);
                    SyncTab1GroupBarVisual();
                });
            });
            RefreshVerifiedKeyBalanceSilently();
        }

        private void OnPortalLogoutClick(object sender, RoutedEventArgs e)
        {
            string oldRefresh = _portalSession != null ? _portalSession.RefreshToken : (_appState != null ? _appState.PortalRefreshToken : null);
            if (!string.IsNullOrWhiteSpace(oldRefresh))
            {
                Task.Run(delegate { LongxiaPortalClient.LogoutBestEffort(oldRefresh); });
            }
            StopOrderPolling();
            _portalSession = null;
            _activeOrder = null;
            _accountKeys.Clear();
            _availableGroups.Clear();
            if (_appState != null && !_skipStartupNetwork)
            {
                _appState.PortalAccessToken = string.Empty;
                _appState.PortalRefreshToken = string.Empty;
                PersistStateBestEffort();
            }
            _balanceDisabled = false;
            _alipayAvailable = true;
            _wxpayAvailable = true;
            _alipayMethodCard.Opacity = 1.0;
            _wxpayMethodCard.Opacity = 1.0;
            _activeOrderCard.Visibility = Visibility.Collapsed;
            _accountInfoPanel.Visibility = Visibility.Collapsed;
            _loginFormPanel.Visibility = Visibility.Visible;
            _accountKeysCombo.ItemsSource = null;
            _accountGroupCombo.ItemsSource = null;
            SyncTab1GroupBarVisual();
            _rechargeStatusText.Text = "已退出当前账户会话。";
        }

        private void OnApplyAccountKeyToSwitcherClick(object sender, RoutedEventArgs e)
        {
            AccountApiKeyItem selected = _accountKeysCombo.SelectedItem as AccountApiKeyItem;
            if (selected == null || string.IsNullOrWhiteSpace(selected.Key))
            {
                MessageBox.Show(this, "当前未选中可用的 API Key。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SwitchTab("switch");
            ProbeKeyModelsAndBalance(selected.Key, false);
        }

        private void OnCreateRechargeOrderClick(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            if (_portalSession == null || string.IsNullOrEmpty(_portalSession.AccessToken))
            {
                MessageBoxResult r = MessageBox.Show(
                    this,
                    "发起在线充值需要先在上方登录您的龙虾账户。\n\n• 选「是」：定位到邮箱框立即登录\n• 选「否」：在浏览器打开网页版充值中心",
                    "请先登录龙虾账户",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Information);
                if (r == MessageBoxResult.Yes) _loginEmailBox.Focus();
                else if (r == MessageBoxResult.No) OpenUrlSafely(Constants.WebPurchaseUrl);
                return;
            }
            if (_balanceDisabled)
            {
                MessageBox.Show(this, "当前站点暂未开放余额在线直充，请使用下方卡密兑换或联系客服。", "暂未开放直充", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if ((_selectedPayMethod == "alipay" && !_alipayAvailable) || (_selectedPayMethod == "wxpay" && !_wxpayAvailable))
            {
                MessageBox.Show(this, "当前所选支付通道暂未开放，请切换另一种支付方式或打开网页充值中心。", "支付通道不可用", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string token = _portalSession.AccessToken;
            int yuan = _selectedAmountYuan;
            string method = _selectedPayMethod;

            SetBusy(true, null);
            _rechargeStatusText.Text = string.Format(CultureInfo.InvariantCulture, "正在创建 ¥{0}（{1}）订单…", yuan, method == "alipay" ? "支付宝" : "微信支付");

            Task.Run(delegate
            {
                ApiResult<CreatedOrderInfo> res = LongxiaPortalClient.CreateBalanceOrder(token, yuan, method);
                RunOnUi(delegate
                {
                    SetBusy(false, null);
                    if (!res.Ok)
                    {
                        if (IsAuthExpiredError(res.ErrorCode))
                        {
                            HandlePortalSessionExpired(res.ErrorMessage);
                            return;
                        }
                        _rechargeStatusText.Text = "下单失败：" + res.ErrorMessage;
                        MessageBox.Show(this, res.ErrorMessage, "创建充值订单失败", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    CreatedOrderInfo order = res.Data;
                    _activeOrder = order;
                    string launchTarget = GetOrderLaunchUrl(order);

                    _activeOrderCard.SetResourceReference(Border.BackgroundProperty, "AccentSoftBg");
                    _activeOrderCard.SetResourceReference(Border.BorderBrushProperty, "AccentSoftBorder");
                    _activeOrderTitleText.SetResourceReference(TextBlock.ForegroundProperty, "AccentCoral");
                    _activeOrderTitleText.Text = string.Format(
                        CultureInfo.InvariantCulture,
                        "等待扫码支付：¥{0:F2}（{1}） · 每 3 秒自动检测",
                        order.PayAmount > 0 ? order.PayAmount : yuan,
                        method == "alipay" ? "支付宝" : "微信支付");
                    _activeOrderDetailText.Text = "订单号：" + order.OutTradeNo + " · 扫码完成后余额会自动同步刷新";
                    _verifyOrderNowBtn.Visibility = Visibility.Visible;
                    _cancelOrderBtn.Visibility = Visibility.Visible;
                    _cancelOrderBtn.IsEnabled = true;
                    _reopenPayUrlBtn.Visibility = !string.IsNullOrEmpty(launchTarget)
                        ? Visibility.Visible
                        : Visibility.Collapsed;
                    _activeOrderCard.Visibility = Visibility.Visible;

                    if (!string.IsNullOrEmpty(launchTarget))
                    {
                        OpenUrlSafely(launchTarget);
                    }

                    StartOrderPolling();
                    _rechargeStatusText.Text = "收银台已在浏览器打开，完成扫码后将自动到账并刷新余额。";
                });
            });
        }

        private void InitOrderPollTimer()
        {
            _orderPollTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(3)
            };
            _orderPollTimer.Tick += delegate { PollActiveOrderOnce(false); };
        }

        private void StartOrderPolling()
        {
            _orderPollTicks = 0;
            _orderPollTimer.Stop();
            _orderPollTimer.Start();
        }

        private void StopOrderPolling()
        {
            if (_orderPollTimer != null) _orderPollTimer.Stop();
        }

        private void PollActiveOrderOnce(bool manualVerify)
        {
            if (_pollingInFlight || _activeOrder == null || _portalSession == null) return;
            _orderPollTicks++;
            if (!manualVerify && _orderPollTicks > 300)
            {
                StopOrderPolling();
                return;
            }

            _pollingInFlight = true;
            string token = _portalSession.AccessToken;
            long orderId = _activeOrder.OrderId;
            string outTradeNo = _activeOrder.OutTradeNo;

            Task.Run(delegate
            {
                ApiResult<CreatedOrderInfo> res = manualVerify && !string.IsNullOrWhiteSpace(outTradeNo)
                    ? LongxiaPortalClient.VerifyOrderNow(token, outTradeNo)
                    : LongxiaPortalClient.QueryOrderStatus(token, orderId);

                RunOnUi(delegate
                {
                    _pollingInFlight = false;
                    if (!res.Ok)
                    {
                        if (IsAuthExpiredError(res.ErrorCode))
                        {
                            HandlePortalSessionExpired(res.ErrorMessage);
                            return;
                        }
                        if (manualVerify)
                        {
                            _rechargeStatusText.Text = "核实结果：" + res.ErrorMessage;
                        }
                        return;
                    }

                    string st = (res.Data.Status ?? string.Empty).ToUpperInvariant();
                    if (st == "COMPLETED" || st == "PAID")
                    {
                        StopOrderPolling();
                        _activeOrderCard.SetResourceReference(Border.BackgroundProperty, "SuccessSoftBg");
                        _activeOrderCard.SetResourceReference(Border.BorderBrushProperty, "SuccessBorder");
                        _activeOrderTitleText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessText");
                        _activeOrderTitleText.Text = string.Format(CultureInfo.InvariantCulture, "充值成功 · 订单 {0} 已到账", outTradeNo);
                        _activeOrderDetailText.Text = "您的钱包余额与切号页密钥额度均已自动刷新。";
                        _verifyOrderNowBtn.Visibility = Visibility.Collapsed;
                        _cancelOrderBtn.Visibility = Visibility.Collapsed;
                        _reopenPayUrlBtn.Visibility = Visibility.Collapsed;
                        _rechargeStatusText.Text = "充值已到账！";
                        RefreshLoggedPortalAccount(false);
                    }
                    else if (st == "CANCELLED" || st == "EXPIRED" || st == "FAILED")
                    {
                        StopOrderPolling();
                        _activeOrderCard.SetResourceReference(Border.BackgroundProperty, "SubtleBg");
                        _activeOrderCard.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
                        _activeOrderTitleText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
                        _activeOrderTitleText.Text = "订单已结束（" + st + "）";
                        _verifyOrderNowBtn.Visibility = Visibility.Collapsed;
                        _cancelOrderBtn.Visibility = Visibility.Collapsed;
                    }
                    else if (manualVerify)
                    {
                        _rechargeStatusText.Text = "订单当前仍为待支付（" + st + "），如刚完成付款请稍候 2~3 秒。";
                    }
                });
            });
        }

        private void OnVerifyOrderNowClick(object sender, RoutedEventArgs e)
        {
            PollActiveOrderOnce(true);
        }

        private void OnCancelActiveOrderClick(object sender, RoutedEventArgs e)
        {
            if (_cancellingOrder || _activeOrder == null || _portalSession == null) return;
            _cancellingOrder = true;
            _cancelOrderBtn.IsEnabled = false;
            long orderId = _activeOrder.OrderId;
            string token = _portalSession.AccessToken;
            StopOrderPolling();

            Task.Run(delegate
            {
                ApiResult<string> res = LongxiaPortalClient.CancelOrder(token, orderId);
                RunOnUi(delegate
                {
                    _cancellingOrder = false;
                    _cancelOrderBtn.IsEnabled = true;
                    if (res.Ok)
                    {
                        _activeOrder = null;
                        _activeOrderCard.Visibility = Visibility.Collapsed;
                        _rechargeStatusText.Text = "已取消待支付订单。";
                    }
                    else
                    {
                        if (IsAuthExpiredError(res.ErrorCode))
                        {
                            HandlePortalSessionExpired(res.ErrorMessage);
                            return;
                        }
                        _rechargeStatusText.Text = "取消未成功，正在重新核实订单状态：" + res.ErrorMessage;
                        StartOrderPolling();
                        PollActiveOrderOnce(false);
                    }
                });
            });
        }

        private void OnRedeemCodeClick(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            if (_portalSession == null || string.IsNullOrEmpty(_portalSession.AccessToken))
            {
                MessageBox.Show(this, "请先在上方登录您的龙虾账户后再核销兑换码。", "请先登录账户", MessageBoxButton.OK, MessageBoxImage.Information);
                _loginEmailBox.Focus();
                return;
            }
            string code = (_redeemCodeBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(code))
            {
                MessageBox.Show(this, "请输入兑换码 / 充值卡密。", "缺少兑换码", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string token = _portalSession.AccessToken;
            SetBusy(true, null);
            _rechargeStatusText.Text = "正在核销兑换码…";

            Task.Run(delegate
            {
                ApiResult<RedeemResultInfo> res = LongxiaPortalClient.RedeemCode(token, code);
                RunOnUi(delegate
                {
                    SetBusy(false, null);
                    if (!res.Ok)
                    {
                        if (IsAuthExpiredError(res.ErrorCode))
                        {
                            HandlePortalSessionExpired(res.ErrorMessage);
                            return;
                        }
                        _rechargeStatusText.Text = "兑换失败：" + res.ErrorMessage;
                        MessageBox.Show(this, res.ErrorMessage, "兑换失败", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    _redeemCodeBox.Text = string.Empty;
                    string successMsg = FormatRedeemSuccessMessage(res.Data);
                    _rechargeStatusText.Text = successMsg;
                    RefreshLoggedPortalAccount(false);
                    MessageBox.Show(this, successMsg, "兑换成功", MessageBoxButton.OK, MessageBoxImage.Information);
                });
            });
        }

        public static string FormatRedeemSuccessMessage(RedeemResultInfo info)
        {
            if (info == null) return "兑换成功！账户权益已更新。";
            string t = (info.Type ?? "balance").Trim().ToLowerInvariant();
            if (t == "subscription")
            {
                string grp = string.IsNullOrWhiteSpace(info.GroupName) ? string.Empty : ("（" + info.GroupName.Trim() + "）");
                string days = info.ValidityDays > 0
                    ? string.Format(CultureInfo.InvariantCulture, "，有效期 {0} 天", info.ValidityDays)
                    : string.Empty;
                return "兑换成功！已开通订阅套餐" + grp + days + "。";
            }
            if (t == "concurrency" || t == "admin_concurrency")
            {
                return string.Format(CultureInfo.InvariantCulture, "兑换成功！账户并发额度已增加 +{0:0}。", info.Value);
            }
            return string.Format(CultureInfo.InvariantCulture, "兑换成功！已到账余额：${0:F2}。", info.Value);
        }

        public static string GetOrderLaunchUrl(CreatedOrderInfo order)
        {
            if (order == null) return string.Empty;
            if (IsAllowedExternalHttpUrl(order.PayUrl)) return order.PayUrl.Trim();
            if (IsAllowedExternalHttpUrl(order.QrCode)) return order.QrCode.Trim();
            return string.Empty;
        }

        public static bool IsAllowedExternalHttpUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
            return uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp;
        }

        // ==================== v3.5 MEMORY, GROUP SWITCH, CONNECTIVITY & AUTO-UPDATE ====================

        private void InitializeFromPersistedState()
        {
            RefreshHistoryKeysCombo();
            if (_appState != null && !string.IsNullOrWhiteSpace(_appState.PortalEmail))
            {
                _loginEmailBox.Text = _appState.PortalEmail;
            }

            if (_skipStartupNetwork)
            {
                return;
            }

            RefreshCodexDetection(false);

            if (_appState != null && !string.IsNullOrWhiteSpace(_appState.ActiveKey))
            {
                string savedKey = _appState.ActiveKey.Trim();
                SetTypedKeyProgrammatically(savedKey);
                SavedKeyEntry entry = AppStateStore.FindKeyEntry(_appState, savedKey);
                if (entry != null && !string.IsNullOrWhiteSpace(entry.LastBalanceText))
                {
                    _balanceDot.Fill = ThemeControls.Brush("#10B981");
                    _balanceText.Text = entry.LastBalanceText + "（正在后台刷新…）";
                }
                ProbeKeyModelsAndBalance(savedKey, true);
            }

            if (_appState != null && _appState.RememberPortalLogin &&
                (!string.IsNullOrWhiteSpace(_appState.PortalAccessToken) || !string.IsNullOrWhiteSpace(_appState.PortalRefreshToken)))
            {
                RestorePortalSessionOnStartupAsync(_appState.PortalAccessToken, _appState.PortalRefreshToken);
            }

            _updateTimer.Tick += delegate { CheckUpdates(false); };
            ContentRendered += delegate { QueueUpdatePrompt(); };
            Activated += delegate { QueueUpdatePrompt(); };
            IsEnabledChanged += delegate { if (IsEnabled) QueueUpdatePrompt(); };
            StateChanged += delegate { QueueUpdatePrompt(); };
            CheckUpdates(false);
        }

        private void PersistStateBestEffort()
        {
            if (_appState == null || _skipStartupNetwork) return;
            AppStateStore.Save(_appState);
        }

        private void RememberCurrentVerifiedKeyState(string balanceOverride)
        {
            if (_appState == null || _skipStartupNetwork || string.IsNullOrWhiteSpace(_verifiedKey)) return;
            List<string> checkedModels = _modelItems.Where(m => m.IsSelected).Select(m => m.Slug).ToList();
            string defModel = _defaultModelCombo.SelectedItem as string;
            AccountApiKeyItem matchedAcctKey = FindAccountKeyBySecret(_verifiedKey);
            string nameHint = matchedAcctKey != null ? matchedAcctKey.Name : null;

            AppStateStore.UpsertKeyEntry(_appState, _verifiedKey, nameHint, checkedModels, defModel, balanceOverride);
            PersistStateBestEffort();
            RefreshHistoryKeysCombo();
        }

        private void RefreshHistoryKeysCombo()
        {
            if (_historyKeysCombo == null || _appState == null) return;
            _syncingHistoryCombo = true;
            try
            {
                List<SavedKeyEntry> snapshot = new List<SavedKeyEntry>(_appState.SavedKeys);
                _historyKeysCombo.ItemsSource = snapshot;
                _historyKeysCombo.IsEnabled = snapshot.Count > 0 && !_isBusy;

                string current = GetTypedKey();
                SavedKeyEntry match = null;
                for (int i = 0; i < snapshot.Count; i++)
                {
                    if (string.Equals(snapshot[i].PlainKey, current, StringComparison.Ordinal))
                    {
                        match = snapshot[i];
                        break;
                    }
                }
                _historyKeysCombo.SelectedItem = match;
                _removeHistoryKeyBtn.IsEnabled = (match != null || snapshot.Count > 0) && !_isBusy;
            }
            finally
            {
                _syncingHistoryCombo = false;
            }
        }

        private void OnHistoryKeySelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_syncingHistoryCombo || _isBusy) return;
            SavedKeyEntry entry = _historyKeysCombo.SelectedItem as SavedKeyEntry;
            if (entry == null || string.IsNullOrWhiteSpace(entry.PlainKey)) return;
            if (string.Equals(entry.PlainKey.Trim(), _verifiedKey, StringComparison.Ordinal)) return;

            ProbeKeyModelsAndBalance(entry.PlainKey, false);
        }

        private void OnCopyTypedKeyClick(object sender, RoutedEventArgs e)
        {
            string k = GetTypedKey();
            if (string.IsNullOrWhiteSpace(k))
            {
                _statusText.Text = "当前输入框为空，暂无可复制的 API Key。";
                return;
            }
            try
            {
                Clipboard.SetText(k);
                _statusText.Text = "已复制当前 API Key（" + AppStateStore.MaskKey(k) + "）到剪贴板。";
            }
            catch { }
        }

        private void OnRemoveHistoryKeyClick(object sender, RoutedEventArgs e)
        {
            if (_appState == null) return;
            SavedKeyEntry target = _historyKeysCombo.SelectedItem as SavedKeyEntry;
            string keyToRemove = target != null ? target.PlainKey : GetTypedKey();
            if (string.IsNullOrWhiteSpace(keyToRemove)) return;

            AppStateStore.RemoveKeyEntry(_appState, keyToRemove);
            PersistStateBestEffort();
            OnClearKeyClick(sender, e);
            RefreshHistoryKeysCombo();
            _statusText.Text = "已从本地加密记忆中忘却该密钥记录。";
        }

        private void OnConnectivityTestClick(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            string key = GetTypedKey();
            if (string.IsNullOrWhiteSpace(key) || key.Length < 8)
            {
                MessageBox.Show(this, "请先粘贴或选择需要测试的 API Key。", "缺少 API Key", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string targetModel = (_defaultModelCombo.SelectedItem as string);
            if (string.IsNullOrWhiteSpace(targetModel))
            {
                ModelItemViewModel firstChecked = _modelItems.FirstOrDefault(m => m.IsSelected && !m.IsAuxModel);
                if (firstChecked != null) targetModel = firstChecked.Slug;
            }

            SetBusy(true, "正在执行网关鉴权与真实流式首字延迟 (TTFT) 连通性测试…");
            _balanceDot.Fill = ThemeControls.Brush("#F59E0B");
            _balanceText.Text = "正在实测节点网关与模型流式响应速度…";
            _balanceText.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");

            Task.Run(delegate
            {
                ConnectivityTestResult testRes = LongxiaApiClient.RunConnectivityTest(key, targetModel);
                RunOnUi(delegate
                {
                    SetBusy(false, null);
                    if (testRes.FullPass)
                    {
                        _balanceDot.Fill = ThemeControls.Brush("#10B981");
                        _balanceText.Text = testRes.SummaryText;
                        _balanceText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessText");
                        _statusText.Text = string.Format(
                            CultureInfo.InvariantCulture,
                            "测速通过 · 网关 {0}ms / {1} 首字 {2}ms（总耗时 {3}ms）",
                            testRes.GatewayMs,
                            testRes.TestedModel,
                            testRes.FirstByteMs,
                            testRes.TotalMs);
                    }
                    else
                    {
                        _balanceDot.Fill = ThemeControls.Brush("#EF4444");
                        _balanceText.Text = testRes.SummaryText;
                        _balanceText.SetResourceReference(TextBlock.ForegroundProperty, "DangerText");
                        _statusText.Text = testRes.SummaryText;
                        MessageBox.Show(
                            this,
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "网关连接：{0}（{1}ms，可用模型 {2} 个）\n测试模型：{3}\n异常原因：{4}",
                                testRes.GatewayOk ? "正常" : "失败",
                                testRes.GatewayMs,
                                testRes.ModelCount,
                                string.IsNullOrEmpty(testRes.TestedModel) ? "未探测到模型" : testRes.TestedModel,
                                testRes.ErrorDetail ?? "未知错误"),
                            "连通性测试未完全通过",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                    }
                });
            });
        }

        private void RestorePortalSessionOnStartupAsync(string savedAccess, string savedRefresh)
        {
            Task.Run(delegate
            {
                string activeAccess = savedAccess;
                string activeRefresh = savedRefresh;
                ApiResult<PortalSession> prof = !string.IsNullOrWhiteSpace(activeAccess)
                    ? LongxiaPortalClient.FetchProfile(activeAccess)
                    : ApiResult<PortalSession>.Fail("无缓存令牌", "HTTP_401");

                if (!prof.Ok && IsAuthExpiredError(prof.ErrorCode) && !string.IsNullOrWhiteSpace(activeRefresh))
                {
                    ApiResult<PortalSession> renewed = LongxiaPortalClient.RefreshSession(activeRefresh);
                    if (renewed.Ok)
                    {
                        activeAccess = renewed.Data.AccessToken;
                        activeRefresh = renewed.Data.RefreshToken;
                        prof = LongxiaPortalClient.FetchProfile(activeAccess);
                    }
                }

                if (!prof.Ok)
                {
                    RunOnUi(delegate
                    {
                        if (_appState != null)
                        {
                            _appState.PortalAccessToken = string.Empty;
                            _appState.PortalRefreshToken = string.Empty;
                            PersistStateBestEffort();
                        }
                    });
                    return;
                }

                prof.Data.AccessToken = activeAccess;
                prof.Data.RefreshToken = activeRefresh;

                ApiResult<List<AccountApiKeyItem>> kRes = LongxiaPortalClient.FetchUserKeys(activeAccess);
                ApiResult<List<UserGroupItem>> gRes = LongxiaPortalClient.FetchAvailableGroups(activeAccess);
                ApiResult<PortalCheckoutInfo> cRes = LongxiaPortalClient.FetchCheckoutInfo(activeAccess);

                RunOnUi(delegate
                {
                    ApplyLoggedPortalSession(
                        prof.Data,
                        kRes.Ok ? kRes.Data : null,
                        gRes.Ok ? gRes.Data : null,
                        cRes.Ok ? cRes.Data : null);
                });
            });
        }

        private void UpdateAvailableGroupsBinding(List<UserGroupItem> groups)
        {
            _availableGroups = groups != null ? new List<UserGroupItem>(groups) : new List<UserGroupItem>();
            _accountGroupCombo.ItemsSource = _availableGroups;
            _accountGroupCombo.IsEnabled = _availableGroups.Count > 0 && !_isBusy;
            _saveAccountGroupBtn.IsEnabled = _availableGroups.Count > 0 && _accountKeys.Count > 0 && !_isBusy;

            _tab1GroupCombo.ItemsSource = _availableGroups;
            if (_availableGroups.Count > 0 && _accountGroupCombo.SelectedIndex < 0)
            {
                _accountGroupCombo.SelectedIndex = 0;
            }
            SyncSelectedAccountKeyGroupDropdown();
        }

        private void UpdateAccountKeysBinding(List<AccountApiKeyItem> keys, long? keepSelectedKeyId)
        {
            _accountKeys = keys != null ? new List<AccountApiKeyItem>(keys) : new List<AccountApiKeyItem>();
            if (_accountKeys.Count > 0)
            {
                _accountKeysCombo.ItemsSource = _accountKeys;
                int idx = 0;
                if (keepSelectedKeyId.HasValue)
                {
                    for (int i = 0; i < _accountKeys.Count; i++)
                    {
                        if (_accountKeys[i].Id == keepSelectedKeyId.Value)
                        {
                            idx = i;
                            break;
                        }
                    }
                }
                _accountKeysCombo.SelectedIndex = idx;
                _accountKeysCombo.IsEnabled = !_isBusy;
                _applyAccountKeyBtn.IsEnabled = !_isBusy;
                _saveAccountGroupBtn.IsEnabled = _availableGroups.Count > 0 && !_isBusy;
            }
            else
            {
                _accountKeysCombo.ItemsSource = null;
                _accountKeysCombo.IsEnabled = false;
                _applyAccountKeyBtn.IsEnabled = false;
                _saveAccountGroupBtn.IsEnabled = false;
            }
            SyncSelectedAccountKeyGroupDropdown();
        }

        private void OnAccountKeySelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            SyncSelectedAccountKeyGroupDropdown();
        }

        private void SyncSelectedAccountKeyGroupDropdown()
        {
            AccountApiKeyItem selectedKey = _accountKeysCombo.SelectedItem as AccountApiKeyItem;
            if (selectedKey == null || !selectedKey.GroupId.HasValue || _availableGroups.Count == 0) return;

            for (int i = 0; i < _availableGroups.Count; i++)
            {
                if (_availableGroups[i].Id == selectedKey.GroupId.Value)
                {
                    _accountGroupCombo.SelectedIndex = i;
                    break;
                }
            }
        }

        private AccountApiKeyItem FindAccountKeyBySecret(string rawKey)
        {
            if (string.IsNullOrWhiteSpace(rawKey) || _accountKeys == null) return null;
            string clean = rawKey.Trim();
            for (int i = 0; i < _accountKeys.Count; i++)
            {
                if (string.Equals(_accountKeys[i].Key, clean, StringComparison.Ordinal))
                {
                    return _accountKeys[i];
                }
            }
            return null;
        }

        private void SyncTab1GroupBarVisual()
        {
            if (_tab1GroupPanel == null || _tab1LoginForGroupBtn == null) return;
            bool loggedIn = (_portalSession != null && !string.IsNullOrEmpty(_portalSession.AccessToken));
            if (!loggedIn)
            {
                _tab1GroupPanel.Visibility = Visibility.Collapsed;
                _tab1LoginForGroupBtn.Visibility = Visibility.Visible;
                return;
            }

            _tab1LoginForGroupBtn.Visibility = Visibility.Collapsed;
            AccountApiKeyItem matched = FindAccountKeyBySecret(GetTypedKey());
            if (matched != null && _availableGroups.Count > 0)
            {
                _tab1GroupPanel.Visibility = Visibility.Visible;
                if (matched.GroupId.HasValue)
                {
                    for (int i = 0; i < _availableGroups.Count; i++)
                    {
                        if (_availableGroups[i].Id == matched.GroupId.Value)
                        {
                            _tab1GroupCombo.SelectedIndex = i;
                            break;
                        }
                    }
                }
                else if (_tab1GroupCombo.SelectedIndex < 0)
                {
                    _tab1GroupCombo.SelectedIndex = 0;
                }
            }
            else
            {
                _tab1GroupPanel.Visibility = Visibility.Collapsed;
            }
        }

        private void OnTab1ApplyGroupClick(object sender, RoutedEventArgs e)
        {
            if (_isBusy || _portalSession == null) return;
            AccountApiKeyItem matched = FindAccountKeyBySecret(GetTypedKey());
            UserGroupItem targetGroup = _tab1GroupCombo.SelectedItem as UserGroupItem;
            if (matched == null || targetGroup == null)
            {
                SwitchTab("recharge");
                return;
            }
            ExecuteKeyGroupSwitch(matched, targetGroup, true);
        }

        private void OnSaveAccountKeyGroupClick(object sender, RoutedEventArgs e)
        {
            if (_isBusy || _portalSession == null) return;
            AccountApiKeyItem selectedKey = _accountKeysCombo.SelectedItem as AccountApiKeyItem;
            UserGroupItem targetGroup = _accountGroupCombo.SelectedItem as UserGroupItem;
            if (selectedKey == null || targetGroup == null)
            {
                MessageBox.Show(this, "请先选择需要调整的 API Key 与目标分组。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            ExecuteKeyGroupSwitch(selectedKey, targetGroup, false);
        }

        private void ExecuteKeyGroupSwitch(AccountApiKeyItem keyItem, UserGroupItem targetGroup, bool triggeredFromTab1)
        {
            string token = _portalSession.AccessToken;
            long keyId = keyItem.Id;
            long groupId = targetGroup.Id;
            string groupName = targetGroup.Name;

            SetBusy(true, triggeredFromTab1 ? ("正在将当前密钥切换至分组「" + groupName + "」…") : null);
            if (!triggeredFromTab1)
            {
                _rechargeStatusText.Text = "正在切换密钥「" + keyItem.Name + "」至分组「" + groupName + "」…";
            }

            Task.Run(delegate
            {
                ApiResult<AccountApiKeyItem> upd = LongxiaPortalClient.UpdateKeyGroup(token, keyId, groupId);
                ApiResult<List<AccountApiKeyItem>> refreshedKeys = upd.Ok
                    ? LongxiaPortalClient.FetchUserKeys(token)
                    : null;

                RunOnUi(delegate
                {
                    SetBusy(false, null);
                    if (!upd.Ok)
                    {
                        if (IsAuthExpiredError(upd.ErrorCode))
                        {
                            HandlePortalSessionExpired(upd.ErrorMessage);
                            return;
                        }
                        string errMsg = "切换分组失败：" + upd.ErrorMessage;
                        if (triggeredFromTab1) _statusText.Text = errMsg;
                        else _rechargeStatusText.Text = errMsg;
                        MessageBox.Show(this, upd.ErrorMessage, "切换分组失败", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    if (refreshedKeys != null && refreshedKeys.Ok)
                    {
                        UpdateAccountKeysBinding(refreshedKeys.Data, keyId);
                    }
                    else
                    {
                        keyItem.GroupId = groupId;
                        keyItem.GroupName = groupName;
                        UpdateAccountKeysBinding(_accountKeys, keyId);
                    }
                    SyncTab1GroupBarVisual();

                    string okNotice = string.Format(
                        CultureInfo.InvariantCulture,
                        "已将密钥「{0}」切换至分组「{1}」。",
                        string.IsNullOrWhiteSpace(keyItem.Name) ? AppStateStore.MaskKey(keyItem.Key) : keyItem.Name,
                        groupName);
                    _rechargeStatusText.Text = okNotice;

                    if (string.Equals(keyItem.Key, GetTypedKey(), StringComparison.Ordinal))
                    {
                        _statusText.Text = okNotice + " 正在刷新该分组下的可用模型…";
                        ProbeKeyModelsAndBalance(keyItem.Key, true);
                    }
                    else if (!triggeredFromTab1)
                    {
                        MessageBox.Show(this, okNotice, "分组已切换", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                });
            });
        }

        private void OnCreateNewAccountKeyClick(object sender, RoutedEventArgs e)
        {
            if (_isBusy || _portalSession == null) return;
            UserGroupItem grp = _accountGroupCombo.SelectedItem as UserGroupItem;
            if (grp == null && _availableGroups.Count > 0) grp = _availableGroups[0];
            if (grp == null)
            {
                MessageBox.Show(this, "当前账户暂无可绑定的可用分组，请先兑换套餐或联系管理员。", "暂无可用分组", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string token = _portalSession.AccessToken;
            long groupId = grp.Id;
            string groupName = grp.Name;
            string autoName = "Codex助手-" + DateTime.Now.ToString("MMdd-HHmm", CultureInfo.InvariantCulture);

            SetBusy(true, null);
            _rechargeStatusText.Text = "正在为您创建绑定「" + groupName + "」分组的新密钥…";

            Task.Run(delegate
            {
                ApiResult<AccountApiKeyItem> created = LongxiaPortalClient.CreateUserApiKey(token, autoName, groupId);
                ApiResult<List<AccountApiKeyItem>> refreshed = created.Ok
                    ? LongxiaPortalClient.FetchUserKeys(token)
                    : null;

                RunOnUi(delegate
                {
                    SetBusy(false, null);
                    if (!created.Ok)
                    {
                        if (IsAuthExpiredError(created.ErrorCode))
                        {
                            HandlePortalSessionExpired(created.ErrorMessage);
                            return;
                        }
                        _rechargeStatusText.Text = "新建密钥失败：" + created.ErrorMessage;
                        MessageBox.Show(this, created.ErrorMessage, "新建密钥失败", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    if (refreshed != null && refreshed.Ok)
                    {
                        UpdateAccountKeysBinding(refreshed.Data, created.Data.Id);
                    }

                    try { Clipboard.SetText(created.Data.Key); } catch { }
                    _rechargeStatusText.Text = "已新建密钥「" + created.Data.Name + "」（分组：" + groupName + "）并复制，正在填入切号页探测…";
                    SwitchTab("switch");
                    ProbeKeyModelsAndBalance(created.Data.Key, false);
                });
            });
        }

        private void OnOpenCodexDirClick(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (!Directory.Exists(_codexHome)) Directory.CreateDirectory(_codexHome);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _codexHome + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "打开目录失败：" + ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private readonly DispatcherTimer _updateTimer = new DispatcherTimer();
        private bool _checkingUpdate, _manualUpdateRequested, _updatePromptOpen;
        private string _lastPromptedVersion;

        private void CheckUpdates(bool manual)
        {
            if (_isClosing || _skipStartupNetwork || _updatePromptOpen) return;
            if (manual)
            {
                _manualUpdateRequested = true;
                _updateBannerText.Text = "检测中…";
            }
            if (_checkingUpdate) return;
            _updateTimer.Stop();
            _checkingUpdate = true;
            Task.Run(delegate
            {
                ApiResult<UpdateManifestInfo> res;
                try { res = AppAutoUpdater.CheckForUpdate(); }
                catch { res = ApiResult<UpdateManifestInfo>.Fail("暂时无法读取更新信息。"); }
                RunOnUi(delegate
                {
                    _checkingUpdate = false;
                    _updateTimer.Interval = TimeSpan.FromMinutes(res.Ok ? 30 : 5);
                    _updateTimer.Start();
                    if (!res.Ok || res.Data == null)
                    {
                        if (_manualUpdateRequested)
                        {
                            _manualUpdateRequested = false;
                            _updateBannerText.Text = "检查更新";
                            MessageBox.Show(this, res.ErrorMessage, "检查更新失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                        return;
                    }
                    if (res.Data.HasNewerVersion)
                    {
                        ApplyUpdateAvailableVisual(res.Data);
                        QueueUpdatePrompt();
                        return;
                    }
                    _latestUpdateInfo = null;
                    _updateBannerText.Text = "检查更新";
                    if (_manualUpdateRequested)
                    {
                        _manualUpdateRequested = false;
                        MessageBox.Show(this, "当前版本 " + Constants.AppVersion + " 已是最新版。",
                            "已是最新版本", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                });
            });
        }

        // Keep an update pending until the main window is ready. Check again after
        // dispatch so a login dialog or model refresh cannot swallow the reminder.
        private void QueueUpdatePrompt()
        {
            if (_latestUpdateInfo == null || _isClosing || _skipStartupNetwork || _updatePromptOpen) return;
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate
            {
                var info = _latestUpdateInfo;
                if (info == null || !info.HasNewerVersion || _isClosing || _isBusy || _checkingUpdate ||
                    !IsLoaded || !IsVisible || !IsEnabled || WindowState == WindowState.Minimized || _updatePromptOpen) return;
                if (!_manualUpdateRequested && !AppAutoUpdater.IsRemoteVersionNewer(_lastPromptedVersion, info.Version)) return;
                _manualUpdateRequested = false;
                _lastPromptedVersion = info.Version;
                _updatePromptOpen = true;
                try { PromptAndRunSelfUpdate(info); }
                finally { _updatePromptOpen = false; }
            }));
        }

        private void ApplyUpdateAvailableVisual(UpdateManifestInfo info)
        {
            _latestUpdateInfo = info;
            if (_updateBannerPill == null || info == null) return;
            if (info.HasNewerVersion)
            {
                _updateBannerPill.SetResourceReference(Border.BackgroundProperty, "AccentSoftBg");
                _updateBannerPill.SetResourceReference(Border.BorderBrushProperty, "AccentSoftBorder");
                _updateBannerIcon.SetResourceReference(Shape.FillProperty, "AccentCoral");
                _updateBannerText.Text = "升至 " + info.DisplayVersion;
                _updateBannerText.FontWeight = FontWeights.SemiBold;
                _updateBannerText.SetResourceReference(TextBlock.ForegroundProperty, "AccentCoral");
                _updateBannerPill.ToolTip = "发现新版本 " + info.DisplayVersion + "，点击免重装自动升级重启";
            }
        }

        private void OnCheckUpdateClick(object sender, MouseButtonEventArgs e)
        {
            if (_isBusy || _updatePromptOpen) return;
            if (_latestUpdateInfo != null && _latestUpdateInfo.HasNewerVersion)
            {
                _manualUpdateRequested = true;
                QueueUpdatePrompt();
                return;
            }
            CheckUpdates(true);
        }

        private void PromptAndRunSelfUpdate(UpdateManifestInfo info)
        {
            string logText = string.IsNullOrWhiteSpace(info.Changelog)
                ? "优化交互体验与稳定性。"
                : info.Changelog.Trim();
            MessageBoxResult choice = MessageBox.Show(
                this,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "检测到新版本 {0}（当前版本 {1}）：\n\n{2}\n\n现在下载并重启龙虾助手吗？选择“否”后，可在左下角手动升级。",
                    info.DisplayVersion,
                    Constants.AppVersion,
                    logText),
                "发现新版本 · 一键热更新",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);
            if (choice != MessageBoxResult.Yes) return;

            SetBusy(true, "正在高速下载新版本 " + info.DisplayVersion + " 并校验 SHA-256 签名…");
            _updateBannerText.Text = "下载中…";

            Task.Run(delegate
            {
                string stagedPath;
                ApiResult<string> dl = AppAutoUpdater.DownloadVerifyAndStageUpdate(info, out stagedPath);
                RunOnUi(delegate
                {
                    if (!dl.Ok)
                    {
                        SetBusy(false, "自动更新未完成");
                        ApplyUpdateAvailableVisual(info);
                        MessageBox.Show(this, dl.ErrorMessage, "更新下载失败", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    bool launched = AppAutoUpdater.LaunchSelfSwapAndRestart(stagedPath);
                    if (!launched)
                    {
                        SetBusy(false, "启动更新替换器失败");
                        MessageBox.Show(this, "无法启动热替换脚本，请检查系统权限或稍后重试。", "更新失败", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    Application.Current.Shutdown();
                });
            });
        }

        // ==================== SHARED HELPERS ====================

        private void SetBusy(bool busy, string switchStatusMessage)
        {
            _isBusy = busy;
            if (!busy) QueueUpdatePrompt();
            _confirmKeyBtn.IsEnabled = !busy;
            _clearKeyBtn.IsEnabled = !busy;
            if (_connTestBtn != null) _connTestBtn.IsEnabled = !busy;
            if (_historyKeysCombo != null && _appState != null) _historyKeysCombo.IsEnabled = !busy && _appState.SavedKeys.Count > 0;
            if (_removeHistoryKeyBtn != null && _appState != null) _removeHistoryKeyBtn.IsEnabled = !busy && _appState.SavedKeys.Count > 0;
            if (_tab1ApplyGroupBtn != null) _tab1ApplyGroupBtn.IsEnabled = !busy;
            _refreshCodexBtn.IsEnabled = !busy;
            _installCodexBtn.IsEnabled = !busy;
            _selectChatBtn.IsEnabled = !busy && _modelItems.Count > 0;
            _selectAllBtn.IsEnabled = !busy && _modelItems.Count > 0;
            _selectNoneBtn.IsEnabled = !busy && _modelItems.Count > 0;
            _defaultModelCombo.IsEnabled = !busy && _modelItems.Any(m => m.IsSelected);

            if (_loginEmailBox != null) _loginEmailBox.IsEnabled = !busy;
            if (_loginPasswordBox != null) _loginPasswordBox.IsEnabled = !busy;
            if (_loginSubmitBtn != null) _loginSubmitBtn.IsEnabled = !busy;
            if (_twoFaSubmitBtn != null) _twoFaSubmitBtn.IsEnabled = !busy;
            if (_createOrderBtn != null) _createOrderBtn.IsEnabled = !busy;
            if (_redeemBtn != null) _redeemBtn.IsEnabled = !busy;
            if (_accountKeysCombo != null) _accountKeysCombo.IsEnabled = !busy && _accountKeys.Count > 0;
            if (_applyAccountKeyBtn != null) _applyAccountKeyBtn.IsEnabled = !busy && _accountKeys.Count > 0;
            if (_accountGroupCombo != null) _accountGroupCombo.IsEnabled = !busy && _availableGroups.Count > 0;
            if (_saveAccountGroupBtn != null) _saveAccountGroupBtn.IsEnabled = !busy && _availableGroups.Count > 0 && _accountKeys.Count > 0;
            if (_createKeyQuickBtn != null) _createKeyQuickBtn.IsEnabled = !busy;

            UpdateSwitchButtonState();

            if (!string.IsNullOrEmpty(switchStatusMessage))
            {
                _statusText.Text = switchStatusMessage;
            }
        }

        private static void OpenUrlSafely(string url)
        {
            if (!IsAllowedExternalHttpUrl(url)) return;
            try
            {
                Process.Start(new ProcessStartInfo(url.Trim()) { UseShellExecute = true });
            }
            catch { }
        }
    }

    /// <summary>
    /// 内置自动化回归自测套件（通过 CodexSwitcher.exe --self-test 触发）：覆盖双主题解析、TOML 无损合并、模型能力继承、真实沙盒登录与异常回滚校验。
    /// </summary>
    internal static class SelfTestRunner
    {
        public static int Run()
        {
            int passed = 0;
            int failed = 0;

            Action<string, Action> check = delegate(string name, Action test)
            {
                try
                {
                    test();
                    passed++;
                    Console.WriteLine("[PASS] " + name);
                }
                catch (Exception ex)
                {
                    failed++;
                    Console.WriteLine("[FAIL] " + name + " -> " + ex.Message);
                }
            };

            // Suite 1: Dual-Theme XAML parsing
            check("Studio Light & Dark WPF ResourceDictionaries parse cleanly", delegate
            {
                ResourceDictionary lightRd = ThemeControls.BuildThemeResources(false);
                ResourceDictionary darkRd = ThemeControls.BuildThemeResources(true);
                Assert(lightRd != null && lightRd.Count >= 40 && darkRd != null && darkRd.Count >= 40, "Theme dictionary failed to load");
            });

            // Suite 2: Surgical TOML merge
            check("Config merge preserves desktop/plugins/permissions & strips legacy profile/providers", delegate
            {
                string dirtyToml = string.Join("\n", new string[]
                {
                    "profile = \"old_relay\"",
                    "profiles.old_relay.model = \"dotted-old\"",
                    "model_providers.openai.base_url = \"https://dotted-wrong.example.com/v1\"",
                    "model_reasoning_summary = \"detailed\"",
                    "sandbox_mode = \"danger-full-access\"",
                    "model_verbosity = \"high\"",
                    "model = \"old-model\"",
                    "model_provider = \"other_relay\"",
                    "openai_base_url = \"https://wrong.example.com/v1\"",
                    "notify = [",
                    "  \"C:\\\\Program Files\\\\Codex\\\\codex-computer-use.exe\",",
                    "  \"turn-ended\"",
                    "]",
                    "model_reasoning_effort = \"xhigh\"",
                    "",
                    "[profiles.old_relay]",
                    "model_provider = \"other_relay\"",
                    "",
                    "[model_providers.openai]",
                    "name = \"Shadow OpenAI\"",
                    "base_url = \"https://wrong.example.com/v1\"",
                    "",
                    "[model_providers.\"codexswitcher-relay\"]",
                    "name = \"Longxia relay (legacy conversations)\"",
                    "base_url = \"https://api.longxiadev.store/v1\"",
                    "",
                    "[model_providers.\"openai.custom\"]",
                    "name = \"Quoted Dot Provider\"",
                    "base_url = \"https://api.longxiadev.store/v1\"",
                    "",
                    "[desktop]",
                    "composerEnterBehavior = \"enter\"",
                    "",
                    "[plugins.\"browser@openai-bundled\"]",
                    "enabled = true",
                    "",
                    "[mcp_servers.my_mcp]",
                    "command = \"npx\""
                });

                string merged = CodexConfigEditor.MergeConfigContent(dirtyToml, "gpt-6.2-astra", "C:\\Users\\test\\.codex\\codexswitcher-models.json");
                Assert(merged.Contains("openai_base_url = \"https://api.longxiadev.store/v1\""), "Missing Longxia base URL");
                Assert(merged.Contains("model = \"gpt-6.2-astra\""), "Missing selected model");
                Assert(merged.Contains("model_provider = \"openai\""), "Missing openai provider");
                Assert(merged.Contains("sandbox_mode = \"danger-full-access\""), "Lost sandbox_mode");
                Assert(merged.Contains("model_reasoning_effort = \"xhigh\""), "Lost model_reasoning_effort");
                Assert(merged.Contains("codex-computer-use.exe"), "Lost multiline notify array");
                Assert(merged.Contains("[desktop]"), "Lost [desktop] section");
                Assert(merged.Contains("[plugins.\"browser@openai-bundled\"]"), "Lost [plugins] section");
                Assert(merged.Contains("[mcp_servers.my_mcp]"), "Lost [mcp_servers] section");
                Assert(!merged.Contains("old_relay"), "Failed to strip legacy profile");
                Assert(!merged.Contains("dotted-wrong.example.com"), "Failed to strip dotted model_providers.openai");
                Assert(!merged.Contains("wrong.example.com"), "Failed to strip [model_providers.openai]");
                Assert(merged.Contains("[model_providers.\"codexswitcher-relay\"]"), "Lost codexswitcher-relay");
                Assert(merged.Contains("[model_providers.\"openai.custom\"]"), "Lost quoted-dot provider");
            });

            // Suite 3: Balance formatter
            check("Balance formatter handles wallet, quota_limited, and subscription payloads", delegate
            {
                IDictionary<string, object> wallet = (IDictionary<string, object>)JsonHelper.Parse(
                    "{\"mode\":\"unrestricted\",\"planName\":\"钱包余额\",\"balance\":170,\"remaining\":170,\"usage\":{\"today\":{\"actual_cost\":2.35}}}");
                string wText = LongxiaApiClient.FormatUsagePayload(wallet);
                Assert(wText.Contains("$170.00") && wText.Contains("$2.35") && !wText.Contains("{"), "Unexpected wallet text: " + wText);

                IDictionary<string, object> quota = (IDictionary<string, object>)JsonHelper.Parse(
                    "{\"mode\":\"quota_limited\",\"quota\":{\"limit\":50,\"used\":12.5,\"remaining\":37.5,\"unit\":\"USD\"},\"remaining\":37.5}");
                string qText = LongxiaApiClient.FormatUsagePayload(quota);
                Assert(qText.Contains("$37.50") && qText.Contains("$50.00") && !qText.Contains("{"), "Unexpected quota text: " + qText);

                IDictionary<string, object> sub = (IDictionary<string, object>)JsonHelper.Parse(
                    "{\"mode\":\"unrestricted\",\"isValid\":true,\"planName\":\"Pro包月套餐\",\"usage\":{\"today\":{\"actual_cost\":5.2}}}");
                string sText = LongxiaApiClient.FormatUsagePayload(sub);
                Assert(sText.Contains("Pro包月套餐") && sText.Contains("$5.20"), "Unexpected subscription text: " + sText);
            });

            // Suite 4: Portal envelope, login, order & redeem parsing
            check("Portal login, EasyPay order & redeem response parsers match sub2api schema", delegate
            {
                object rawAuth = JsonHelper.Parse("{\"code\":0,\"message\":\"success\",\"data\":{\"access_token\":\"jwt-123\",\"user\":{\"id\":42,\"email\":\"user@qq.com\",\"balance\":88.5}}}");
                ApiResult<object> unwAuth = LongxiaPortalClient.UnwrapEnvelope(ApiResult<object>.Success(rawAuth), "登录");
                ApiResult<PortalSession> sess = LongxiaPortalClient.ParseAuthSessionData(unwAuth.Data as IDictionary<string, object>);
                Assert(sess.Ok && sess.Data.UserId == 42 && Math.Abs(sess.Data.Balance - 88.5) < 0.001, "Session parse failed");

                IDictionary<string, object> orderData = (IDictionary<string, object>)JsonHelper.Parse(
                    "{\"order_id\":19196,\"out_trade_no\":\"H202612041802271237\",\"amount\":30,\"pay_amount\":30,\"payment_type\":\"wxpay\",\"pay_url\":\"https://pay.longxiadev.store/Pay/console/H202612041802271237\"}");
                ApiResult<CreatedOrderInfo> ord = LongxiaPortalClient.ParseCreatedOrder(orderData);
                Assert(ord.Ok && ord.Data.OrderId == 19196 && ord.Data.PayUrl.StartsWith("https://pay.longxiadev.store/"), "Order parse failed");
            });

            // Suite 5: Model catalog builder preserves capabilities on new models & strips fast tier
            check("Model catalog builder preserves capabilities on new models & strips fast tier", delegate
            {
                CodexExecutable codex = CodexEnvironment.ResolveCodex();
                Assert(codex != null, "Local codex binary not found for self-test");

                string tempHome = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "codexswitcher-selftest-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempHome);
                try
                {
                    List<string> picked = new List<string> { "gpt-6.2-astra", "gpt-6.2-sol" };
                    string writtenPath = ModelCatalogBuilder.BuildAndWriteCatalog(codex.Path, tempHome, picked);
                    string raw = File.ReadAllText(writtenPath, Encoding.UTF8);
                    IDictionary<string, object> parsed = (IDictionary<string, object>)JsonHelper.Parse(raw);
                    IList models = parsed["models"] as IList;
                    Assert(models != null && models.Count == 2, "Expected strictly the 2 user-checked models");

                    foreach (object obj in models)
                    {
                        IDictionary<string, object> m = (IDictionary<string, object>)obj;
                        string instr = m["base_instructions"].ToString();
                        Assert(instr.Length > 10000, "base_instructions truncated!");
                        IList levels = m["supported_reasoning_levels"] as IList;
                        Assert(levels != null && levels.Count >= 4, "supported_reasoning_levels missing!");
                        IList mods = m["input_modalities"] as IList;
                        Assert(mods != null && mods.Cast<object>().Any(x => x.ToString() == "image"), "image modality missing!");
                        IList fastTiers = m["service_tiers"] as IList;
                        Assert(fastTiers != null && fastTiers.Count == 0, "service_tiers not disabled!");
                        IList addSpeed = m["additional_speed_tiers"] as IList;
                        Assert(addSpeed != null && addSpeed.Count == 0, "additional_speed_tiers not disabled!");
                    }
                }
                finally
                {
                    try { Directory.Delete(tempHome, true); } catch { }
                }
            });

            // Suite 6: Full sandbox end-to-end switch
            check("End-to-end sandbox switch with real codex login & config loading", delegate
            {
                CodexExecutable codex = CodexEnvironment.ResolveCodex();
                Assert(codex != null, "Local codex binary not found");

                string tempHome = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "codexswitcher-e2e-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempHome);
                try
                {
                    string realCfg = System.IO.Path.Combine(CodexEnvironment.GetCodexHome(), "config.toml");
                    if (File.Exists(realCfg))
                    {
                        File.Copy(realCfg, System.IO.Path.Combine(tempHome, "config.toml"), true);
                    }
                    File.WriteAllText(System.IO.Path.Combine(tempHome, "auth.json"), "{\"OPENAI_API_KEY\":\"sk-old\"}", new UTF8Encoding(false));

                    List<string> selected = new List<string> { "gpt-6.2-astra", "gpt-6.1-sol" };
                    string catPath = ModelCatalogBuilder.BuildAndWriteCatalog(codex.Path, tempHome, selected);
                    bool hadOrigCfg;
                    CodexConfigEditor.UpdateConfigFileWithBackup(System.IO.Path.Combine(tempHome, "config.toml"), "gpt-6.2-astra", catPath, out hadOrigCfg);
                    CodexConfigEditor.BackupAndResetAuthFile(tempHome);

                    ApiResult<string> loginRes = CodexAuthRunner.RunLoginWithApiKey(codex.Path, tempHome, "sk-e2e-sandbox-test-key-1234567890");
                    Assert(loginRes.Ok, "Sandbox codex login failed: " + loginRes.ErrorMessage);

                    int statusExit;
                    string statusOut;
                    string statusErr;
                    bool okStatus = CodexEnvironment.RunCodexProcess(codex.Path, new string[] { "login", "status" }, null, tempHome, 15000, out statusExit, out statusOut, out statusErr);
                    Assert(okStatus && statusExit == 0, "codex login status failed");

                    int dbgExit;
                    string dbgOut;
                    string dbgErr;
                    bool okDbg = CodexEnvironment.RunCodexProcess(codex.Path, new string[] { "debug", "models" }, null, tempHome, 15000, out dbgExit, out dbgOut, out dbgErr);
                    Assert(okDbg && dbgExit == 0, "codex debug models failed");
                }
                finally
                {
                    try { Directory.Delete(tempHome, true); } catch { }
                }
            });

            // Suite 7: Defensive edge cases
            check("Transactional backup rollback, top-level ReadCurrentModel, redeem types & URL allowlist", delegate
            {
                string tempHome = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "codexswitcher-rollback-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempHome);
                try
                {
                    string cfgPath = System.IO.Path.Combine(tempHome, "config.toml");
                    string authPath = System.IO.Path.Combine(tempHome, "auth.json");

                    File.WriteAllText(cfgPath, "[profiles.shadow]\nmodel = \"wrong-section-model\"\n", new UTF8Encoding(false));
                    Assert(string.IsNullOrEmpty(CodexConfigEditor.ReadCurrentModel(cfgPath)), "ReadCurrentModel leaked section model!");

                    string origCfg = "model = \"gpt-6-astra\"\nsandbox_mode = \"workspace-write\"\n";
                    string origAuth = "{\"OPENAI_API_KEY\":\"sk-keep-me-safe\"}";
                    File.WriteAllText(cfgPath, origCfg, new UTF8Encoding(false));
                    File.WriteAllText(authPath, origAuth, new UTF8Encoding(false));

                    bool hadOrig;
                    string cfgBak = CodexConfigEditor.UpdateConfigFileWithBackup(cfgPath, "gpt-6.2-astra", "C:\\fake\\cat.json", out hadOrig);
                    string authBak = CodexConfigEditor.BackupAndResetAuthFile(tempHome);
                    Assert(!File.Exists(authPath), "auth.json should be reset before login");

                    CodexConfigEditor.RestoreFromBackups(cfgPath, hadOrig, cfgBak, tempHome, authBak);
                    Assert(File.Exists(authPath) && File.ReadAllText(authPath, Encoding.UTF8) == origAuth, "auth.json rollback failed!");
                    Assert(File.ReadAllText(cfgPath, Encoding.UTF8) == origCfg, "config.toml rollback failed!");

                    string balMsg = MainWindow.FormatRedeemSuccessMessage(new RedeemResultInfo { Type = "balance", Value = 25.5 });
                    Assert(balMsg.Contains("$25.50"), "Unexpected balance redeem msg: " + balMsg);
                    string subMsg = MainWindow.FormatRedeemSuccessMessage(new RedeemResultInfo { Type = "subscription", ValidityDays = 30, GroupName = "VIP套餐" });
                    Assert(subMsg.Contains("VIP套餐") && subMsg.Contains("30 天") && !subMsg.Contains("$0.00"), "Unexpected sub redeem msg: " + subMsg);
                    string concMsg = MainWindow.FormatRedeemSuccessMessage(new RedeemResultInfo { Type = "concurrency", Value = 5 });
                    Assert(concMsg.Contains("+5"), "Unexpected concurrency redeem msg: " + concMsg);

                    Assert(MainWindow.IsAllowedExternalHttpUrl("https://pay.longxiadev.store/Pay/console/H123"), "Valid pay_url rejected");
                    Assert(!MainWindow.IsAllowedExternalHttpUrl("cmd.exe"), "cmd.exe not blocked");
                    Assert(!MainWindow.IsAllowedExternalHttpUrl("file:///C:/Windows/System32/calc.exe"), "file:// not blocked");
                    Assert(!MainWindow.IsAllowedExternalHttpUrl("javascript:alert(1)"), "javascript: not blocked");
                    Assert(!MainWindow.IsAllowedExternalHttpUrl("http.exe"), "http.exe not blocked");
                }
                finally
                {
                    try { Directory.Delete(tempHome, true); } catch { }
                }
            });

            // Suite 8: v3.5 DPAPI Encrypted Memory, Key Group Parser & Auto-Updater Version/SHA256
            check("DPAPI encrypted state persistence, group parser & auto-updater semver/sha256", delegate
            {
                string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "codexswitcher-state-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempDir);
                try
                {
                    string stateFile = System.IO.Path.Combine(tempDir, "state.json");
                    AppPersistedState s = new AppPersistedState { IsDarkTheme = true, PortalEmail = "demo@longxia.dev", PortalAccessToken = "jwt-secret-abc", PortalRefreshToken = "ref-secret-xyz" };
                    AppStateStore.UpsertKeyEntry(s, "sk-test-secret-key-99887766", "主力测试号", new List<string> { "gpt-6.2-astra", "gpt-6.1-sol" }, "gpt-6.2-astra", "钱包余额：$88.00");
                    AppStateStore.Save(s, stateFile);

                    string rawDisk = File.ReadAllText(stateFile, Encoding.UTF8);
                    Assert(!rawDisk.Contains("sk-test-secret-key-99887766") && !rawDisk.Contains("jwt-secret-abc"), "Secrets leaked in plaintext on disk!");

                    AppPersistedState loaded = AppStateStore.Load(stateFile, null);
                    Assert(loaded.IsDarkTheme && loaded.ActiveKey == "sk-test-secret-key-99887766", "DPAPI ActiveKey roundtrip failed");
                    Assert(loaded.PortalAccessToken == "jwt-secret-abc" && loaded.PortalRefreshToken == "ref-secret-xyz", "DPAPI Portal token roundtrip failed");
                    Assert(loaded.SavedKeys.Count == 1 && loaded.SavedKeys[0].SelectedModels.Count == 2 && loaded.SavedKeys[0].DefaultModel == "gpt-6.2-astra", "SavedKeyEntry models roundtrip failed");

                    IDictionary<string, object> rawKeyItem = (IDictionary<string, object>)JsonHelper.Parse(
                        "{\"id\":77,\"name\":\"给别人测试\",\"key\":\"sk-aaf40000117c\",\"status\":\"active\",\"group_id\":3,\"group\":{\"id\":3,\"name\":\"自己用\",\"platform\":\"openai\"}}");
                    AccountApiKeyItem parsedKey = LongxiaPortalClient.ParseAccountKeyItem(rawKeyItem);
                    Assert(parsedKey != null && parsedKey.Id == 77 && parsedKey.GroupId == 3 && parsedKey.GroupName == "自己用" && parsedKey.DisplayLabel.Contains("[自己用]"), "Key group parse failed");

                    Assert(AppAutoUpdater.IsRemoteVersionNewer("3.5.0", "3.6.0"), "SemVer 3.5.0 -> 3.6.0 compare failed");
                    Assert(AppAutoUpdater.IsRemoteVersionNewer("3.5.0", "3.5.1"), "SemVer patch compare failed");
                    Assert(AppAutoUpdater.IsRemoteVersionNewer("3.2.0", "3.5.0"), "SemVer minor compare failed");
                    Assert(!AppAutoUpdater.IsRemoteVersionNewer("3.6.0", "3.6.0"), "SemVer equal should be false");
                    Assert(!AppAutoUpdater.IsRemoteVersionNewer("3.6.0", "3.5.0"), "SemVer older should be false");

                    string hash = AppAutoUpdater.ComputeFileSha256(stateFile);
                    Assert(!string.IsNullOrEmpty(hash) && hash.Length == 64, "SHA256 length invalid");
                }
                finally
                {
                    try { Directory.Delete(tempDir, true); } catch { }
                }
            });

            check("v3.7 login policy, verification body and trusted source", delegate
            {
                var config = new Dictionary<string, object> { { "turnstile_enabled", true } };
                Assert(!LongxiaPortalClient.ParseVerification(config).Ok, "Missing site key accepted");
                config["turnstile_site_key"] = "public-test";
                Assert(LongxiaPortalClient.ParseVerification(config).Data == "public-test", "Missing verification");
                var req = LongxiaPortalClient.LoginBody(" test@example.invalid ", " test ", "one-use");
                Assert((string)req["turnstile_token"] == "one-use" && (string)req["password"] == " test ", "Invalid login body");
                config["turnstile_enabled"] = false;
                Assert(LongxiaPortalClient.ParseVerification(config).Data == "" &&
                    !LongxiaPortalClient.LoginBody("a", "b", null).ContainsKey("turnstile_token"), "Unexpected verification");
                Assert(PortalVerification.Allowed(Constants.SiteOrigin + "/login?attempt=a") &&
                    !PortalVerification.Allowed(Constants.SiteOrigin + ".invalid/login") &&
                    !PortalVerification.Allowed(Constants.SiteOrigin + "/other"), "Origin mismatch");
            });

            // Suite 9: v3.6 Flagship gpt-6.3-astra Ranking/Badge, New Image Models Exclusion & Turnstile Reason Parsing
            check("v3.6 gpt-6.3-astra priority ranking, image aux detection & Turnstile reason parse", delegate
            {
                List<string> sorted = LongxiaApiClient.SortModelsForDisplay(new string[]
                {
                    "gpt-image-2.6-sunburst",
                    "gpt-6.1-sol",
                    "gpt-6.3-astra",
                    "gpt-6.2-sol",
                    "gpt-image-2"
                });
                Assert(sorted[0] == "gpt-6.3-astra", "gpt-6.3-astra must be ranked #1");
                Assert(LongxiaApiClient.GetModelBadge("gpt-6.3-astra") == "主力推荐", "gpt-6.3-astra must carry flagship badge");
                Assert(LongxiaApiClient.IsNonChatOrAuxModel("gpt-image-2") && LongxiaApiClient.IsNonChatOrAuxModel("gpt-image-2.6-sunburst"), "gpt-image-2* must be classified as aux image model");

                string reason;
                string msg = HttpJsonClient.TryExtractApiErrorMessage("{\"code\":400,\"message\":\"turnstile verification failed\",\"reason\":\"TURNSTILE_VERIFICATION_FAILED\"}", out reason);
                Assert(reason == "TURNSTILE_VERIFICATION_FAILED" && msg == "turnstile verification failed", "Turnstile error reason parse failed");
            });

            // Suite 11: v3.7.3 Microsoft Store ChatGPT Work (MSIX) detection, PE Console vs GUI Subsystem guard, SemVer ranking & Domestic installer script
            check("v3.7.3 MSIX ChatGPT Work discovery, PE CUI/GUI guard, highest-version pick & domestic installer", delegate
            {
                string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "codexswitcher-pe-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempDir);
                try
                {
                    // Build synthetic minimal PE32+ headers for Subsystem=2 (GUI) and Subsystem=3 (CUI)
                    byte[] guiPe = new byte[256];
                    guiPe[0] = 0x4D; guiPe[1] = 0x5A; // MZ
                    BitConverter.GetBytes(0x80).CopyTo(guiPe, 0x3C); // e_lfanew = 0x80
                    guiPe[0x80] = 0x50; guiPe[0x81] = 0x45; guiPe[0x82] = 0x00; guiPe[0x83] = 0x00; // PE\0\0
                    BitConverter.GetBytes((ushort)0xF0).CopyTo(guiPe, 0x80 + 20); // SizeOfOptionalHeader
                    BitConverter.GetBytes((ushort)0x020B).CopyTo(guiPe, 0x80 + 24); // PE32+
                    BitConverter.GetBytes((ushort)2).CopyTo(guiPe, 0x80 + 24 + 68); // IMAGE_SUBSYSTEM_WINDOWS_GUI (2)

                    byte[] cuiPe = (byte[])guiPe.Clone();
                    BitConverter.GetBytes((ushort)3).CopyTo(cuiPe, 0x80 + 24 + 68); // IMAGE_SUBSYSTEM_WINDOWS_CUI (3)

                    string guiPath = System.IO.Path.Combine(tempDir, "CodexGui.exe");
                    string cuiPath = System.IO.Path.Combine(tempDir, "codex.exe");
                    File.WriteAllBytes(guiPath, guiPe);
                    File.WriteAllBytes(cuiPath, cuiPe);

                    Assert(!CodexEnvironment.IsConsolePeExecutable(guiPath) && !CodexEnvironment.IsRunnableCliCandidate(guiPath), "GUI PE must be rejected as CLI candidate");
                    Assert(CodexEnvironment.IsConsolePeExecutable(cuiPath) && CodexEnvironment.IsRunnableCliCandidate(cuiPath), "Console PE must be accepted as CLI candidate");

                    Assert(CodexEnvironment.CompareCodexCliVersions("codex-cli 0.179.0", "codex-cli 0.179.0-alpha.5.1") > 0, "Stable SemVer must beat pre-release");
                    Assert(CodexEnvironment.CompareCodexCliVersions("codex-cli 0.179.0-alpha.10.1", "codex-cli 0.179.0-alpha.5.1") > 0, "Numeric pre-release 10 > 5 failed");
                    Assert(CodexEnvironment.CompareCodexCliVersions("codex-cli 0.179.0-alpha.5.1", "codex-cli 0.167.0-alpha.4.1") > 0, "0.179.0-alpha.5.1 > 0.167.0-alpha.4.1 failed");
                    Assert(CodexEnvironment.CompareCodexCliVersions("codex-cli 0.167.0-alpha.4.1", "codex-cli 0.155.0") > 0, "0.167.0-alpha.4.1 > 0.155.0 failed");

                    string sampleToml = "notify = [\n  \"C:\\\\Program Files\\\\WindowsApps\\\\OpenAI.Codex_26.1215.5372.0_x64__2p2nqsd0c76g0\\\\app\\\\resources\\\\codex-command-runner.exe\",\n  \"turn-ended\"\n]\n";
                    List<string> extracted = CodexEnvironment.ExtractCandidatePathsFromConfigToml(sampleToml);
                    Assert(extracted.Any(p => string.Equals(p, "C:\\Program Files\\WindowsApps\\OpenAI.Codex_26.1215.5372.0_x64__2p2nqsd0c76g0\\app\\resources\\codex.exe", StringComparison.OrdinalIgnoreCase)),
                        "Failed to derive MSIX codex.exe from config.toml notify path");

                    string scriptPath = CodexEnvironment.WriteTemporaryInstallScript();
                    try
                    {
                        byte[] rawBytes = File.ReadAllBytes(scriptPath);
                        Assert(rawBytes.Length > 1000 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF, "Install .ps1 must carry UTF-8 BOM for PowerShell 5.1");
                        string scriptText = File.ReadAllText(scriptPath, Encoding.UTF8);
                        Assert(scriptText.Contains("https://registry.npmmirror.com/@openai/codex/latest") &&
                               scriptText.Contains("Get-FileHash") &&
                               scriptText.Contains("https://chatgpt.com/codex/install.ps1"),
                               "Install script missing domestic mirror or fallback tiers");
                    }
                    finally
                    {
                        try { File.Delete(scriptPath); } catch { }
                    }

                    List<string> msixRoots = CodexEnvironment.DiscoverMsixPackageRoots();
                    for (int i = 0; i < msixRoots.Count; i++)
                    {
                        string appGui = System.IO.Path.Combine(msixRoots[i], "app", "Codex.exe");
                        if (File.Exists(appGui))
                        {
                            Assert(!CodexEnvironment.IsConsolePeExecutable(appGui), "Store app\\Codex.exe GUI launcher must never pass IsConsolePeExecutable");
                        }
                    }

                    CodexExecutable resolved = CodexEnvironment.ResolveCodex();
                    Assert(resolved != null && CodexEnvironment.IsRunnableCliCandidate(resolved.Path), "Resolved codex binary invalid");
                }
                finally
                {
                    try { Directory.Delete(tempDir, true); } catch { }
                }
            });

            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "SUMMARY: {0} passed, {1} failed", passed, failed));
            return failed == 0 ? 0 : 1;
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
