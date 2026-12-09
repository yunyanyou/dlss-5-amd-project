using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace OptScalerNR.Launcher
{
    /// <summary>
    /// 游戏目录里的精简面板：切换注入名、看推荐、存/套 ini 预设、收发画面分享码。
    /// 复用主窗口的主题资源（LauncherTheme / DialogTheme）、分享码（MochizukiShareCode）
    /// 与预设（IniProfiles），只保留一个窗口。
    /// </summary>
    public static class PanelWindow
    {
        // One source of truth for the proxy names: the launcher's recommendation baseline
        // (ProxyRecommendations.cs, compiled into this EXE by tools/build/build-panel.ps1). The
        // baseline spells them with ".dll"; this tool composes its own file names, so strip it.
        // If upstream adds or drops a proxy, the panel follows instead of silently showing a
        // stale list of seven.
        static readonly string[] Candidates = Array.ConvertAll(ProxyRecommendations.ProxyNames,
            name => name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                      ? name.Substring(0, name.Length - 4)
                      : name);

        static Window _window;
        static string _dir;
        static string _theme = "auto";
        static string _language = "zh";
        static Button _themeToggle, _maxBtn;

        static readonly Geometry SunGlyph = Glyph("M 5.25 8 A 2.75 2.75 0 1 1 10.75 8 A 2.75 2.75 0 1 1 5.25 8 Z M 8 1.5 V 3 M 8 13 V 14.5 M 1.5 8 H 3 M 13 8 H 14.5 M 3.4 3.4 L 4.46 4.46 M 11.54 11.54 L 12.6 12.6 M 3.4 12.6 L 4.46 11.54 M 11.54 4.46 L 12.6 3.4");
        static readonly Geometry MoonGlyph = Glyph("M 13.25 9.75 A 5.75 5.75 0 1 1 6.25 2.75 A 4.5 4.5 0 0 0 13.25 9.75 Z");
        static readonly Geometry AutoGlyph = Glyph("M 2.25 8 A 5.75 5.75 0 1 1 13.75 8 A 5.75 5.75 0 1 1 2.25 8 Z M 8 2.25 V 13.75 M 8 5 H 12.9 M 8 8 H 13.75 M 8 11 H 12.9");
        static readonly Geometry MaximizeGlyph = Glyph("M 1.5 0.5 H 8.5 A 1 1 0 0 1 9.5 1.5 V 8.5 A 1 1 0 0 1 8.5 9.5 H 1.5 A 1 1 0 0 1 0.5 8.5 V 1.5 A 1 1 0 0 1 1.5 0.5 Z");
        static readonly Geometry RestoreGlyph = Glyph("M 2.5 2.5 H 7.5 A 1 1 0 0 1 8.5 3.5 V 8.5 A 1 1 0 0 1 7.5 9.5 H 1.5 A 1 1 0 0 1 0.5 8.5 V 3.5 A 1 1 0 0 1 1.5 2.5 Z M 2.5 0.5 H 8.5 A 1 1 0 0 1 9.5 1.5 V 7.5");
        static Geometry Glyph(string data) { var g = Geometry.Parse(data); g.Freeze(); return g; }

        // 上游同款双语：L(中文, English)，语言持久化到设置目录。
        static string L(string zh, string en) { return _language == "zh" ? zh : en; }
        static string LanguagePath()
        {
            return System.IO.Path.Combine(SettingsDir(), "panel-language.txt");
        }
        static string LoadLanguage()
        {
            try
            {
                var value = File.ReadAllText(LanguagePath()).Trim();
                if (value == "zh" || value == "en") return value;
            }
            catch { }
            return "zh";
        }
        static void SaveLanguage(string value)
        {
            try { Directory.CreateDirectory(SettingsDir()); File.WriteAllText(LanguagePath(), value); } catch { }
        }
        static TextBlock _hardwareText;
        static WrapPanel _list;
        static TextBlock _heroKicker, _heroTitle, _heroMonogram, _bottomStatus;
        static System.Windows.Controls.StackPanel _heroFacts;
        static System.Windows.Controls.ProgressBar _heroProgress;
        static System.Windows.Media.ImageBrush _heroBgBrush;
        static System.Windows.Shapes.Ellipse _bottomLed;
        static LocalArtwork.Scope _heroArtwork;
        static int _refreshGeneration;

        // ---- 兼容修复：检查结果缓存 + 控件 ----
        static TextBlock _compatSummary, _compatStatus, _unlockerStatus;
        static Button _compatRepairBtn, _compatRestoreBtn, _compatHelpBtn, _optiButton, _logButton, _hotkeysButton, _diagButton, _unlockerImportBtn, _openPluginsBtn;
        static CompatReport _compatReport;

        // 本栏（兼容诊断）触发的运行消息显示在本栏，不再挤到分享栏的状态行。
        static void CompatNote(string text)
        {
            if (_compatStatus != null) _compatStatus.Text = text ?? "";
        }

        // 后台填充的扫描结果（FolderGameScanner 的最佳候选 + wiki 建议），按目录缓存。
        static FileInfo _gameExeCache;
        static string _gameExeDir;
        static WikiAdvice AdviceHitCache;
        static string AdviceHitDir;

        // ---- ini 共享配置：字段与流程逐行对齐 MainController.Profiles.cs ----
        static IniProfiles _iniProfiles;
        static IniProfiles _asiProfiles;
        static ComboBox _asiProfileCombo;
        static string _asiSelectedProfile = "";
        static bool _asiUpdating;
        static Button _iniAsiExportButton, _iniAsiImportButton;
        static ComboBox _iniProfileCombo;
        static TextBox _iniSearchBox;
        static TextBlock _iniProfileStatus;
        static Button _iniSaveButton, _iniQuickSaveButton, _iniImportButton, _iniExportButton, _iniRenameButton, _iniDeleteButton, _iniApplyButton, _iniFolderButton;
        static string[] _iniProfileNames = new string[0];
        static string _iniSelectedProfile = "";
        static bool _iniUpdating, _iniInitialized, _panelBusy;
        static int _iniSelectionGeneration;
        static string _iniStatus = "", _iniStatusDetail = "";
        static System.Threading.Mutex _targetMutex;

        sealed class IniGameIdentity
        {
            public string Key, Directory, Name;
            public int Generation;
        }

        public static Window Create(string dir)
        {
            _dir = dir;
            LauncherTheme.Apply(_theme);
            var dialog = Program.LoadDialogTheme();
            if (Application.Current != null)
            {
                Application.Current.Resources.MergedDictionaries.Add(dialog);
                Application.Current.Resources.MergedDictionaries.Add(LauncherTheme.Resources);
            }

            using (var stream = Program.OpenXaml("PanelWindow.xaml"))
                _window = (Window)XamlReader.Load(stream);

            NativeFrame.Attach(_window, true);

            _list = (WrapPanel)_window.FindName("LoaderList");
            _heroKicker = (TextBlock)_window.FindName("HeroKicker");
            _heroTitle = (TextBlock)_window.FindName("HeroTitle");
            _heroFacts = (System.Windows.Controls.StackPanel)_window.FindName("HeroFacts");
            _heroMonogram = (TextBlock)_window.FindName("HeroMonogram");
            _heroProgress = (System.Windows.Controls.ProgressBar)_window.FindName("HeroProgress");
            _heroBgBrush = (System.Windows.Media.ImageBrush)_window.FindName("HeroBgBrush");
            _heroArtwork = new LocalArtwork.Scope(_window.Dispatcher);
            _bottomStatus = (TextBlock)_window.FindName("BottomStatus");
            _bottomLed = (System.Windows.Shapes.Ellipse)_window.FindName("BottomLed");

            var close = (Button)_window.FindName("CloseBtn");
            if (close != null) close.Click += (s, e) => _window.Close();
            var min = (Button)_window.FindName("MinBtn");
            if (min != null) min.Click += (s, e) => _window.WindowState = WindowState.Minimized;
            _maxBtn = (Button)_window.FindName("MaxBtn");
            if (_maxBtn != null)
            {
                DialogTheme.SetIcon(_maxBtn, _window.WindowState == WindowState.Maximized ? RestoreGlyph : MaximizeGlyph);
                _maxBtn.Click += (s, e) =>
                    _window.WindowState = _window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            }
            _window.StateChanged += (s, e) =>
            {
                if (_window.WindowState == WindowState.Maximized)
                {
                    _window.BorderThickness = new Thickness(7);
                    if (_maxBtn != null) DialogTheme.SetIcon(_maxBtn, RestoreGlyph);
                }
                else
                {
                    _window.BorderThickness = NativeFrame.NormalBorder;
                    if (_maxBtn != null) DialogTheme.SetIcon(_maxBtn, MaximizeGlyph);
                }
            };
            _hardwareText = (TextBlock)_window.FindName("HardwareInfo");
            _themeToggle = (Button)_window.FindName("ThemeToggle");
            InitThemeToggle();
            _language = LoadLanguage();
            var langZh = (Button)_window.FindName("LangZh");
            var langEn = (Button)_window.FindName("LangEn");
            if (langZh != null) langZh.Click += delegate { SetLanguage("zh"); };
            if (langEn != null) langEn.Click += delegate { SetLanguage("en"); };
            // 上游同款：圆角卡片靠显式 Clip 裁掉溢出的内容（Border.CornerRadius 不裁子元素）。
            var heroCard = _window.FindName("HeroCard") as System.Windows.Controls.Border;
            if (heroCard != null)
                heroCard.SizeChanged += delegate
                {
                    heroCard.Clip = new System.Windows.Media.RectangleGeometry(
                        new Rect(0, 0, heroCard.ActualWidth, heroCard.ActualHeight), 10, 10);
                };
            ((Button)_window.FindName("QuickLogButton")).Click += (s, e) => OpenLog();
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemThemeChanged;
            _window.Closed += (s, e) => Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemThemeChanged;
            var author = (System.Windows.Documents.Hyperlink)_window.FindName("AuthorLink");
            author.RequestNavigate += (s, e) => { OpenUrl("https://github.com/TheAutomatic/dlss-5-amd-project"); e.Handled = true; };
            var pack = (System.Windows.Documents.Hyperlink)_window.FindName("PackLink");
            if (pack != null) pack.RequestNavigate += (s, e) => { OpenUrl("https://space.bilibili.com/166753728"); e.Handled = true; };

            _optiButton = (Button)_window.FindName("OptiBtn");
            _logButton = (Button)_window.FindName("LogBtn");
            _hotkeysButton = (Button)_window.FindName("HotkeysBtn");
            _diagButton = (Button)_window.FindName("DiagBtn");
            _unlockerStatus = (TextBlock)_window.FindName("UnlockerStatus");
            _unlockerImportBtn = (Button)_window.FindName("UnlockerImportBtn");
            _openPluginsBtn = (Button)_window.FindName("OpenPluginsBtn");
            if (_optiButton != null) _optiButton.Click += (s, e) => OnOptiButton();
            if (_logButton != null) _logButton.Click += (s, e) => OpenLog();
            if (_hotkeysButton != null) _hotkeysButton.Click += (s, e) => ShowHotkeysDialog();
            if (_diagButton != null) _diagButton.Click += (s, e) => ShowDiagnosticsDialog();
            if (_unlockerImportBtn != null) _unlockerImportBtn.Click += (s, e) => ImportUnlockerAsi();
            if (_openPluginsBtn != null) _openPluginsBtn.Click += (s, e) => OpenPluginsFolder();
            _compatSummary = (TextBlock)_window.FindName("CompatSummary");
            _compatStatus = (TextBlock)_window.FindName("CompatStatus");
            _compatRepairBtn = (Button)_window.FindName("CompatRepairBtn");
            _compatRestoreBtn = (Button)_window.FindName("CompatRestoreBtn");
            _compatHelpBtn = (Button)_window.FindName("CompatHelpBtn");
            if (_compatRepairBtn != null) _compatRepairBtn.Click += delegate { CompatRepair(); };
            if (_compatRestoreBtn != null) _compatRestoreBtn.Click += delegate { CompatRestore(); };
            if (_compatHelpBtn != null) _compatHelpBtn.Click += delegate { CompatHelp(); };
            InitProfiles();

            _window.DragOver += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effects = DragDropEffects.Copy;
            };
            _window.Drop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null || files.Length == 0) return;
                var path = files[0];
                if (File.Exists(path)) path = Path.GetDirectoryName(path);
                if (path != null)
                {
                    _dir = path;
                    Refresh();
                }
            };

            RefreshPanelLanguage();
            Refresh();
            return _window;
        }

        // ---------------------------------------------------------------- refresh
        static void Refresh()
        {
            RenderNow();
            // The button is install OR uninstall, so it has to be re-evaluated on every refresh.
            UpdateOptiButton();
            // 上游同款：扫描/检查期间名字栏底部的进度条进入加载动画，完成后停止。
            if (_heroProgress != null) _heroProgress.IsIndeterminate = true;
            // 与上游启动器一致：窗口先渲染缓存，扫描 EXE、拉 Wiki、找封面都在后台做，完成后回填。
            var generation = ++_refreshGeneration;
            var dir = _dir;
            System.Threading.Tasks.Task.Run(delegate
            {
                if (!string.Equals(_gameExeDir, dir, StringComparison.OrdinalIgnoreCase))
                {
                    ExeCandidate best = null;
                    try
                    {
                        var scan = FolderGameScanner.ScanAsync(dir, System.Threading.CancellationToken.None, null).Result;
                        int bestScore = int.MaxValue;
                        foreach (var candidate in scan.Candidates)
                        {
                            if (candidate.Auxiliary || IsPanelIgnoredExe(candidate.RelativePath)) continue;
                            int score = candidate.Rank;
                            // Prefer EXEs directly in the opened folder over deep subfolders
                            if (candidate.RelativePath.IndexOf('\\') < 0 && candidate.RelativePath.IndexOf('/') < 0)
                                score -= 60;
                            if (best == null || score < bestScore)
                            {
                                best = candidate;
                                bestScore = score;
                            }
                        }
                    }
                    catch { }
                    _gameExeCache = best == null ? null : new FileInfo(best.Path);
                    _gameExeDir = dir;
                }
                var advice = AdviceHitFor(dir);
                // hero 背景：本地封面图优先（Steam library_hero / header / 启动图），
                // 没有就用扫描到的游戏 EXE 的 Shell 图标。全部离线，不联网拉图。
                var hero = FindHeroImage(dir);
                var heroFromIcon = false;
                if (hero == null && _gameExeCache != null && File.Exists(_gameExeCache.FullName))
                {
                    hero = _gameExeCache.FullName;
                    heroFromIcon = true;
                }
                var compat = CheckCompat(dir);
                _window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (generation != _refreshGeneration || !string.Equals(_dir, dir, StringComparison.OrdinalIgnoreCase)) return;
                    RenderNow();
                    UpdateCompatUi(compat);
                    if (_heroProgress != null) _heroProgress.IsIndeterminate = false;
                    LocalArtwork.Load(_heroArtwork, hero, heroFromIcon ? 256 : 1000, heroFromIcon, !heroFromIcon, delegate(System.Windows.Media.ImageSource image)
                    {
                        _heroBgBrush.ImageSource = image;
                        // 字母水印只在“图标已显示”时隐藏，其余情况（本地图/无图）保持可见。
                        if (_heroMonogram != null)
                            _heroMonogram.Visibility = heroFromIcon && image != null ? Visibility.Collapsed : Visibility.Visible;
                    });
                }));
            });
        }

        static void RenderNow()
        {
            _list.Children.Clear();
            var current = CurrentInjection();
            var occupied = Occupied();
            var advice = AdviceCached();
            var recommend = advice != null ? advice.Recommended : null;
            var alternatives = AlternativeNames(advice);

            foreach (var name in Candidates)
            {
                var suffix = name + ".dll";
                var isOurs = current != null && string.Equals(current.Name, name, StringComparison.OrdinalIgnoreCase);
                var isOcc = occupied.Contains(name);
                var isRec = !string.IsNullOrEmpty(recommend) && string.Equals(recommend, suffix, StringComparison.OrdinalIgnoreCase);
                var isAlt = !isOurs && !isOcc && !isRec && alternatives.Contains(suffix);

                var row = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(12, 6, 10, 6),
                    Margin = new Thickness(0, 0, 8, 8),
                    BorderThickness = new Thickness(1),
                    BorderBrush = isOurs ? LauncherTheme.Brush("ThemeSuccess")
                                : isOcc ? LauncherTheme.Brush("ThemeWarning")
                                : isRec ? LauncherTheme.Brush("ThemeAccent")
                                : LauncherTheme.Brush("ThemeBorder"),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    Background = isOurs ? LauncherTheme.Brush("ThemeSuccessBg")
                               : isOcc ? LauncherTheme.Brush("ThemeWarningBg")
                               : LauncherTheme.Brush("ThemeSubtle")
                };
                var rowPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var label = new TextBlock
                {
                    Text = suffix,
                    FontSize = 13.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    FontWeight = (isOurs || isRec) ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = isOurs ? LauncherTheme.Brush("ThemeSuccess")
                               : isOcc ? LauncherTheme.Brush("ThemeWarning")
                               : isRec ? LauncherTheme.Brush("ThemeAccent")
                               : LauncherTheme.Brush("ThemeInk")
                };
                rowPanel.Children.Add(label);
                var chip = StateChip(isOurs, isOcc, isRec, isAlt);
                if (chip != null)
                {
                    chip.Margin = new Thickness(8, 0, 0, 0);
                    rowPanel.Children.Add(chip);
                }
                row.Child = rowPanel;
                var capture = name;
                row.MouseLeftButtonUp += (s, e) => SwitchTo(capture);
                _list.Children.Add(row);
            }
            UpdateProxyHint();

            // Hero 卡：顶部小字=目录路径，大字=游戏名，说明区=分组标签行，底部=横排按钮。
            var exe = GameExe();
            var scanned = string.Equals(_gameExeDir, _dir, StringComparison.OrdinalIgnoreCase);
            _heroKicker.Text = _dir;
            var title = advice != null
                ? (advice.WikiName ?? FirstProfileName(advice.Profile)) : null;
            if (string.IsNullOrEmpty(title)) title = Path.GetFileName(_dir.TrimEnd('\\', '/'));
            _heroTitle.Text = title;
            _heroMonogram.Text = string.IsNullOrEmpty(title) ? "N"
                : title.Substring(0, 1).ToUpperInvariant();
            _heroFacts.Children.Clear();
            AddHeroFact(L("程序", "exe"), exe != null ? exe.Name
                : scanned ? L("未找到（可拖入 EXE 指定）", "not found (drop the EXE here)")
                : L("正在扫描…", "scanning…"), 0);
            if (advice == null)
            {
                AddHeroFact("Wiki", L("正在获取 Wiki 与支持列表…", "fetching wiki data…"), 1);
            }
            else
            {
                AddHeroFact("Wiki", WikiFact(advice), 1);
                AddHeroFact(L("OptiPatcher支持", "OptiPatcher"), OptiFact(advice), 2);
            }
            AddNrLayerFact();
            // 刷新时保留当前背景图：LocalArtwork 有缓存，同目录刷新返回同一实例不会重绘；
            // 清空再加载会闪。换目录时由新结果（或 null）自然替换。

            _bottomLed.Fill = current != null ? LauncherTheme.Brush("ThemeSuccess") : LauncherTheme.Brush("ThemeWarning");
            _bottomStatus.Text = current != null
                ? L("已注入 ", "active: ") + current.Name + ".dll"
                : L("未检测到注入", "no injection detected");
            RefreshHardware();

            SelectGameProfiles();
        }

        // 行尾状态芯片：只给"这条对当前游戏有意义"的状态做芯片。名单里其余的代理不需要
        // "备用"之类的标签——它们只是可点的名字。填充只留给"当前注入"（唯一已经生效的状态），
        // 其余都是描边：首选靠主题色描边 + 名字加粗已经够显眼，实心块会把七个行里的一行压成按钮。
        static Border StateChip(bool isOurs, bool isOcc, bool isRec, bool isAlt)
        {
            string text, foreKey, backKey, borderKey;
            if (isOurs) { text = L("当前注入", "in use"); foreKey = "ThemeOnAccent"; backKey = "ThemeSuccess"; borderKey = null; }
            else if (isOcc) { text = L("被占用", "taken"); foreKey = "ThemeWarning"; backKey = null; borderKey = "ThemeWarning"; }
            else if (isRec) { text = L("Wiki 首选", "wiki pick"); foreKey = "ThemeAccent"; backKey = null; borderKey = "ThemeAccent"; }
            else if (isAlt) { text = L("Wiki 备选", "also ok"); foreKey = "ThemeMuted"; backKey = null; borderKey = "ThemeBorder"; }
            else return null;
            var chip = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(borderKey == null ? 0 : 1),
                Padding = new Thickness(8, 2, 8, 3),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = 10.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = LauncherTheme.Brush(foreKey)
                }
            };
            if (backKey != null) chip.Background = LauncherTheme.Brush(backKey);
            if (borderKey != null) chip.BorderBrush = LauncherTheme.Brush(borderKey);
            return chip;
        }

        // 除首选之外，Wiki 游戏规则或 Wiki 表格还提到过的代理名（已带 .dll，已去掉首选本身）。
        static HashSet<string> AlternativeNames(WikiAdvice advice)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (advice == null) return set;
            AddProxyNames(set, advice.Profile != null ? advice.Profile.Alternatives : null);
            AddProxyNames(set, advice.WikiProxies);
            var preferred = advice.Recommended;
            if (!string.IsNullOrEmpty(preferred)) set.Remove(preferred);
            return set;
        }

        static void AddProxyNames(HashSet<string> set, string[] names)
        {
            if (names == null) return;
            foreach (var name in names)
                if (!string.IsNullOrEmpty(name)) set.Add(name.IndexOf('.') >= 0 ? name : name + ".dll");
        }

        // ---------------------------------------------------------------- NR layer vs frame generation
        // 实测（2026-11-05，《尘白禁区》）：逐帧闪跟层怎么摆没关系，跟「插件有没有 adopt 上插帧的
        // swap chain」有关系，而 adopt 只看调用者是不是 OptiScaler 自己 —— 所以判据是游戏目录里
        // 有没有那个外部解锁插件。没有它，NR 只落在每 N 个呈现里的 1 个，插出来的帧全是裸图。
        // 层的组合照旧显示（在 NR Control 里随手就能改错），但不再当作闪的解释。
        static void AddNrLayerFact()
        {
            var asiIni = Path.Combine(_dir, "dlssnr-amd.ini");
            if (File.Exists(asiIni))
                AddHeroFact(L("NR 层", "NR layer"), NrLayerState(asiIni), 1);

            UpdateUnlockerStatus();
        }

        static void UpdateUnlockerStatus()
        {
            if (_unlockerStatus == null) return;
            var unlockers = FindFrameGenUnlockers();
            if (unlockers.Count > 0)
            {
                _unlockerStatus.Text = string.Join(", ", unlockers);
                _unlockerStatus.Foreground = LauncherTheme.Brush("ThemeSuccess");
            }
            else
            {
                _unlockerStatus.Text = L("未检测到（可选导入 .asi）", "Not detected (optional .asi)");
                _unlockerStatus.Foreground = LauncherTheme.Brush("ThemeMuted");
            }
        }

        static string ResolvePluginsFolder()
        {
            var configured = IniValue(Path.Combine(_dir, "OptiScaler.ini"), "Plugins", "Path").Trim().Trim('"');
            if (configured.Length > 0 && !configured.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                try { return Path.IsPathRooted(configured) ? configured : Path.Combine(_dir, configured); }
                catch { }
            }
            return Path.Combine(_dir, "OptiScaler", "plugins");
        }

        static void ImportUnlockerAsi()
        {
            var ofd = new Microsoft.Win32.OpenFileDialog
            {
                Title = L("选择 XeFG / MFG 解锁插件 (.asi)", "Select XeFG / MFG Unlocker (.asi)"),
                Filter = "ASI Plugins (*.asi)|*.asi|All files (*.*)|*.*"
            };
            if (ofd.ShowDialog(_window) != true) return;
            try
            {
                var destDir = ResolvePluginsFolder();
                Directory.CreateDirectory(destDir);
                var dest = Path.Combine(destDir, Path.GetFileName(ofd.FileName));
                File.Copy(ofd.FileName, dest, true);
                UpdateUnlockerStatus();
                CompatNote(L("已导入插件：", "Imported plugin: ") + Path.GetFileName(dest));
            }
            catch (Exception ex) { CompatNote(L("导入失败：", "Import failed: ") + ex.Message); }
        }

        static void OpenPluginsFolder()
        {
            try
            {
                var destDir = ResolvePluginsFolder();
                Directory.CreateDirectory(destDir);
                Process.Start(new ProcessStartInfo(destDir) { UseShellExecute = true });
            }
            catch (Exception ex) { CompatNote(L("打开目录失败：", "Open failed: ") + ex.Message); }
        }

        // The XeSS frame-generation unlocker, by any of the names it ships under. The loader looks in
        // [Plugins] Path (relative to the game directory) and falls back to OptiScaler\plugins.
        static List<string> FindFrameGenUnlockers()
        {
            var found = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folders = new List<string> { Path.Combine(_dir, "OptiScaler", "plugins"), Path.Combine(_dir, "plugins") };
            var configured = IniValue(Path.Combine(_dir, "OptiScaler.ini"), "Plugins", "Path").Trim().Trim('"');
            if (configured.Length > 0 && !configured.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                try { folders.Insert(0, Path.IsPathRooted(configured) ? configured : Path.Combine(_dir, configured)); }
                catch { }
            }
            foreach (var folder in folders)
            {
                try
                {
                    if (!Directory.Exists(folder)) continue;
                    foreach (var file in Directory.GetFiles(folder, "*.asi"))
                    {
                        var stem = Path.GetFileNameWithoutExtension(file);
                        var lower = stem.ToLowerInvariant();
                        if ((lower.Contains("mfgunlocker") || lower.Contains("xefgunlock") || lower.Contains("mfg-unlocker")) && seen.Add(stem))
                            found.Add(stem);
                    }
                }
                catch { }
            }
            return found;
        }

        static string IniValue(string path, string section, string key)
        {
            try
            {
                string current = null;
                foreach (var raw in File.ReadAllLines(path))
                {
                    var line = raw.Trim();
                    if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
                    {
                        current = line.Substring(1, line.Length - 2).Trim();
                        continue;
                    }
                    if (!string.Equals(current, section, StringComparison.OrdinalIgnoreCase)) continue;
                    var split = line.IndexOf('=');
                    if (split <= 0) continue;
                    if (string.Equals(line.Substring(0, split).Trim(), key, StringComparison.OrdinalIgnoreCase))
                        return line.Substring(split + 1).Trim();
                }
            }
            catch { }
            return "";
        }

        static bool FrameGenerationOn()
        {
            var ini = Path.Combine(_dir, "OptiScaler.ini");
            if (!File.Exists(ini)) return false;
            var enabled = IniValue(ini, "FrameGen", "Enabled").Trim().ToLowerInvariant();
            if (enabled != "true" && enabled != "1") return false;
            var output = IniValue(ini, "FrameGen", "FGOutput").Trim().ToLowerInvariant();
            return output.Length > 0 && output != "nofg" && output != "auto";
        }

        // 真正会跑的层：[NRControl] Layers=1 时每个启用的 [LayerN] 都跑；默认（0）只有第一层；
        // 完全没有 [LayerN] 段时才轮到 [RenoDX] / [wilsjo2] 段本身。
        static string NrLayerState(string asiIni)
        {
            var multi = IniValue(asiIni, "NRControl", "Layers").Trim();
            var running = new List<string>();
            for (var n = 1; n <= 30; n++)
            {
                var section = "Layer" + n.ToString(CultureInfo.InvariantCulture);
                var enabled = IniValue(asiIni, section, "Enabled").Trim().ToLowerInvariant();
                if (enabled != "1" && enabled != "true") continue;
                running.Add(section);
                if (multi != "1") break;
            }

            if (running.Count == 0)
            {
                var style = IniValue(asiIni, "RenoDX", "Enabled").Trim().ToLowerInvariant();
                var processing = style == "0" || style == "false" ? "wilsjo2" : "renodx";
                var hook = IniValue(asiIni, "RenoDX", "NRHookPoint").Trim();
                var placement = hook == "1" ? "before" : hook == "0" ? "after" : "present";
                return processing + " " + placement;
            }

            var parts = new List<string>();
            foreach (var section in running)
            {
                var processing = IniValue(asiIni, section, "Processing").Trim().ToLowerInvariant();
                var placement = IniValue(asiIni, section, "Placement").Trim().ToLowerInvariant();
                if (processing.Length == 0) processing = "renodx";
                if (placement.Length == 0) placement = "present";
                parts.Add(processing + " " + placement);
            }
            return string.Join(" + ", parts);
        }

        // 列表上方的说明行：有首选就把名字直接写在这里（行内芯片之外再给一次显式答案），
        // 没首选就明说"Wiki 没记"，而不是留一句谁都像的"点击切换"。
        static void UpdateProxyHint()
        {
            var hint = _window == null ? null : _window.FindName("ProxyHint") as TextBlock;
            if (hint == null) return;
            hint.Inlines.Clear();
            var advice = AdviceCached();
            if (advice == null)
            {
                AddHintRun(hint, L("点击切换，立即生效 · 正在获取 Wiki 推荐…", "Click to switch · fetching wiki data…"), "ThemeMuted", false);
                return;
            }
            var preferred = advice.Recommended;
            if (string.IsNullOrEmpty(preferred))
            {
                // "先试 dxgi" is not a guess: 687 of the 707 upstream proxy rules prefer it, and the
                // row-level 被占用 chip still stops the switch if the game owns that name.
                AddHintRun(hint, advice.WikiName != null
                    ? L("Wiki 收录了这个游戏，但没记代理名：先试 dxgi.dll", "Listed on the wiki with no proxy recorded: start with dxgi.dll")
                    : L("Wiki 没有这个游戏的记录：先试 dxgi.dll，进不去再逐个换", "No wiki record for this game: start with dxgi.dll, then try the others"), "ThemeWarning", false);
                return;
            }
            // A profile rule really has two facts (preferred, then the ones that also worked), so it
            // gets two lines. A wiki-table hit is just the list of DLLs that row mentions: one line.
            var fromRule = advice.Profile != null && !string.IsNullOrEmpty(advice.Profile.Preferred);
            var also = OrderedAlternatives(advice, preferred);
            AddHintRun(hint, fromRule ? L("Wiki 首选 ", "Wiki pick ") : L("Wiki 推荐 ", "wiki lists "), "ThemeMuted", false);
            AddHintRun(hint, preferred, "ThemeAccent", true);
            if (also.Count > 0 && fromRule)
            {
                hint.Inlines.Add(new System.Windows.Documents.LineBreak());
                AddHintRun(hint, L("Wiki 备选 ", "Also tried "), "ThemeMuted", false);
                AddHintRun(hint, string.Join(" / ", also), "ThemeInk", false);
            }
            else if (also.Count > 0)
            {
                AddHintRun(hint, " / " + string.Join(" / ", also), "ThemeMuted", false);
            }
        }

        // 备选名按注入名单的固定顺序排，避免 profile 数组顺序变化让文字左右跳动。
        static List<string> OrderedAlternatives(WikiAdvice advice, string preferred)
        {
            var alt = AlternativeNames(advice);
            var ordered = new List<string>();
            foreach (var name in Candidates)
            {
                var suffix = name + ".dll";
                if (!string.Equals(suffix, preferred, StringComparison.OrdinalIgnoreCase) && alt.Contains(suffix))
                    ordered.Add(suffix);
            }
            return ordered;
        }

        static void AddHintRun(TextBlock hint, string text, string foreKey, bool bold)
        {
            hint.Inlines.Add(new System.Windows.Documents.Run(text)
            {
                Foreground = LauncherTheme.Brush(foreKey),
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
            });
        }

        static string WikiFact(WikiAdvice advice)
        {
            if (advice.Profile != null)
            {
                var alt = advice.Profile.Alternatives != null ? string.Join(" / ", advice.Profile.Alternatives) : "";
                return L("首选 ", "preferred ") + advice.Profile.Preferred
                    + (alt.Length > 0 ? L("；备选 ", "; alternatives ") + alt : "");
            }
            if (advice.WikiName != null)
            {
                return advice.WikiProxies != null && advice.WikiProxies.Length > 0
                    ? advice.WikiName + " → " + string.Join(" / ", advice.WikiProxies)
                    : advice.WikiName + L("（未注明 DLL，可任选尝试）", " (no proxy recorded, any name may work)");
            }
            return L("无此游戏记录", "no record for this game");
        }
        static string OptiFact(WikiAdvice advice)
        {
            return advice.OptiDlss != null
                ? L("Wiki 收录，支持 DLSS ", "listed: DLSS ") + advice.OptiDlss + L(" / DLSS-FG ", " / DLSS-FG ") + advice.OptiFg
                : L("Wiki 未收录此游戏", "not listed for this game");
        }

        // hero 卡说明行：左侧彩色小标签，右侧内容铺满剩余宽度并自动换行；
        // hero 卡固定深底（同上游），所以配色用固定低饱和色而不是主题资源。
        static void AddHeroFact(string tag, string text, int palette)
        {
            var back = new[]
            {
                System.Windows.Media.Color.FromRgb(0x2A, 0x3A, 0x4F),
                System.Windows.Media.Color.FromRgb(0x23, 0x40, 0x2F),
                System.Windows.Media.Color.FromRgb(0x46, 0x32, 0x1F),
                System.Windows.Media.Color.FromRgb(0x4A, 0x24, 0x24),
            }[palette];
            var fore = new[]
            {
                System.Windows.Media.Color.FromRgb(0xA9, 0xC4, 0xE8),
                System.Windows.Media.Color.FromRgb(0x9B, 0xD8, 0xB4),
                System.Windows.Media.Color.FromRgb(0xE8, 0xC6, 0x9A),
                System.Windows.Media.Color.FromRgb(0xF2, 0xA8, 0xA0),
            }[palette];
            var badgeBack = new System.Windows.Media.SolidColorBrush(back); badgeBack.Freeze();
            var badgeFore = new System.Windows.Media.SolidColorBrush(fore); badgeFore.Freeze();
            var ink = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xDC, 0xE4, 0xEE)); ink.Freeze();

            var row = new System.Windows.Controls.DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            var badge = new Border
            {
                Background = badgeBack,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 1.5, 7, 1.5),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = tag, FontSize = 10, Foreground = badgeFore }
            };
            System.Windows.Controls.DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);
            row.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                Foreground = ink,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Top
            });
            _heroFacts.Children.Add(row);
        }

        static string _hardwareDetails, _hardwareDriver;

        /// <summary>底栏硬件信息：与上游同源逻辑——物理显卡名 + Adrenalin 版本（AMD 才有），
        /// 悬浮提示含 Windows 驱动版本。</summary>
        static void RefreshHardware()
        {
            if (_hardwareText == null) return;
            if (_hardwareDetails == null)
            {
                var adapter = ReadPhysicalAdapter();
                if (adapter == null) _hardwareDetails = L("GPU 信息不可用", "GPU unavailable");
                else
                {
                    _hardwareDetails = adapter.Name
                        + (string.IsNullOrWhiteSpace(adapter.RadeonVersion) ? "" : " · Adrenalin " + adapter.RadeonVersion.Trim());
                    _hardwareDriver = adapter.WindowsDriver;
                }
            }
            _hardwareText.Text = _hardwareDetails;
            _hardwareText.ToolTip = L("检测到的物理显卡；不代表游戏当前使用的渲染显卡。", "Detected physical GPU; not a claim about the game's rendering adapter.")
                + (string.IsNullOrWhiteSpace(_hardwareDriver) ? "" : L("\nWindows 驱动版本：", "\nWindows driver version: ") + _hardwareDriver);
        }

        sealed class PanelHardwareAdapter
        {
            public string Name, WindowsDriver, RadeonVersion;
        }

        static readonly string[] NonPhysicalAdapterNames = { "virtual", "remote", "gameviewer", "uu", "parsec", "basic", "indirect", "rdp", "citrix", "vmware", "vnc", "displaylink" };

        static bool ContainsHardwareText(string value, string text)
        {
            return value.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static int PhysicalAdapterRank(string name, string device)
        {
            foreach (var excluded in NonPhysicalAdapterNames)
                if (ContainsHardwareText(name, excluded)) return -1;
            if (!string.IsNullOrEmpty(device) && !device.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)) return -1;
            if (ContainsHardwareText(name, "NVIDIA")) return 0;
            if (ContainsHardwareText(name, "AMD") || ContainsHardwareText(name, "Radeon"))
            {
                bool integrated = ContainsHardwareText(name, "Vega") && !ContainsHardwareText(name, "RX Vega") || ContainsHardwareText(name, "Radeon(TM) Graphics") ||
                    ContainsHardwareText(name, "Radeon Graphics") || ContainsHardwareText(name, "Ryzen") ||
                    ContainsHardwareText(name, "Radeon 610M") || ContainsHardwareText(name, "Radeon 660M") ||
                    ContainsHardwareText(name, "Radeon 680M") || ContainsHardwareText(name, "Radeon 740M") ||
                    ContainsHardwareText(name, "Radeon 760M") || ContainsHardwareText(name, "Radeon 780M") ||
                    ContainsHardwareText(name, "Radeon 880M") || ContainsHardwareText(name, "Radeon 890M");
                return integrated ? 1 : 0;
            }
            if (ContainsHardwareText(name, "Intel")) return ContainsHardwareText(name, "Arc A") || ContainsHardwareText(name, "Arc B") ||
                ContainsHardwareText(name, "Arc(TM) A") || ContainsHardwareText(name, "Arc(TM) B") ? 0 : 2;
            return -1;
        }

        static PanelHardwareAdapter ReadPhysicalAdapter()
        {
            PanelHardwareAdapter best = null;
            int bestRank = int.MaxValue;
            bool bestPrimary = false;
            string primary = "";
            try
            {
                using (var video = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\VIDEO"))
                    if (video != null) primary = Convert.ToString(video.GetValue(@"\Device\Video0"));
                const string machinePrefix = @"\Registry\Machine\";
                if (primary.StartsWith(machinePrefix, StringComparison.OrdinalIgnoreCase))
                    using (var mapped = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(primary.Substring(machinePrefix.Length)))
                        primary = mapped == null ? "" : Convert.ToString(mapped.GetValue("Driver"));
            }
            catch { }
            try
            {
                using (var root = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (root != null) foreach (var name in root.GetSubKeyNames())
                    {
                        int index; if (name.Length != 4 || !int.TryParse(name, out index)) continue;
                        try
                        {
                            using (var key = root.OpenSubKey(name))
                            {
                                if (key == null) continue;
                                string gpu = Convert.ToString(key.GetValue("DriverDesc"));
                                if (string.IsNullOrWhiteSpace(gpu)) continue;
                                int rank = PhysicalAdapterRank(gpu, Convert.ToString(key.GetValue("MatchingDeviceId")));
                                if (rank < 0) continue;
                                bool isPrimary = primary.EndsWith(@"\" + name, StringComparison.OrdinalIgnoreCase);
                                if (best == null || rank < bestRank || (rank == bestRank && isPrimary && !bestPrimary))
                                {
                                    best = new PanelHardwareAdapter
                                    {
                                        Name = gpu,
                                        // 与上游一致：不从 Windows 驱动号推 Adrenalin 版本，读 RadeonSoftwareVersion。
                                        WindowsDriver = Convert.ToString(key.GetValue("DriverVersion")),
                                        RadeonVersion = ContainsHardwareText(gpu, "AMD") || ContainsHardwareText(gpu, "Radeon")
                                            ? Convert.ToString(key.GetValue("RadeonSoftwareVersion")) : null
                                    };
                                    bestRank = rank; bestPrimary = isPrimary;
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return best;
        }

        // ---------------------------------------------------------------- injection
        sealed class Loader
        {
            public string Name;
            public string Path;
        }

        static Loader CurrentInjection()
        {
            foreach (var n in Candidates)
            {
                var f = System.IO.Path.Combine(_dir, n + ".dll");
                if (File.Exists(f) && IsOurs(f)) return new Loader { Name = n, Path = f };
            }
            return null;
        }

        static List<string> Occupied()
        {
            var list = new List<string>();
            foreach (var n in Candidates)
            {
                var f = System.IO.Path.Combine(_dir, n + ".dll");
                if (File.Exists(f) && !IsOurs(f)) list.Add(n);
            }
            return list;
        }

        static bool IsOurs(string path)
        {
            try
            {
                var vi = FileVersionInfo.GetVersionInfo(path);
                return string.Equals(vi.ProductName, "OptiScaler", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(vi.FileDescription, "OptiScaler", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        static void SwitchTo(string target)
        {
            var cur = CurrentInjection();
            if (cur == null) { PanelStatus(L("目录里没有找到 OptiScaler 的注入。", "No OptiScaler injection found in this folder.")); return; }
            if (string.Equals(cur.Name, target, StringComparison.OrdinalIgnoreCase))
            {
                PanelStatus(L("已经是这个注入名了。", "Already on this proxy name."));
                return;
            }
            var dest = System.IO.Path.Combine(_dir, target + ".dll");
            if (File.Exists(dest))
            {
                if (IsOurs(dest))
                {
                    var answer = DialogTheme.Show(_window, L("旧的 " + target + ".dll 是我们之前的注入，删除它并改用当前这份？",
                            "The old " + target + ".dll is our earlier injection. Delete it and keep the current one?"),
                        L("确认", "Confirm"), MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (answer != MessageBoxResult.Yes) return;
                    File.Delete(dest);
                }
                else
                {
                    PanelStatus(target + L(".dll 被游戏或其它 mod 占用，不覆盖。", ".dll is owned by the game or another mod; not overwritten."));
                    return;
                }
            }
            try
            {
                File.Move(cur.Path, dest);
                PanelStatus(L("已切换到 ", "Switched to ") + target + L(".dll，立即生效。", ".dll, effective immediately."));
            }
            catch (Exception ex) { PanelStatus(L("切换失败：", "Switch failed: ") + ex.Message); }
            Refresh();
        }

        // ---------------------------------------------------------------- language
        static void SetLanguage(string language)
        {
            if (language != "zh" && language != "en") return;
            if (language == _language) return;
            _language = language;
            SaveLanguage(language);
            RefreshPanelLanguage();
        }

        static void SetText(string name, string text)
        {
            var block = _window.FindName(name) as TextBlock;
            if (block != null) block.Text = text;
        }

        // 上游 RefreshPresentationLanguage 的面板版：切换语言时全量刷新界面文案。
        static void RefreshPanelLanguage()
        {
            var zh = _language == "zh";
            _window.Title = L("OptiScaler 代理切换", "OptiScaler Proxy Switch");
            var langZh = _window.FindName("LangZh") as Button;
            var langEn = _window.FindName("LangEn") as Button;
            if (langZh != null)
            {
                langZh.Content = "中";
                langZh.Background = LauncherTheme.Brush(zh ? "ThemeSurface" : "ThemeSubtle");
            }
            if (langEn != null) langEn.Background = LauncherTheme.Brush(zh ? "ThemeSubtle" : "ThemeSurface");
            SetText("ProxyHeading", L("注入代理", "Injection proxy"));
            UpdateProxyHint();
            SetText("DiagnosticsHeading", L("插件、兼容与排错", "Plugins, Compat & Diagnostics"));
            SetText("UnlockerHeading", L("XeFG 解锁插件", "XeFG Unlocker"));
            if (_unlockerImportBtn != null) _unlockerImportBtn.Content = L("导入 .asi", "Import .asi");
            if (_openPluginsBtn != null) _openPluginsBtn.Content = L("插件目录", "Plugins Folder");
            UpdateUnlockerStatus();
            if (_compatRepairBtn != null) _compatRepairBtn.Content = L("兼容修复", "Compat Repair");
            if (_compatRestoreBtn != null) _compatRestoreBtn.Content = L(L("恢复原文件", "Restore originals"), "Restore Files");
            if (_compatHelpBtn != null) _compatHelpBtn.Content = "?";
            if (_hotkeysButton != null) _hotkeysButton.Content = L("快捷键设置", "Hotkeys");
            if (_diagButton != null) _diagButton.Content = L("日志诊断 / 打包", "Diagnose & Pack Logs");
            UpdateOptiButton();
            if (_logButton != null) _logButton.Content = L("打开日志", "Open Log");
            ((System.Windows.Documents.Run)_window.FindName("PackCaption")).Text = L("整合：", "Pack: ");
            ((System.Windows.Documents.Run)_window.FindName("AuthorCaption")).Text = L(" · 来源：", " · Source: ");
            RefreshThemeToggle();
            RefreshProfilesLanguage();
            if (_compatReport != null) UpdateCompatUi(_compatReport);
            RenderNow();
        }

        // ---------------------------------------------------------------- theme
        // 与启动器一致：顶栏一个 ThemeToggle 按钮点击弹出主题选择菜单（含 auto/light/dark/classic/midnight）。
        static void InitThemeToggle()
        {
            if (_themeToggle == null) return;
            _themeToggle.Click += (s, e) =>
            {
                var menu = new ContextMenu
                {
                    PlacementTarget = _themeToggle,
                    Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                    Style = (Style)_window.FindResource("GameContextMenu")
                };
                foreach (var id in new[] { "auto", "light", "dark", "classic", "midnight" })
                {
                    var item = new MenuItem { Header = ThemeName(id), Tag = id, IsCheckable = true, IsChecked = id == _theme };
                    item.Click += delegate(object sender, RoutedEventArgs args) { SetTheme((string)((MenuItem)sender).Tag); };
                    menu.Items.Add(item);
                }
                _themeToggle.ContextMenu = menu;
                menu.IsOpen = true;
            };
            RefreshThemeToggle();
        }

        static void SetTheme(string theme)
        {
            if (theme != "auto" && theme != "light" && theme != "dark" && theme != "classic" && theme != "midnight") return;
            _theme = theme;
            LauncherTheme.Apply(theme);
            RefreshThemeToggle();
        }

        static void RefreshThemeToggle()
        {
            if (_themeToggle == null) return;
            _themeToggle.Content = _theme == "auto" ? "◐" : _theme == "light" || _theme == "classic" ? "☀" : "☾";
            DialogTheme.SetIcon(_themeToggle, _theme == "auto" ? AutoGlyph : _theme == "light" || _theme == "classic" ? SunGlyph : MoonGlyph);
            _themeToggle.ToolTip = L("外观：", "Appearance: ") + ThemeName(_theme);
        }

        static string ThemeName(string theme)
        {
            switch (theme)
            {
                case "light": return L("浅色", "Light");
                case "dark": return L("深色", "Dark");
                case "classic": return L("经典白", "Classic White");
                case "midnight": return L("午夜蓝", "Midnight");
                default: return L("跟随系统", "System (auto)");
            }
        }

        static void OnSystemThemeChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            if (_theme != "auto" || _window == null) return;
            _window.Dispatcher.BeginInvoke(new Action(() => LauncherTheme.Apply("auto")));
        }

        // ---------------------------------------------------------------- OptiPatcher
        const string OptiPatcherUrl = "https://github.com/optiscaler/OptiPatcher/releases/download/rolling/OptiPatcher.asi";

        static bool IsPeFile(string path)
        {
            try
            {
                var head = new byte[2];
                using (var fs = File.OpenRead(path))
                {
                    if (fs.Read(head, 0, 2) != 2) return false;
                }
                return head[0] == 0x4D && head[1] == 0x5A;
            }
            catch { return false; }
        }

        // The panel no longer writes LoadAsiPlugins. On this route dlssnr-amd.asi is loaded through
        // the same switch, so a "declined OptiPatcher" write of auto used to switch Neural Rendering
        // off as collateral damage. The installer owns that key (its shipped template sets true);
        // the panel only reports what it finds.
        static bool OptiPatcherInstalled()
        {
            return File.Exists(System.IO.Path.Combine(_dir, "plugins", "OptiPatcher.asi"))
                || File.Exists(System.IO.Path.Combine(_dir, "OptiScaler", "plugins", "OptiPatcher.asi"));
        }

        static void UpdateOptiButton()
        {
            if (_optiButton == null) return;
            _optiButton.Content = OptiPatcherInstalled()
                ? L("卸载 OptiPatcher", "Uninstall OptiPatcher")
                : L("安装 OptiPatcher（DLSS 伪装增强）", "Install OptiPatcher (DLSS spoofing)");
        }

        static void OnOptiButton()
        {
            if (OptiPatcherInstalled()) UninstallOptiPatcher(); else InstallOptiPatcher();
        }

        static void UninstallOptiPatcher()
        {
            // Deleting a file is the one place that still asks.
            if (DialogTheme.Show(_window, L("删除 OptiPatcher.asi？", "Delete OptiPatcher.asi?"), "OptiPatcher",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            var removed = new List<string>();
            foreach (var candidate in new[] {
                System.IO.Path.Combine(_dir, "plugins", "OptiPatcher.asi"),
                System.IO.Path.Combine(_dir, "OptiScaler", "plugins", "OptiPatcher.asi") })
            {
                try { if (File.Exists(candidate)) { File.Delete(candidate); removed.Add(System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(candidate)) + "/OptiPatcher.asi"); } }
                catch (Exception ex) { CompatNote(L("删除失败：", "Delete failed: ") + ex.Message); return; }
            }
            CompatNote(removed.Count > 0
                ? L("已删除 ", "Removed ") + string.Join(", ", removed) + L("。重启游戏生效。", ". Restart the game to take effect.")
                : L("没有找到 OptiPatcher.asi。", "No OptiPatcher.asi found."));
            Refresh();
        }

        static void InstallOptiPatcher()
        {
            // 直接安装，不再二级确认：装不上就是下载或 PE 校验失败，会明确说。
            CompatNote(L("正在下载 OptiPatcher...", "Downloading OptiPatcher…"));
            _window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);

            string downloaded = null;
            try
            {
                var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                    "OptiPatcher-" + Guid.NewGuid().ToString("N") + ".asi");
                // 与上游安装器一致：优先用系统自带 curl.exe（Happy Eyeballs 回落 IPv4、
                // http2 等行为常能连上 HttpWebRequest 连不上的链路），失败再退 .NET 请求。
                var curl = System.IO.Path.Combine(Environment.SystemDirectory, "curl.exe");
                if (File.Exists(curl))
                {
                    var info = new ProcessStartInfo
                    {
                        FileName = curl,
                        Arguments = "-f -s -S -L --connect-timeout 10 --max-time 30 -o \"" + tmp + "\" \"" + OptiPatcherUrl + "\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using (var process = Process.Start(info))
                    {
                        process.WaitForExit(40000);
                        if (process.HasExited && process.ExitCode == 0 && IsPeFile(tmp)) downloaded = tmp;
                    }
                }
                if (downloaded == null)
                {
                    var request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(OptiPatcherUrl);
                    request.Timeout = 30000;
                    request.ReadWriteTimeout = 30000;
                    request.UserAgent = "OptiScalerPanel";
                    using (var response = request.GetResponse())
                    using (var input = response.GetResponseStream())
                    using (var output = File.Create(tmp))
                    {
                        input.CopyTo(output);
                    }
                    if (IsPeFile(tmp)) downloaded = tmp;
                    else File.Delete(tmp);
                }
            }
            catch { }

            var source = downloaded;
            if (source == null)
            {
                foreach (var candidate in new[]
                {
                    System.IO.Path.Combine(_dir, "plugins", "OptiPatcher.asi"),
                    System.IO.Path.Combine(_dir, "OptiScaler", "plugins", "OptiPatcher.asi")
                })
                {
                    if (File.Exists(candidate) && IsPeFile(candidate)) { source = candidate; break; }
                }
            }
            if (source == null)
            {
                CompatNote(L("OptiPatcher 下载失败，目录里也没有离线副本。", "Download failed and no offline copy exists in this folder."));
                return;
            }

            try
            {
                var plugins = System.IO.Path.Combine(_dir, "plugins");
                if (!Directory.Exists(plugins)) Directory.CreateDirectory(plugins);
                File.Copy(source, System.IO.Path.Combine(plugins, "OptiPatcher.asi"), true);
                CompatNote(L("OptiPatcher 安装完成，重启游戏生效。", "OptiPatcher installed. Restart the game to take effect."));
            }
            catch (Exception ex) { CompatNote(L("安装失败：", "Install failed: ") + ex.Message); }
            finally
            {
                if (source == downloaded)
                {
                    try { File.Delete(downloaded); } catch { }
                }
            }
            Refresh();
        }

        static void OpenLog()
        {
            var log = System.IO.Path.Combine(_dir, "OptiScaler.log");
            if (File.Exists(log)) { try { Process.Start(new ProcessStartInfo(log) { UseShellExecute = true }); } catch { } }
            else CompatNote(L("还没有日志（进过一次游戏才会有 OptiScaler.log）。", "No log yet (OptiScaler.log appears after one game run)."));
        }

        // ---------------------------------------------------------------- hotkeys & diagnostics
        static readonly KeyValuePair<string, string>[] HotkeyChoices = new[]
        {
            new KeyValuePair<string, string>("Insert", "0x2D"),
            new KeyValuePair<string, string>("End", "0x23"),
            new KeyValuePair<string, string>("Home", "0x24"),
            new KeyValuePair<string, string>("Delete", "0x2E"),
            new KeyValuePair<string, string>("PageUp", "0x21"),
            new KeyValuePair<string, string>("PageDown", "0x22"),
            new KeyValuePair<string, string>("F5", "0x74"),
            new KeyValuePair<string, string>("F6", "0x75"),
            new KeyValuePair<string, string>("F7", "0x76"),
            new KeyValuePair<string, string>("F8", "0x77"),
            new KeyValuePair<string, string>("F9", "0x78"),
            new KeyValuePair<string, string>("F10", "0x79"),
            new KeyValuePair<string, string>("F11", "0x7A"),
            new KeyValuePair<string, string>("F12", "0x7B"),
            new KeyValuePair<string, string>("~", "0xC0"),
        };

        static string VkToKeyName(string raw, string defName)
        {
            if (string.IsNullOrEmpty(raw)) return defName;
            var t = raw.Trim();
            if (t.Equals("auto", StringComparison.OrdinalIgnoreCase)) return defName;
            int vk;
            if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(t.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out vk))
            {
                var hex = "0x" + vk.ToString("X2", CultureInfo.InvariantCulture);
                foreach (var kv in HotkeyChoices) if (kv.Value.Equals(hex, StringComparison.OrdinalIgnoreCase)) return kv.Key;
            }
            if (int.TryParse(t, out vk))
            {
                var hex = "0x" + vk.ToString("X2", CultureInfo.InvariantCulture);
                foreach (var kv in HotkeyChoices) if (kv.Value.Equals(hex, StringComparison.OrdinalIgnoreCase)) return kv.Key;
            }
            foreach (var kv in HotkeyChoices) if (kv.Key.Equals(t, StringComparison.OrdinalIgnoreCase)) return kv.Key;
            return t;
        }

        static void SetIniKey(string path, string section, string key, string value)
        {
            var lines = File.Exists(path) ? new List<string>(File.ReadAllLines(path, System.Text.Encoding.UTF8)) : new List<string>();
            int secStart = -1, secEnd = lines.Count, keyLine = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                var trimmed = lines[i].Trim();
                if (trimmed.StartsWith("[", StringComparison.Ordinal) && trimmed.EndsWith("]", StringComparison.Ordinal))
                {
                    if (secStart >= 0) { secEnd = i; break; }
                    if (string.Equals(trimmed.Substring(1, trimmed.Length - 2).Trim(), section, StringComparison.OrdinalIgnoreCase))
                        secStart = i;
                    continue;
                }
                if (secStart >= 0)
                {
                    var eq = trimmed.IndexOf('=');
                    if (eq > 0 && string.Equals(trimmed.Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase))
                    { keyLine = i; break; }
                }
            }
            if (keyLine >= 0) lines[keyLine] = key + "=" + value;
            else if (secStart >= 0) lines.Insert(secEnd, key + "=" + value);
            else { if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0) lines.Add(""); lines.Add("[" + section + "]"); lines.Add(key + "=" + value); }
            File.WriteAllLines(path, lines.ToArray(), new System.Text.UTF8Encoding(false));
        }

        static void ShowHotkeysDialog()
        {
            var optiIni = System.IO.Path.Combine(_dir, "OptiScaler.ini");
            var nrIni = System.IO.Path.Combine(_dir, "dlssnr-amd.ini");
            if (!File.Exists(optiIni) && !File.Exists(nrIni))
            {
                CompatNote(L("当前目录没有找到 OptiScaler.ini 或 dlssnr-amd.ini。", "Neither OptiScaler.ini nor dlssnr-amd.ini found here."));
                return;
            }

            var dlg = new Window
            {
                Owner = _window,
                Title = L("快捷键设置", "Hotkey Settings"),
                Width = 420,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize,
                Background = LauncherTheme.Brush("ThemeCanvas"),
                Foreground = LauncherTheme.Brush("ThemeInk")
            };
            var root = new StackPanel { Margin = new Thickness(18) };
            root.Children.Add(new TextBlock
            {
                Text = L("修改后立即写入配置文件（重启游戏生效；笔记本无 Insert/End 可改用 F8~F12）",
                         "Written to INI immediately (restart game to apply; laptops without Insert/End can use F8-F12)."),
                TextWrapping = TextWrapping.Wrap,
                Foreground = LauncherTheme.Brush("ThemeMuted"),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 0, 12)
            });

            Func<string, string, ComboBox> addRow = (title, current) =>
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 });
                var cb = new ComboBox { Height = 30 };
                foreach (var kv in HotkeyChoices) cb.Items.Add(kv.Key);
                cb.SelectedItem = current;
                if (cb.SelectedItem == null) { cb.Items.Insert(0, current); cb.SelectedIndex = 0; }
                Grid.SetColumn(cb, 1);
                row.Children.Add(cb);
                root.Children.Add(row);
                return cb;
            };

            var optiVal = File.Exists(optiIni) ? VkToKeyName(IniValue(optiIni, "Menu", "ShortcutKey"), "Insert") : "Insert";
            var nrVal = File.Exists(nrIni) ? VkToKeyName(IniValue(nrIni, "NRControl", "MenuKey"), "End") : "End";
            var nrTogVal = File.Exists(nrIni) ? VkToKeyName(IniValue(nrIni, "RenoDX", "NRToggleKey"), "F6") : "F6";

            var cbOpti = addRow(L("OptiScaler 主菜单键", "OptiScaler Menu"), optiVal); cbOpti.IsEnabled = File.Exists(optiIni);
            var cbNr = addRow(L("DLSSNR 面板键", "DLSSNR Panel"), nrVal); cbNr.IsEnabled = File.Exists(nrIni);
            var cbNrTog = addRow(L("NR 开关快捷键", "NR Toggle Key"), nrTogVal); cbNrTog.IsEnabled = File.Exists(nrIni);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var cancel = new Button { Content = L("取消", "Cancel"), Style = (Style)_window.FindResource("SubtleButton"), Height = 30, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 8, 0) };
            cancel.Click += (s, e) => dlg.Close();
            var save = new Button { Content = L("保存", "Save"), Style = (Style)_window.FindResource("CardAction"), Height = 30, Padding = new Thickness(16, 0, 16, 0), FontWeight = FontWeights.SemiBold };
            save.Click += (s, e) =>
            {
                try
                {
                    if (File.Exists(optiIni) && cbOpti.SelectedItem != null)
                    {
                        var sel = cbOpti.SelectedItem.ToString();
                        string hex = sel;
                        foreach (var kv in HotkeyChoices) if (kv.Key.Equals(sel, StringComparison.OrdinalIgnoreCase)) { hex = kv.Value; break; }
                        SetIniKey(optiIni, "Menu", "ShortcutKey", hex);
                    }
                    if (File.Exists(nrIni))
                    {
                        if (cbNr.SelectedItem != null) SetIniKey(nrIni, "NRControl", "MenuKey", cbNr.SelectedItem.ToString());
                        if (cbNrTog.SelectedItem != null) SetIniKey(nrIni, "RenoDX", "NRToggleKey", cbNrTog.SelectedItem.ToString());
                    }
                    CompatNote(L("已保存快捷键设置（重启游戏生效）。", "Hotkeys saved (restart game to apply)."));
                    dlg.Close();
                }
                catch (Exception ex) { CompatNote(L("保存失败：", "Save failed: ") + ex.Message); }
            };
            btns.Children.Add(cancel);
            btns.Children.Add(save);
            root.Children.Add(btns);
            dlg.Content = root;
            dlg.ShowDialog();
        }

        static void ShowDiagnosticsDialog()
        {
            var findings = new List<string>();
            var optiLog = System.IO.Path.Combine(_dir, "OptiScaler.log");
            var nrLog = System.IO.Path.Combine(_dir, "dlssnr-amd.log");
            var rrLog = File.Exists(System.IO.Path.Combine(_dir, "OtterRR.log"))
                ? System.IO.Path.Combine(_dir, "OtterRR.log")
                : System.IO.Path.Combine(_dir, "openrr-amd.log");
            var srLog = System.IO.Path.Combine(_dir, "opensr-amd.log");
            var cfLog = System.IO.Path.Combine(_dir, "CameraFilters.log");

            if (!File.Exists(optiLog))
            {
                findings.Add(L("⚠ 未找到 OptiScaler.log：说明游戏尚未启动过，或当前代理 DLL 未被游戏加载（请尝试切换 winhttp.dll / version.dll / dxgi.dll）。",
                               "⚠ OptiScaler.log not found: game hasn't launched yet or current proxy DLL isn't loaded (try switching winhttp.dll / version.dll / dxgi.dll)."));
            }
            else
            {
                var txt = File.ReadAllText(optiLog);
                if (txt.IndexOf("BootstrapPackagedGame", StringComparison.OrdinalIgnoreCase) >= 0)
                    findings.Add(L("❌ 检测到 BootstrapPackagedGame：可能装到了虚幻引擎根目录的壳程序旁，请移到 Binaries\\Win64 目录！",
                                   "❌ BootstrapPackagedGame detected: installed next to UE root stub; move into Binaries\\Win64!"));
                else
                    findings.Add(L("✔ OptiScaler.log 存在（代理已成功注入）。", "✔ OptiScaler.log present (proxy injected)."));

                if (txt.IndexOf("InitFfxDx12", StringComparison.OrdinalIgnoreCase) >= 0)
                    findings.Add(L("✔ 已检测到 D3D12 / FFX 后端初始化。", "✔ D3D12 / FFX backend initialized."));
                if (txt.IndexOf("LoadAsiPlugins Loaded:", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var loaded = new List<string>();
                    foreach (var asi in new[] { "dlssnr-amd.asi", "OtterRR.asi", "openrr-amd.asi", "opensr-amd.asi", "CameraFilters.asi", "OptiPatcher.asi" })
                        if (txt.IndexOf(asi, StringComparison.OrdinalIgnoreCase) >= 0) loaded.Add(asi);
                    if (loaded.Count > 0)
                        findings.Add(L("✔ 已加载插件：", "✔ Loaded ASI: ") + string.Join(", ", loaded));
                }
                if (txt.IndexOf("nvngx_dlssd.dll", StringComparison.OrdinalIgnoreCase) < 0 && File.Exists(rrLog))
                    findings.Add(L("⚠ 日志中未见 nvngx_dlssd.dll 加载记录，光线重建可能处于待机。", "⚠ nvngx_dlssd.dll not seen in log; Ray Reconstruction may be standby."));
            }

            if (File.Exists(nrLog))
            {
                var nrTxt = File.ReadAllText(nrLog);
                findings.Add(nrTxt.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0 || nrTxt.IndexOf("Failed", StringComparison.OrdinalIgnoreCase) >= 0
                    ? L("⚠ dlssnr-amd.log 中包含错误/失败关键字，建议打包日志排查。", "⚠ dlssnr-amd.log contains error/failed entries.")
                    : L("✔ dlssnr-amd.log 存在且无明显报错。", "✔ dlssnr-amd.log present with no obvious errors."));
            }
            if (File.Exists(cfLog)) findings.Add(L("✔ CameraFilters.log 存在。", "✔ CameraFilters.log present."));
            if (File.Exists(srLog)) findings.Add(L("✔ opensr-amd.log 存在。", "✔ opensr-amd.log present."));

            var dlg = new Window
            {
                Owner = _window,
                Title = L("日志诊断与一键打包", "Log Diagnostics & Pack"),
                Width = 540,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize,
                Background = LauncherTheme.Brush("ThemeCanvas"),
                Foreground = LauncherTheme.Brush("ThemeInk")
            };
            var root = new StackPanel { Margin = new Thickness(18) };
            root.Children.Add(new TextBlock
            {
                Text = L("当前目录自动体检结果：", "Automatic checks in current folder:"),
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 8)
            });
            var box = new TextBox
            {
                Text = string.Join(Environment.NewLine + Environment.NewLine, findings),
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 260,
                Padding = new Thickness(10),
                Background = LauncherTheme.Brush("ThemeSubtle"),
                Foreground = LauncherTheme.Brush("ThemeInk"),
                BorderBrush = LauncherTheme.Brush("ThemeBorder"),
                FontSize = 12
            };
            root.Children.Add(box);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var packBtn = new Button
            {
                Content = L("一键打包日志 (.zip)", "Pack Logs (.zip)"),
                Style = (Style)_window.FindResource("CardAction"),
                Height = 30,
                Padding = new Thickness(14, 0, 14, 0),
                Margin = new Thickness(0, 0, 8, 0),
                FontWeight = FontWeights.SemiBold
            };
            packBtn.Click += (s, e) =>
            {
                try
                {
                    var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
                    var zipPath = System.IO.Path.Combine(_dir, "OptiScaler_Logs_" + stamp + ".zip");
                    var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opti_logpack_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(tmpDir);
                    int count = 0;
                    foreach (var pat in new[] { "*.log", "OptiScaler.ini", "dlssnr-amd.ini", "OtterRR.ini", "openrr-amd.ini", "CameraFilters.ini", "amd-presr-install.txt" })
                    {
                        foreach (var f in Directory.GetFiles(_dir, pat))
                        {
                            try { File.Copy(f, System.IO.Path.Combine(tmpDir, System.IO.Path.GetFileName(f)), true); count++; } catch { }
                        }
                    }
                    File.WriteAllText(System.IO.Path.Combine(tmpDir, "_diagnostics.txt"), box.Text, System.Text.Encoding.UTF8);
                    if (File.Exists(zipPath)) File.Delete(zipPath);
                    System.IO.Compression.ZipFile.CreateFromDirectory(tmpDir, zipPath);
                    try { Directory.Delete(tmpDir, true); } catch { }
                    CompatNote(L("已打包 ", "Packed ") + count + L(" 个日志/配置文件：", " files: ") + System.IO.Path.GetFileName(zipPath));
                    try { Process.Start("explorer.exe", "/select,\"" + zipPath + "\""); } catch { }
                }
                catch (Exception ex) { CompatNote(L("打包失败：", "Pack failed: ") + ex.Message); }
            };
            var closeBtn = new Button { Content = L("关闭", "Close"), Style = (Style)_window.FindResource("SubtleButton"), Height = 30, Padding = new Thickness(14, 0, 14, 0) };
            closeBtn.Click += (s, e) => dlg.Close();
            btns.Children.Add(packBtn);
            btns.Children.Add(closeBtn);
            root.Children.Add(btns);
            dlg.Content = root;
            dlg.ShowDialog();
        }

        // ---------------------------------------------------------------- compat repair
        // 上游“兼容修复”：面板做只读检查（哈希对比），修复/恢复/保留交给包内 xess-compat.ps1
        // 的事务逻辑（备份 journal、原子替换、自动回滚）。布局、文案、对话框照抄上游。
        static readonly string[][] CompatGroups =
        {
            new[] { "sr", "XeSS 超分（DX12 / Vulkan）", "libxess.dll" },
            new[] { "dx11", "XeSS 超分（DX11）", "libxess_dx11.dll" },
            new[] { "fg", "XeSS 插帧 + XeLL（配套替换）", "libxess_fg.dll", "libxell.dll" },
            new[] { "fsr_fg", "AMD FidelityFX 帧生成（DX12）", "amd_fidelityfx_framegeneration_dx12.dll" },
            new[] { "fsr_upscaler", "AMD FidelityFX 超分（DX12）", "amd_fidelityfx_upscaler_dx12.dll" },
            new[] { "fsr_loader", "AMD FidelityFX 加载器（DX12）", "amd_fidelityfx_loader_dx12.dll" },
            new[] { "fsr_vk", "AMD FidelityFX 运行库（Vulkan）", "amd_fidelityfx_vk.dll" },
        };

        sealed class CompatFileState
        {
            public string Name, GameVersion, PackageVersion;
            public bool Same;
        }
        sealed class CompatGroupState
        {
            public string Id, Label;
            public bool Ready;
            public List<CompatFileState> Files = new List<CompatFileState>();
            public bool Different
            {
                get { foreach (var file in Files) if (!file.Same) return true; return false; }
            }
        }
        sealed class CompatReport
        {
            public List<CompatGroupState> Groups = new List<CompatGroupState>();
            public bool Active, ScriptReady;
            public List<string> RestoreFiles = new List<string>();
        }

        static string AppBase
        {
            get { return System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location); }
        }

        static string Sha256File(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (var stream = File.OpenRead(path))
                {
                    var sha = System.Security.Cryptography.SHA256.Create();
                    try { return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant(); }
                    finally { sha.Dispose(); }
                }
            }
            catch { return null; }
        }

        static string VersionOf(string path)
        {
            try { return FileVersionInfo.GetVersionInfo(path).FileVersion ?? ""; }
            catch { return ""; }
        }

        static string ResolveCompatRepairScript()
        {
            var localRepair = System.IO.Path.Combine(AppBase, "compat-repair.ps1");
            var localXess = System.IO.Path.Combine(AppBase, "xess-compat.ps1");
            if (File.Exists(localRepair) && File.Exists(localXess))
                return localRepair;
            try
            {
                var cacheDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OptiScalerPanel", "compat");
                Directory.CreateDirectory(cacheDir);
                var asm = typeof(PanelWindow).Assembly;
                foreach (var name in new[] { "compat-repair.ps1", "xess-compat.ps1" })
                {
                    var dst = System.IO.Path.Combine(cacheDir, name);
                    using (var s = asm.GetManifestResourceStream("OptiScalerPanel." + name))
                    {
                        if (s == null) return null;
                        using (var fs = File.Create(dst)) s.CopyTo(fs);
                    }
                }
                return System.IO.Path.Combine(cacheDir, "compat-repair.ps1");
            }
            catch { return null; }
        }

        static CompatReport CheckCompat(string gameDir)
        {
            var report = new CompatReport();
            var packageDir = System.IO.Path.Combine(AppBase, "OptiScaler");
            report.ScriptReady = !string.IsNullOrEmpty(ResolveCompatRepairScript());
            foreach (var definition in CompatGroups)
            {
                var group = new CompatGroupState { Id = definition[0], Label = definition[1], Ready = true };
                for (var i = 2; i < definition.Length; i++)
                {
                    var name = definition[i];
                    var gamePath = System.IO.Path.Combine(gameDir, name);
                    var packagePath = System.IO.Path.Combine(packageDir, name);
                    var gameHash = Sha256File(gamePath);
                    var packageHash = Sha256File(packagePath);
                    if (packageHash == null) group.Ready = false;
                    group.Files.Add(new CompatFileState
                    {
                        Name = name,
                        GameVersion = File.Exists(gamePath) ? VersionOf(gamePath) : null,
                        PackageVersion = File.Exists(packagePath) ? VersionOf(packagePath) : null,
                        Same = gameHash != null && gameHash == packageHash
                    });
                }
                report.Groups.Add(group);
            }
            try
            {
                var journalPath = System.IO.Path.Combine(System.IO.Path.Combine(gameDir, "OptiScaler-compat-backup"), "active.json");
                if (File.Exists(journalPath))
                {
                    var journalText = File.ReadAllText(journalPath);
                    if (System.Text.RegularExpressions.Regex.IsMatch(journalText, @"""state""\s*:\s*""(pending|applied)"""))
                    {
                        report.Active = true;
                        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(journalText, @"""name""\s*:\s*""([^""]+)"""))
                            report.RestoreFiles.Add(match.Groups[1].Value);
                    }
                }
            }
            catch { }
            return report;
        }

        // OptiPatcher 安装状态：文件在不在 + ini 的 LoadAsiPlugins 处于哪种模式。
        static string DetectOptiPatcherState()
        {
            var installed = File.Exists(System.IO.Path.Combine(_dir, "plugins", "OptiPatcher.asi"))
                || File.Exists(System.IO.Path.Combine(_dir, "OptiScaler", "plugins", "OptiPatcher.asi"));
            if (!installed) return L("OptiPatcher：未安装", "OptiPatcher: not installed");
            var mode = "auto";
            try
            {
                var ini = System.IO.Path.Combine(_dir, "OptiScaler.ini");
                if (File.Exists(ini))
                {
                    var match = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(ini),
                        @"(?im)^\s*LoadAsiPlugins\s*=\s*(true|false|auto)");
                    if (match.Success) mode = match.Groups[1].Value.ToLowerInvariant();
                }
            }
            catch { }
            if (mode == "true") return L("OptiPatcher：已安装，插件加载中", "OptiPatcher: installed, plugins loading");
            // The panel never edits this key, so say where it is instead of implying we will fix it.
            var where = L("（安装器负责写这个键；要手动改：OptiScaler.ini 的 [Plugins] LoadAsiPlugins）",
                          "(the installer owns this key; to change it by hand set [Plugins] LoadAsiPlugins in OptiScaler.ini)");
            if (mode == "false") return L("OptiPatcher：已安装，已禁用（LoadAsiPlugins=false）", "OptiPatcher: installed, disabled (LoadAsiPlugins=false)") + where;
            return L("OptiPatcher：已安装，未启用（LoadAsiPlugins=auto）", "OptiPatcher: installed, not enabled (LoadAsiPlugins=auto)") + where;
        }

        // 摘要文案与按钮可用性照抄上游 UpdateCompatibilitySummary。
        static void UpdateCompatUi(CompatReport report)
        {
            _compatReport = report;
            if (_compatSummary == null) return;
            var available = report.ScriptReady && !_panelBusy;
            // 与上游一致：摘要固定一句；面板仅在包不完整（脚本缺失）时说明原因。
            _compatSummary.Text = report.ScriptReady
                ? L("启动、插帧或 XeSS 异常时可检查配套运行库；正常使用无需修复。", "Check companion runtimes for startup, frame-generation or XeSS issues; no repair is needed when working normally.")
                : L("本目录缺少 compat-repair.ps1 / xess-compat.ps1，修复不可用（需完整拖入包）。", "compat-repair.ps1 / xess-compat.ps1 missing here; repair needs the full drag-in package.");
            // 状态行默认显示 OptiPatcher 安装状态；运行动作的消息会临时覆盖，刷新后回到这里。
            CompatNote(DetectOptiPatcherState());
            if (_compatRepairBtn != null) _compatRepairBtn.IsEnabled = available;
            if (_compatRestoreBtn != null) _compatRestoreBtn.IsEnabled = available && report.Active;
        }

        // 修复对话框：照抄上游 CreateCompatibilityDialog（非 restore 模式）。
        static void CompatRepair()
        {
            var report = _compatReport;
            if (report == null || !report.ScriptReady) return;
            var dialog = DialogTheme.Create(_window, L("兼容修复与配套库替换", "Compatibility repair & companion replacement"), 650);
            var panel = new StackPanel { Margin = new Thickness(22) };
            Action<string> text = value => panel.Children.Add(new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
            text(_dir);
            text(L("关闭游戏后，将自动把游戏目录中的配套运行库（XeSS、AMD FidelityFX 等）安全备份到 OptiScaler-compat-backup，并替换为本工具箱经过验证的最新配套组件。\n解决部分游戏中设置里无法开启 DLSS 帧生成 / FSR / XeSS，或因游戏自带 DLL 老旧冲突导致的异常。\n无改善可随时点击“恢复原文件”一键还原。", "Close the game first. Safely back up game companion runtime libraries (XeSS, AMD FidelityFX, etc.) into OptiScaler-compat-backup, and replace them with tested companion components bundled with this toolbox.\nSolves issues in some games where in-game DLSS-FG / FSR / XeSS cannot be toggled on or conflicts with outdated bundled DLLs.\nIf it does not help, you can restore original files at any time."));
            var selections = new Dictionary<string, System.Windows.Controls.CheckBox>();
            var proceed = new Button { Content = L("备份并尝试修复", "Back up and try repair"), IsEnabled = false, MinWidth = 150, Margin = new Thickness(4) };
            DialogTheme.Primary(dialog, proceed);
            if (report.Active)
            {
                text(L("请先打开“恢复游戏原文件”，恢复上次修复，或保留当前文件并结束旧修复，再尝试其他组件。", "Open Restore game files first: restore the previous repair, or keep current files and finish it before trying other components."));
            }
            else
            {
                if (report.Groups.Count > 1)
                {
                    var selectAll = new Button
                    {
                        Content = L("全选所有就绪组件", "Select all ready components"),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new Thickness(0, 0, 0, 8),
                        Padding = new Thickness(8, 4, 8, 4)
                    };
                    selectAll.Click += delegate
                    {
                        var any = false;
                        foreach (var item in selections.Values)
                        {
                            if (!item.IsEnabled) continue;
                            item.IsChecked = true;
                            any = true;
                        }
                        if (any) proceed.IsEnabled = true;
                    };
                    panel.Children.Add(selectAll);
                }
                foreach (var group in report.Groups)
                {
                    var check = new System.Windows.Controls.CheckBox
                    {
                        Content = group.Label,
                        IsEnabled = group.Ready,
                        Margin = new Thickness(0, 6, 0, 6)
                    };
                    selections[group.Id] = check;
                    RoutedEventHandler changed = delegate
                    {
                        var any = false;
                        foreach (var item in selections.Values) if (item.IsChecked == true) any = true;
                        proceed.IsEnabled = any;
                    };
                    check.Checked += changed;
                    check.Unchecked += changed;
                    panel.Children.Add(check);
                    if (!group.Ready) text(L("安装包缺少有效配套文件，请重新解压完整包。", "Valid companion files are missing from this package. Extract a complete package again."));
                    foreach (var file in group.Files)
                    {
                        var gameVersion = file.GameVersion == null ? L("无", "absent") : (file.GameVersion.Length == 0 ? L("版本未知", "unknown version") : file.GameVersion);
                        var packageVersion = file.PackageVersion == null ? L("无", "absent") : (file.PackageVersion.Length == 0 ? L("版本未知", "unknown version") : file.PackageVersion);
                        text(file.Name + L("\n游戏目录：", "\nGame folder: ") + gameVersion + L("    包内：", "    Package: ") + packageVersion
                            + (file.Same ? L("（文件相同）", " (identical)") : L("（文件不同或缺失）", " (different or absent)")));
                    }
                }
            }
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(new Button { Content = L("取消", "Cancel"), IsCancel = true, MinWidth = 90, Margin = new Thickness(4) });
            proceed.Click += delegate
            {
                var chosen = new List<string>();
                foreach (var item in selections) if (item.Value.IsChecked == true) chosen.Add(item.Key);
                dialog.Tag = chosen.ToArray();
                dialog.DialogResult = true;
            };
            buttons.Children.Add(proceed);
            panel.Children.Add(buttons);
            DialogTheme.SetContent(dialog, panel);
            if (dialog.ShowDialog() != true) return;
            var ids = string.Join(",", (string[])dialog.Tag);
            CompatNote(L("正在备份并修复配套库…", "Backing up and repairing companions…"));
            RunCompatScript("Repair", ids, delegate(bool ok, string message)
            {
                CompatNote(message);
                RefreshCompat();
            });
        }

        // 恢复对话框：照抄上游 restore 模式（含“保留当前文件并结束修复”分支）。
        static void CompatRestore()
        {
            var report = _compatReport;
            if (report == null || !report.ScriptReady || !report.Active) return;
            var dialog = DialogTheme.Create(_window, L("恢复游戏原文件", "Restore game files"), 650);
            var panel = new StackPanel { Margin = new Thickness(22) };
            Action<string> text = value => panel.Children.Add(new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
            text(_dir);
            text(L("关闭游戏后恢复上次修复前的文件，并移除修复时新增的文件。游戏更新过的文件不会被覆盖。若游戏已更新或希望保留现状，可选“保留当前文件并结束修复”：不恢复任何 DLL，保留全部备份，并允许再次修复。", "Close the game first. Restore files from before the last repair and remove files added by it. Files changed by game updates will be preserved. Alternatively, Keep current files and finish repair changes no DLLs, retains all backups and allows a new repair."));
            if (report.RestoreFiles.Count > 0) text(string.Join("\n", report.RestoreFiles.ToArray()));
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(new Button { Content = L("取消", "Cancel"), IsCancel = true, MinWidth = 90, Margin = new Thickness(4) });
            var keep = new Button { Content = L("保留当前文件并结束修复", "Keep current files and finish repair"), Margin = new Thickness(4) };
            keep.Click += delegate { dialog.Uid = "keep"; dialog.DialogResult = true; };
            buttons.Children.Add(keep);
            var restore = new Button { Content = L("恢复原文件", "Restore originals"), IsDefault = true, MinWidth = 150, Margin = new Thickness(4) };
            DialogTheme.Primary(dialog, restore);
            restore.Click += delegate { dialog.DialogResult = true; };
            buttons.Children.Add(restore);
            panel.Children.Add(buttons);
            DialogTheme.SetContent(dialog, panel);
            if (dialog.ShowDialog() != true) return;
            var keepChosen = dialog.Uid == "keep";
            CompatNote(keepChosen ? L("正在结束修复记录…", "Finishing the repair record…") : L("正在恢复原文件…", "Restoring original files…"));
            RunCompatScript(keepChosen ? "Keep" : "Restore", null, delegate(bool ok, string message)
            {
                CompatNote(message);
                RefreshCompat();
            });
        }

        // 帮助对话框：照抄上游 CreateCompatibilityHelpDialog 的 Q&A。
        static void CompatHelp()
        {
            var report = _compatReport;
            var dialog = DialogTheme.Create(_window, L("关于兼容修复与配套库", "About Compatibility Repair & Companion Libraries"), 620);
            var panel = new StackPanel { Margin = new Thickness(22) };
            var statusBox = new Border
            {
                Background = LauncherTheme.Brush("ThemeSubtle"),
                BorderBrush = LauncherTheme.Brush("ThemeBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, 16)
            };
            var statusStack = new StackPanel();
            statusStack.Children.Add(new TextBlock
            {
                Text = L("当前游戏配套文件状态", "Current Game Companion Library Status"),
                Foreground = LauncherTheme.Brush("ThemeSuccess"),
                FontWeight = FontWeights.SemiBold,
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 4)
            });
            statusStack.Children.Add(new TextBlock
            {
                Text = report != null && _compatSummary != null && _compatSummary.Text.Length > 0 ? _compatSummary.Text
                    : "选择游戏文件夹后自动检查配套运行库文件。",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12
            });
            statusBox.Child = statusStack;
            panel.Children.Add(statusBox);
            var qa = L(
                "【兼容修复常见问题 Q&A】\n\n" +
                "1. 什么时候需要使用兼容修复？\n" +
                "   • 游戏设置中的 DLSS 帧生成 / XeSS / FSR 选项灰显、无法开启或提示硬件不支持（部分游戏自带了较旧的配套 DLL）。\n" +
                "   • 开启插帧后游戏闪退、报错，或插帧倍率受限。\n" +
                "   • 游戏更新后自带的文件与 OptiScaler 补丁发生版本冲突。\n\n" +
                "2. 兼容修复做了什么？\n" +
                "   • 自动备份：将游戏目录中原有的配套 DLL（libxess.dll、amd_fidelityfx_*.dll 等）完整备份到游戏目录下的 OptiScaler-compat-backup 文件夹中。\n" +
                "   • 配套替换：将本工具箱经过实测验证的配套运行库一键部署到游戏目录，替换厂商未更新的老旧文件，使补丁与游戏运行库完美协同。\n\n" +
                "3. 如何还原或应对游戏更新？\n" +
                "   • 若修复后没有改善或出现异常，随时点击“恢复原文件”即可一键无损还原。\n" +
                "   • 游戏更新后若正常运行，可在还原窗口中选择“保留当前文件并结束修复”，安全清理旧记录。",
                "[Compatibility Repair Q&A]\n\n" +
                "1. When should you use Compatibility Repair?\n" +
                "   • In-game DLSS Frame Generation / XeSS / FSR options are greyed out, cannot be toggled on, or show hardware unsupported errors (some games bundle outdated companion DLLs).\n" +
                "   • Game crashes or throws errors when frame generation is enabled, or frame rate multipliers are limited.\n" +
                "   • Game updates introduced conflicting companion libraries.\n\n" +
                "2. What does Compatibility Repair do?\n" +
                "   • Automatic Backup: Safely backs up original companion DLLs (libxess.dll, amd_fidelityfx_*.dll, etc.) to the OptiScaler-compat-backup folder inside the game directory.\n" +
                "   • Companion Replacement: Deploys validated runtime libraries bundled with this toolbox, replacing stale vendor files so the mod and game work seamlessly together.\n\n" +
                "3. How to restore or handle game updates?\n" +
                "   • If repair does not help, click 'Restore Files' anytime for one-click lossless rollback.\n" +
                "   • After a game update, you can choose 'Keep current files and finish repair' to safely keep the latest files.");
            panel.Children.Add(new TextBlock
            {
                Text = qa,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 20)
            });
            var ok = new Button { Content = L("确定", "OK"), IsDefault = true, MinWidth = 90, Margin = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Right };
            DialogTheme.Primary(dialog, ok);
            ok.Click += delegate { dialog.DialogResult = true; };
            panel.Children.Add(ok);
            DialogTheme.SetContent(dialog, panel);
            dialog.ShowDialog();
        }

        static void RunCompatScript(string action, string groupsCsv, Action<bool, string> done)
        {
            var script = ResolveCompatRepairScript();
            if (_heroProgress != null) _heroProgress.IsIndeterminate = true;
            if (string.IsNullOrEmpty(script) || !File.Exists(script))
            {
                if (_heroProgress != null) _heroProgress.IsIndeterminate = false;
                done(false, L("目录里没有 compat-repair.ps1，无法执行。", "compat-repair.ps1 is missing; cannot run."));
                return;
            }
            var dir = _dir;
            System.Threading.Tasks.Task.Run(delegate
            {
                var output = "";
                var code = 1;
                try
                {
                    var info = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -Action " + action
                            + " -GameDir \"" + dir + "\""
                            + (string.IsNullOrEmpty(groupsCsv) ? "" : " -Group " + groupsCsv),
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = System.Text.Encoding.UTF8,
                        StandardErrorEncoding = System.Text.Encoding.UTF8
                    };
                    using (var process = Process.Start(info))
                    {
                        output = process.StandardOutput.ReadToEnd().Trim();
                        process.StandardError.ReadToEnd();
                        process.WaitForExit();
                        code = process.ExitCode;
                    }
                }
                catch (Exception ex) { output = ex.Message; }
                var message = output.StartsWith("OK:", StringComparison.Ordinal) ? output.Substring(3).Trim()
                            : output.StartsWith("ERROR:", StringComparison.Ordinal) ? output.Substring(6).Trim()
                            : output;
                var ok = code == 0;
                _window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_heroProgress != null) _heroProgress.IsIndeterminate = false;
                    done(ok, message);
                }));
            });
        }

        static void RefreshCompat()
        {
            var dir = _dir;
            System.Threading.Tasks.Task.Run(delegate
            {
                var report = CheckCompat(dir);
                _window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (!string.Equals(_dir, dir, StringComparison.OrdinalIgnoreCase)) return;
                    UpdateCompatUi(report);
                }));
            });
        }

        // ---------------------------------------------------------------- ini profiles（照搬 MainController.Profiles.cs）
        // 与启动器相同的设置目录：预设库（ini-profiles）和按游戏的选择记录（ini-profiles.json）
        // 都与启动器共享，两个程序看到同一份状态。
        static string SettingsDir()
        {
            return System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OptScalerNR", "Launcher");
        }

        static void AlignProfilePopup(System.Windows.Controls.Primitives.Popup popup)
        {
            if (popup == null) return;
            popup.CustomPopupPlacementCallback = delegate(Size popupSize, Size targetSize, Point offset) {
                var root = (FrameworkElement)_window.Content;
                var position = popup.PlacementTarget.TranslatePoint(new Point(), root);
                var y = position.Y + targetSize.Height + popupSize.Height + 4 <= root.ActualHeight ? targetSize.Height + 4 : -popupSize.Height - 4;
                return new[] { new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point(targetSize.Width - popupSize.Width, y), System.Windows.Controls.Primitives.PopupPrimaryAxis.Vertical) };
            };
        }

        static void InitAsiProfiles()
        {
            try { _asiProfiles = new IniProfiles(SettingsDir(), "dlssnr-amd.ini"); }
            catch (Exception ex) { IniFailure(ex); }
            _asiProfileCombo = (ComboBox)_window.FindName("AsiProfileCombo");
            if (_asiProfileCombo != null)
            {
                _asiProfileCombo.SelectionChanged += delegate {
                    if (_asiUpdating) return;
                    var game = CaptureIniGame();
                    var item = _asiProfileCombo.SelectedItem as ComboBoxItem;
                    if (item == null || !CanUseAsiProfileGame(game)) return;
                    try {
                        _asiProfiles.SetSelection(game.Key, (string)item.Tag);
                        _asiSelectedProfile = (string)item.Tag;
                        SetIniStatus("pending", "");
                    } catch (Exception ex) { IniFailure(ex); }
                    RefreshAsiProfiles();
                };
            }
            var popup = (System.Windows.Controls.Primitives.Popup)_window.FindName("AsiProfileMorePopup");
            AlignProfilePopup(popup);
            var asiMoreBtn = (Button)_window.FindName("AsiProfileMoreButton");
            if (asiMoreBtn != null && popup != null) asiMoreBtn.Click += delegate { popup.IsOpen = !popup.IsOpen; };
            var asiOverflow = (StackPanel)_window.FindName("AsiProfileOverflowActions");
            if (asiOverflow != null && popup != null) asiOverflow.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(delegate { popup.IsOpen = false; }));
            var asiApplyBtn = (Button)_window.FindName("AsiProfileApplyButton");
            if (asiApplyBtn != null) asiApplyBtn.Click += delegate { AsiProfileAction("apply"); };
            var asiSaveBtn = (Button)_window.FindName("AsiProfileSaveButton");
            if (asiSaveBtn != null) asiSaveBtn.Click += delegate { AsiProfileAction("save"); };
            _iniAsiImportButton = (Button)_window.FindName("IniAsiImportButton");
            if (_iniAsiImportButton != null) _iniAsiImportButton.Click += delegate { AsiProfileAction("import"); };
            _iniAsiExportButton = (Button)_window.FindName("IniAsiExportButton");
            if (_iniAsiExportButton != null) _iniAsiExportButton.Click += delegate { AsiProfileAction("export"); };
            var asiRenameBtn = (Button)_window.FindName("AsiProfileRenameButton");
            if (asiRenameBtn != null) asiRenameBtn.Click += delegate { AsiProfileAction("rename"); };
            var asiDelBtn = (Button)_window.FindName("AsiProfileDeleteButton");
            if (asiDelBtn != null) asiDelBtn.Click += delegate { AsiProfileAction("delete"); };
            var asiQuickSaveBtn = (Button)_window.FindName("AsiProfileQuickSaveButton");
            if (asiQuickSaveBtn != null) asiQuickSaveBtn.Click += delegate { AsiProfileAction("quick-save"); };
            var asiFolderBtn = (Button)_window.FindName("AsiProfileFolderButton");
            if (asiFolderBtn != null) asiFolderBtn.Click += delegate { AsiProfileAction("folder"); };
        }

        static bool CanUseAsiProfileGame(IniGameIdentity game)
        {
            if (IniBusy()) { SetIniStatus("busy", ""); return false; }
            if (_asiProfiles == null) { SetIniStatus("metadata", ""); return false; }
            var current = CaptureIniGame();
            if (game == null || current == null) { SetIniStatus("game", ""); return false; }
            if (game.Generation != current.Generation || game.Key != current.Key || !SamePath(game.Directory, current.Directory))
            { SetIniStatus("changed", ""); return false; }
            return true;
        }

        static string ActiveAsiProfilePath(IniGameIdentity game)
        {
            if (game == null) return null;
            var local = Path.Combine(game.Directory, "dlssnr-amd.ini");
            if (File.Exists(local)) return local;
            var exe = GameExe();
            return exe != null ? DlssnrLocalData.ResolveActiveDlssnrIni(game.Directory, exe.FullName) : local;
        }

        static void RefreshAsiProfiles()
        {
            if (_asiProfileCombo == null) return;
            var game = CaptureIniGame();
            var available = _asiProfiles != null && !IniBusy();
            var path = ActiveAsiProfilePath(game);
            var hasIni = available && path != null && File.Exists(path);
            _asiUpdating = true;
            try {
                _asiProfileCombo.Items.Clear();
                var current = new ComboBoxItem { Content = L("当前游戏 dlssnr-amd.ini", "Current game dlssnr-amd.ini"), Tag = "" };
                _asiProfileCombo.Items.Add(current);
                _asiProfileCombo.SelectedItem = current;
                foreach (var name in _asiProfiles == null ? new string[0] : _asiProfiles.List()) {
                    var item = new ComboBoxItem { Content = name, Tag = name };
                    _asiProfileCombo.Items.Add(item);
                    if (name == _asiSelectedProfile) _asiProfileCombo.SelectedItem = item;
                }
            } catch (Exception ex) { IniFailure(ex); }
            finally { _asiUpdating = false; }
            _asiProfileCombo.IsEnabled = hasIni;
            foreach (var name in new[] { "AsiProfileApplyButton", "AsiProfileSaveButton", "AsiProfileQuickSaveButton", "IniAsiImportButton", "IniAsiExportButton" })
            {
                var btn = (Button)_window.FindName(name);
                if (btn != null) btn.IsEnabled = hasIni;
            }
            foreach (var name in new[] { "AsiProfileRenameButton", "AsiProfileDeleteButton" })
            {
                var btn = (Button)_window.FindName(name);
                if (btn != null) btn.IsEnabled = hasIni && !string.IsNullOrEmpty(_asiSelectedProfile);
            }
            var folder = (Button)_window.FindName("AsiProfileFolderButton");
            if (folder != null) folder.IsEnabled = available;
        }

        static void AsiProfileAction(string operation)
        {
            var game = CaptureIniGame();
            if (!CanUseAsiProfileGame(game)) return;
            var source = _asiSelectedProfile;
            string value = "";
            if (operation == "save" || operation == "rename") {
                value = PromptIniName(operation == "save" ? L("保存 dlssnr-amd.ini 配置", "Save dlssnr-amd.ini profile") : L("重命名配置", "Rename profile"),
                    operation == "save" ? game.Name + L(" 保存配置", " profile") : source);
                if (value == null) return;
            } else if (operation == "import") {
                var picker = new Microsoft.Win32.OpenFileDialog { Title = L("导入 dlssnr-amd.ini 配置", "Import dlssnr-amd.ini profile"), Filter = "INI (*.ini)|*.ini", CheckFileExists = true, RestoreDirectory = true };
                if (picker.ShowDialog(_window) != true) return;
                source = picker.FileName;
                value = Path.GetFileNameWithoutExtension(source);
            } else if (operation == "export") {
                var picker = new Microsoft.Win32.SaveFileDialog { FileName = "dlssnr-amd.ini", Filter = "INI (*.ini)|*.ini", OverwritePrompt = true, RestoreDirectory = true };
                if (picker.ShowDialog(_window) != true) return;
                value = picker.FileName;
            } else if (operation == "delete" && DialogTheme.Show(_window,
                L("删除共享配置？游戏 INI 不会改变。", "Delete this shared profile? The game INI will not change."), L("删除配置", "Delete profile"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            RunAsiProfileAction(game, operation, value, source);
        }

        static bool RunAsiProfileAction(IniGameIdentity game, string operation, string value, string source)
        {
            if (!CanUseAsiProfileGame(game)) return false;
            bool locked = false, busy = false;
            try {
                if (operation == "folder") {
                    Directory.CreateDirectory(_asiProfiles.RootDirectory);
                    Process.Start(new ProcessStartInfo { FileName = _asiProfiles.RootDirectory, UseShellExecute = true });
                    return true;
                }
                var target = ActiveAsiProfilePath(game);
                if (target == null || !File.Exists(target)) { SetIniStatus("noasi", ""); return false; }
                var status = "";
                switch (operation) {
                    case "save": case "quick-save":
                        _asiSelectedProfile = _asiProfiles.Save(target, operation == "save" ? value : game.Name + L(" 保存配置", " profile"));
                        status = "saved"; break;
                    case "import": _asiSelectedProfile = _asiProfiles.Import(source, value); status = "imported"; break;
                    case "rename": _asiProfiles.Rename(source, value); _asiSelectedProfile = _asiProfiles.GetSelection(game.Key); status = "renamed"; break;
                    case "delete": _asiProfiles.Delete(source); _asiSelectedProfile = ""; status = "deleted"; break;
                    case "export":
                        if (string.IsNullOrEmpty(source)) File.WriteAllBytes(value, File.ReadAllBytes(target));
                        else _asiProfiles.Export(source, value);
                        SetIniStatus("asi-exported", Path.GetFileName(value)); return true;
                    case "apply":
                        locked = TryLockTarget(game.Directory);
                        if (!locked) { SetIniStatus("locked", ""); return false; }
                        SetBusy(true); busy = true; RefreshProfileActions();
                        var backup = _asiProfiles.Apply(Path.GetDirectoryName(target), source);
                        SetIniStatus("asi-imported", Path.GetFileName(backup)); return true;
                    default: return false;
                }
                _asiProfiles.SetSelection(game.Key, _asiSelectedProfile);
                SetIniStatus(status, _asiSelectedProfile);
                return true;
            } catch (Exception ex) {
                var error = ex as IniProfileException;
                if (error != null && error.Code == "invalid") SetIniStatus("invalidasi", "");
                else IniFailure(ex);
                return false;
            } finally {
                if (locked) ReleaseLock();
                if (busy) { SetBusy(false); RefreshProfileActions(); }
                RefreshAsiProfiles();
            }
        }

        static void InitProfiles()
        {
            if (_iniInitialized) return;
            _iniInitialized = true;
            _iniProfileCombo = _window.FindName("IniProfileCombo") as ComboBox;
            _iniSearchBox = _window.FindName("IniSearchBox") as TextBox;
            _iniProfileStatus = _window.FindName("IniProfileStatus") as TextBlock;
            _iniSaveButton = _window.FindName("IniSaveButton") as Button;
            _iniQuickSaveButton = _window.FindName("IniQuickSaveButton") as Button;
            _iniImportButton = _window.FindName("IniImportButton") as Button;
            _iniExportButton = _window.FindName("IniExportButton") as Button;
            _iniRenameButton = _window.FindName("IniRenameButton") as Button;
            _iniDeleteButton = _window.FindName("IniDeleteButton") as Button;
            _iniApplyButton = _window.FindName("IniApplyButton") as Button;
            _iniFolderButton = _window.FindName("IniFolderButton") as Button;
            var optiMore = (System.Windows.Controls.Primitives.Popup)_window.FindName("ProfileMorePopup");
            AlignProfilePopup(optiMore);
            var optiMoreBtn = (Button)_window.FindName("ProfileMoreButton");
            if (optiMoreBtn != null && optiMore != null) optiMoreBtn.Click += delegate { optiMore.IsOpen = !optiMore.IsOpen; };
            var optiOverflow = (StackPanel)_window.FindName("ProfileOverflowActions");
            if (optiOverflow != null && optiMore != null) optiOverflow.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(delegate { optiMore.IsOpen = false; }));
            InitShareCode();
            try { _iniProfiles = new IniProfiles(SettingsDir()); }
            catch (Exception ex) { IniFailure(ex); }
            InitAsiProfiles();
            if (_iniProfileCombo != null) _iniProfileCombo.SelectionChanged += delegate { IniSelectionChanged(); };
            if (_iniSearchBox != null) _iniSearchBox.TextChanged += delegate { if (!_iniUpdating) PopulateIniProfiles(); };
            if (_iniSaveButton != null) _iniSaveButton.Click += delegate { PromptSaveIniProfile(); };
            if (_iniQuickSaveButton != null) _iniQuickSaveButton.Click += delegate {
                var game = CaptureIniGame();
                if (!CanUseIniGame(game)) return;
                SaveIniProfileCore(game, game.Name + L(" 保存配置", " profile"));
            };
            if (_iniImportButton != null) _iniImportButton.Click += delegate { PromptImportIniProfile(); };
            if (_iniExportButton != null) _iniExportButton.Click += delegate { PromptExportIniProfile(); };
            if (_iniRenameButton != null) _iniRenameButton.Click += delegate { PromptRenameIniProfile(); };
            if (_iniDeleteButton != null) _iniDeleteButton.Click += delegate { PromptDeleteIniProfile(); };
            if (_iniApplyButton != null) _iniApplyButton.Click += delegate { ApplyIniProfile(); };
            if (_iniFolderButton != null) _iniFolderButton.Click += delegate {
                if (IniBusy() || _iniProfiles == null) return;
                try {
                    Directory.CreateDirectory(_iniProfiles.RootDirectory);
                    Process.Start(new ProcessStartInfo { FileName = _iniProfiles.RootDirectory, UseShellExecute = true });
                } catch (Exception ex) { IniFailure(ex); }
            };
            RefreshProfilesLanguage();
            SelectGameProfiles();
        }

        static void RefreshProfilesLanguage()
        {
            SetLabelText("IniHeading", L("画面风格与配置", "Look & config"));
            SetLabelText("OptiScalerConfigHeading", L("OptiScaler 配置", "OptiScaler config"));
            SetLabelText("AsiProfilesHeading", L("dlssnr-amd 配置", "dlssnr-amd config"));
            SetLabelText("AsiProfileApplyButton", L("应用", "Apply"));
            SetLabelText("AsiProfileSaveButton", L("保存", "Save"));
            SetLabelText("IniAsiImportButton", L("导入…", "Import…"));
            SetLabelText("IniAsiExportButton", L("导出…", "Export…"));
            SetLabelText("AsiProfileRenameButton", L("重命名…", "Rename…"));
            SetLabelText("AsiProfileDeleteButton", L("删除", "Delete"));
            SetLabelText("AsiProfileQuickSaveButton", L("快速保存", "Quick save"));
            SetLabelText("AsiProfileFolderButton", L("配置文件夹", "Profiles folder"));
            var asiMore = (Button)_window.FindName("AsiProfileMoreButton");
            if (asiMore != null) asiMore.ToolTip = L("更多 dlssnr-amd.ini 配置操作", "More dlssnr-amd.ini profile actions");
            var optiMore = (Button)_window.FindName("ProfileMoreButton");
            if (optiMore != null) optiMore.ToolTip = L("更多 OptiScaler.ini 配置操作", "More OptiScaler.ini profile actions");
            SetLabelText("IniSelectHint", "");
            if (_iniSaveButton != null) _iniSaveButton.Content = L("保存", "Save");
            if (_iniQuickSaveButton != null) _iniQuickSaveButton.Content = L("快速保存", "Quick save");
            if (_iniImportButton != null) _iniImportButton.Content = L("导入…", "Import…");
            if (_iniExportButton != null) _iniExportButton.Content = L("导出…", "Export…");
            if (_iniRenameButton != null) _iniRenameButton.Content = L("重命名…", "Rename…");
            if (_iniDeleteButton != null) _iniDeleteButton.Content = L("删除", "Delete");
            if (_iniApplyButton != null) _iniApplyButton.Content = L("应用", "Apply");
            if (_iniFolderButton != null) _iniFolderButton.Content = L("配置文件夹", "Profiles folder");
            if (_iniSearchBox != null) _iniSearchBox.ToolTip = L("搜索共享配置", "Search shared profiles");
            RefreshShareCodeLanguage();
            RefreshAsiProfiles();
            PopulateIniProfiles();
            RenderIniStatus();
            RefreshProfileActions();
        }

        static void RefreshShareCodeLanguage()
        {
            var title = _window.FindName("StyleShareTitle") as TextBlock;
            var sub = _window.FindName("StyleShareSub") as TextBlock;
            if (title != null) title.Text = L("画面风格分享", "Visual style sharing");
            if (sub != null)
                sub.Text = L("把你调好的画面风格变成一段分享码发给朋友，或粘贴别人的码换上同款画面",
                             "Turn your tuned look into a share code, or paste someone else's to wear it");
            if (_styleOutButton != null)
            {
                _styleOutButton.Content = L("晒出我的画面", "Share My Look");
                _styleOutButton.ToolTip = L("生成你当前画面风格的分享码（默认打开发出）", "Generate a share code for your current look (opens export)");
            }
            if (_styleInButton != null)
            {
                _styleInButton.Content = L("换上同款画面", "Use a Shared Look");
                _styleInButton.ToolTip = L("粘贴别人的分享码，换上同款画面（默认打开导入）", "Paste a share code and wear that look (opens import)");
            }
        }

        static void SetLabelText(string name, string text)
        {
            var obj = _window.FindName(name);
            var block = obj as TextBlock;
            if (block != null) { block.Text = text; return; }
            var btn = obj as Button;
            if (btn != null) btn.Content = text;
        }

        // Called synchronously immediately after the panel's game directory is changed (incl. drag-drop).
        static void SelectGameProfiles()
        {
            _iniSelectionGeneration++;
            _iniUpdating = true;
            try
            {
                _iniSelectedProfile = "";
                _iniProfileNames = new string[0];
                _iniStatus = "";
                _iniStatusDetail = "";
                if (_iniProfileCombo != null) { _iniProfileCombo.SelectedIndex = -1; _iniProfileCombo.Items.Clear(); }
                if (_iniSearchBox != null) _iniSearchBox.Text = "";
                if (_iniProfiles != null)
                {
                    _iniProfileNames = _iniProfiles.List();
                    var game = CaptureIniGame();
                    if (game != null)
                    {
                        var saved = _iniProfiles.GetSelection(game.Key);
                        _iniSelectedProfile = FindIniName(saved);
                    }
                }
            }
            catch (Exception ex) { IniFailure(ex); }
            finally { _iniUpdating = false; }
            PopulateIniProfiles();
            RenderIniStatus();
            RefreshProfileActions();
        }

        static void RefreshProfileActions()
        {
            if (!_iniInitialized) return;
            var available = _iniProfiles != null && !IniBusy();
            var game = CaptureIniGame();
            var hasGame = available && game != null;
            var hasIni = hasGame && File.Exists(Path.Combine(game.Directory, "OptiScaler.ini"));
            RefreshShareCode(ShareCodeAvailable() && !IniBusy());
            var selected = hasGame && !string.IsNullOrEmpty(_iniSelectedProfile);
            if (_iniProfileCombo != null) _iniProfileCombo.IsEnabled = hasGame;
            if (_iniSearchBox != null) _iniSearchBox.IsEnabled = available;
            if (_iniSaveButton != null) _iniSaveButton.IsEnabled = hasIni;
            if (_iniQuickSaveButton != null) _iniQuickSaveButton.IsEnabled = hasIni;
            if (_iniImportButton != null) _iniImportButton.IsEnabled = hasGame;
            if (_iniExportButton != null) _iniExportButton.IsEnabled = hasGame && HasIniExportSource(game, _iniSelectedProfile);
            if (_iniRenameButton != null) _iniRenameButton.IsEnabled = selected;
            if (_iniDeleteButton != null) _iniDeleteButton.IsEnabled = selected;
            if (_iniApplyButton != null) _iniApplyButton.IsEnabled = hasIni;
            if (_iniFolderButton != null) _iniFolderButton.IsEnabled = available;
        }

        static bool IniBusy() { return _panelBusy; }

        static IniGameIdentity CaptureIniGame()
        {
            if (string.IsNullOrEmpty(_dir)) return null;
            try
            {
                var directory = Path.GetFullPath(_dir);
                var exe = GameExe();
                return new IniGameIdentity {
                    Key = "path:" + directory.ToLowerInvariant(),
                    Directory = directory,
                    Name = exe != null ? System.IO.Path.GetFileNameWithoutExtension(exe.Name)
                                       : System.IO.Path.GetFileName(directory.TrimEnd('\\', '/')),
                    Generation = _iniSelectionGeneration };
            }
            catch { return null; }
        }
        static bool CanUseIniGame(IniGameIdentity captured)
        {
            if (IniBusy()) { SetIniStatus("busy", ""); return false; }
            var current = CaptureIniGame();
            if (_iniProfiles == null) { SetIniStatus("metadata", ""); return false; }
            if (captured == null || current == null) { SetIniStatus("game", ""); return false; }
            if (captured.Generation != current.Generation || !string.Equals(captured.Key, current.Key, StringComparison.OrdinalIgnoreCase) || !SamePath(captured.Directory, current.Directory))
            { SetIniStatus("changed", ""); return false; }
            return true;
        }
        static bool SamePath(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        static string FindIniName(string name)
        {
            foreach (var item in _iniProfileNames) if (string.Equals(item, name, StringComparison.OrdinalIgnoreCase)) return item;
            return "";
        }
        static void PopulateIniProfiles()
        {
            if (_iniProfileCombo == null) return;
            _iniUpdating = true;
            try
            {
                var query = _iniSearchBox == null ? "" : _iniSearchBox.Text.Trim();
                _iniProfileCombo.Items.Clear();
                var current = new ComboBoxItem { Content = L("当前游戏 INI", "Current game INI"), Tag = "" };
                _iniProfileCombo.Items.Add(current);
                ComboBoxItem chosen = string.IsNullOrEmpty(_iniSelectedProfile) ? current : null;
                foreach (var name in _iniProfileNames)
                {
                    var isSelected = string.Equals(name, _iniSelectedProfile, StringComparison.OrdinalIgnoreCase);
                    // Keep the active selection visible while filtering; Apply must never have a hidden target.
                    if (!isSelected && query.Length > 0 && name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var item = new ComboBoxItem { Content = name, Tag = name };
                    _iniProfileCombo.Items.Add(item);
                    if (isSelected) chosen = item;
                }
                _iniProfileCombo.SelectedItem = chosen ?? current;
            }
            finally { _iniUpdating = false; }
        }
        static void IniSelectionChanged()
        {
            if (_iniUpdating || _iniProfileCombo == null) return;
            var game = CaptureIniGame();
            var selected = _iniProfileCombo.SelectedItem as ComboBoxItem;
            if (selected == null) return;
            if (!CanUseIniGame(game)) { PopulateIniProfiles(); return; }
            try
            {
                var name = selected.Tag as string ?? "";
                _iniProfiles.SetSelection(game.Key, name);
                _iniSelectedProfile = name;
                SetIniStatus("pending", "");
            }
            catch (Exception ex) { PopulateIniProfiles(); IniFailure(ex); }
            RefreshProfileActions();
        }

        static string PromptIniName(string title, string initial)
        {
            var dialog = DialogTheme.Create(_window, title, 450);
            var panel = new StackPanel { Margin = new Thickness(22) };
            panel.Children.Add(new TextBlock { Text = L("配置名称", "Profile name"), Margin = new Thickness(0, 0, 0, 8) });
            var name = new TextBox { Text = initial, MaxLength = 80 };
            panel.Children.Add(name);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var cancel = new Button { Content = L("取消", "Cancel"), IsCancel = true, MinWidth = 85, Margin = new Thickness(4) };
            var accept = new Button { Content = L("确定", "OK"), IsDefault = true, MinWidth = 85, Margin = new Thickness(4) };
            accept.Click += delegate { if (!string.IsNullOrWhiteSpace(name.Text)) dialog.DialogResult = true; };
            DialogTheme.Primary(dialog, accept);
            buttons.Children.Add(cancel); buttons.Children.Add(accept); panel.Children.Add(buttons);
            DialogTheme.SetContent(dialog, panel);
            dialog.Loaded += delegate { name.Focus(); name.SelectAll(); };
            return dialog.ShowDialog() == true ? name.Text : null;
        }
        static void PromptSaveIniProfile()
        {
            var game = CaptureIniGame();
            if (!CanUseIniGame(game)) return;
            var name = PromptIniName(L("保存共享配置", "Save shared profile"), game.Name + L(" 保存配置", " profile"));
            if (name != null) SaveIniProfileCore(game, name);
        }
        static void PromptImportIniProfile()
        {
            var game = CaptureIniGame();
            if (!CanUseIniGame(game)) return;
            var picker = new Microsoft.Win32.OpenFileDialog { Title = L("导入 OptiScaler.ini 配置", "Import OptiScaler.ini profile"), Filter = "INI (*.ini)|*.ini", CheckFileExists = true, RestoreDirectory = true };
            if (picker.ShowDialog(_window) != true || !CanUseIniGame(game)) return;
            var source = picker.FileName;
            var name = PromptIniName(L("导入共享配置", "Import shared profile"), System.IO.Path.GetFileNameWithoutExtension(source));
            if (name != null) ImportIniProfileCore(game, source, name);
        }
        static bool HasIniExportSource(IniGameIdentity game, string name)
        {
            return game != null && _iniProfiles != null && File.Exists(string.IsNullOrEmpty(name)
                ? Path.Combine(game.Directory, "OptiScaler.ini")
                : Path.Combine(_iniProfiles.RootDirectory, name + ".ini"));
        }
        static Microsoft.Win32.SaveFileDialog CreateIniExportPicker()
        {
            return new Microsoft.Win32.SaveFileDialog { Title = L("导出 OptiScaler.ini 配置", "Export OptiScaler.ini profile"), FileName = "OptiScaler.ini",
                Filter = "INI (*.ini)|*.ini", OverwritePrompt = true, RestoreDirectory = true };
        }
        static void PromptExportIniProfile()
        {
            var game = CaptureIniGame();
            var name = _iniSelectedProfile;
            if (!CanUseIniGame(game) || !HasIniExportSource(game, name)) return;
            var picker = CreateIniExportPicker();
            if (picker.ShowDialog(_window) == true) ExportIniProfileCore(game, name, picker.FileName);
        }
        static bool ExportIniProfileCore(IniGameIdentity game, string name, string destination)
        {
            if (!CanUseIniGame(game)) return false;
            if (!HasIniExportSource(game, name)) { SetIniStatus(string.IsNullOrEmpty(name) ? "noini" : "missing", ""); return false; }
            try {
                if (string.IsNullOrEmpty(name)) File.WriteAllBytes(destination, File.ReadAllBytes(Path.Combine(game.Directory, "OptiScaler.ini")));
                else _iniProfiles.Export(name, destination);
                SetIniStatus("exported", Path.GetFileName(destination));
                return true;
            } catch (Exception ex) { IniFailure(ex); return false; }
        }
        static void PromptRenameIniProfile()
        {
            var game = CaptureIniGame();
            var oldName = _iniSelectedProfile;
            if (!CanUseIniGame(game) || string.IsNullOrEmpty(oldName)) return;
            var name = PromptIniName(L("重命名共享配置", "Rename shared profile"), oldName);
            if (name != null) RenameIniProfileCore(game, oldName, name);
        }
        static void PromptDeleteIniProfile()
        {
            var game = CaptureIniGame();
            var name = _iniSelectedProfile;
            if (!CanUseIniGame(game) || string.IsNullOrEmpty(name)) return;
            if (DialogTheme.Show(_window, L("删除共享配置“", "Delete shared profile \"") + name + L("”？所有游戏的该配置选择都会清除，游戏 INI 不会改变。", "\"? Its selection will be cleared for every game. Game INI files are not changed."),
                "删除配置", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                DeleteIniProfileCore(game, name);
        }

        static bool SaveIniProfileCore(IniGameIdentity game, string name)
        {
            if (!CanUseIniGame(game)) return false;
            try {
                var saved = _iniProfiles.Save(Path.Combine(game.Directory, "OptiScaler.ini"), name);
                _iniProfiles.SetSelection(game.Key, saved);
                ReloadIniProfiles(saved);
                SetIniStatus("saved", saved);
                return true;
            } catch (Exception ex) { IniFailure(ex); return false; }
        }
        static bool ImportIniProfileCore(IniGameIdentity game, string source, string name)
        {
            if (!CanUseIniGame(game)) return false;
            try {
                var imported = _iniProfiles.Import(source, name);
                _iniProfiles.SetSelection(game.Key, imported);
                ReloadIniProfiles(imported);
                SetIniStatus("imported", imported);
                return true;
            } catch (Exception ex) { IniFailure(ex); return false; }
        }
        static bool RenameIniProfileCore(IniGameIdentity game, string oldName, string newName)
        {
            if (!CanUseIniGame(game) || string.IsNullOrEmpty(oldName)) return false;
            try {
                _iniProfiles.Rename(oldName, newName);
                ReloadIniProfiles(_iniProfiles.GetSelection(game.Key));
                SetIniStatus("renamed", IniProfiles.CleanName(newName));
                return true;
            } catch (Exception ex) { IniFailure(ex); return false; }
        }
        static bool DeleteIniProfileCore(IniGameIdentity game, string name)
        {
            if (!CanUseIniGame(game) || string.IsNullOrEmpty(name)) return false;
            try {
                _iniProfiles.Delete(name);
                ReloadIniProfiles(_iniProfiles.GetSelection(game.Key));
                SetIniStatus("deleted", name);
                return true;
            } catch (Exception ex) { IniFailure(ex); return false; }
        }
        static bool ApplyIniProfile()
        {
            var game = CaptureIniGame();
            var name = _iniSelectedProfile;
            if (!CanUseIniGame(game)) return false;
            var locked = false;
            var busy = false;
            try
            {
                if (!Directory.Exists(game.Directory)) throw new IniProfileException("game");
                locked = TryLockTarget(game.Directory);
                if (!locked) { SetIniStatus("locked", ""); return false; }
                SetBusy(true);
                busy = true;
                RefreshProfileActions();
                var backup = _iniProfiles.Apply(game.Directory, name);
                SetIniStatus("applied", Path.GetFileName(backup));
                return true;
            }
            catch (Exception ex) { IniFailure(ex); return false; }
            finally
            {
                if (locked) ReleaseLock();
                if (busy) SetBusy(false);
                RefreshProfileActions();
            }
        }
        static void ReloadIniProfiles(string selected)
        {
            _iniProfileNames = _iniProfiles.List();
            _iniSelectedProfile = FindIniName(selected);
            PopulateIniProfiles();
            RefreshProfileActions();
        }
        static void IniFailure(Exception error)
        {
            var specific = error as IniProfileException;
            SetIniStatus(specific == null ? "io" : specific.Code, "");
        }
        static void SetIniStatus(string status, string detail)
        {
            _iniStatus = status;
            _iniStatusDetail = detail ?? "";
            RenderIniStatus();
        }
        // 面板自己的提示（注入切换、OptiPatcher 安装、日志）也走这条状态行。
        static void PanelStatus(string text) { SetIniStatus("panel", text); }
        static void RenderIniStatus()
        {
            if (_iniProfileStatus == null) return;
            string text;
            switch (_iniStatus)
            {
                case "busy": text = L("操作正在进行，请稍候。", "An operation is in progress. Please wait."); break;
                case "locked": text = L("游戏文件夹已被另一个启动器锁定。", "The game folder is locked by another launcher."); break;
                case "changed": text = L("游戏选择已改变，操作已取消。", "Game selection changed; operation cancelled."); break;
                case "game": text = L("请先选择游戏文件夹。", "Select a game folder first."); break;
                case "metadata": text = L("无法读取配置记录，请检查配置记录文件。", "Cannot read profile records. Check the profile metadata file."); break;
                case "noini": text = L("游戏没有 OptiScaler.ini，请先安装。", "No game OptiScaler.ini. Install first."); break;
                case "noasi": text = L("游戏没有 dlssnr-amd.ini，请先安装 ASI 组件。", "No game dlssnr-amd.ini. Install the ASI component first."); break;
                case "asi-exported": text = L("已完整导出 dlssnr-amd.ini：", "Exported complete dlssnr-amd.ini: ") + _iniStatusDetail; break;
                case "asi-imported": text = L("已完整导入 dlssnr-amd.ini，重启 NR 后生效。原文件备份：", "Imported complete dlssnr-amd.ini; restart NR. Original backup: ") + _iniStatusDetail; break;
                case "invalid": text = L("不是有效的 OptiScaler.ini。", "Not a valid OptiScaler.ini."); break;
                case "invalidasi": text = L("不是有效的 dlssnr-amd.ini。", "Not a valid dlssnr-amd.ini."); break;
                case "extension": text = L("只能导入 .ini 文件。", "Only .ini files can be imported."); break;
                case "source": text = L("导入文件不存在。", "The import file does not exist."); break;
                case "missing": text = L("配置已不存在，请重新选择游戏以刷新列表。", "Profile no longer exists. Reselect the game to refresh."); break;
                case "name": text = L("请输入有效的配置名称。", "Enter a valid profile name."); break;
                case "exists": text = L("已有同名配置，请使用其他名称。", "That profile name already exists. Choose another name."); break;
                case "pending": text = L("已保存选择；点击“应用”后修改游戏 INI。", "Selection saved; click Apply to change the game INI."); break;
                case "saved": text = L("已保存共享配置：", "Shared profile saved: ") + _iniStatusDetail; break;
                case "exported": text = L("已导出 OptiScaler.ini：", "Exported OptiScaler.ini: ") + _iniStatusDetail; break;
                case "imported": text = L("已导入：", "Imported: ") + _iniStatusDetail + L("。点击“应用”切换。", ". Click Apply to switch."); break;
                case "renamed": text = L("已重命名：", "Renamed: ") + _iniStatusDetail; break;
                case "deleted": text = L("已删除共享配置：", "Shared profile deleted: ") + _iniStatusDetail; break;
                case "applied": text = L("已应用，请重启游戏。原 INI 备份：", "Applied; restart the game. Original INI backup: ") + _iniStatusDetail; break;
                case "share-imported": text = L("已换上同款画面，重启游戏后生效", "New look applied; restart the game."); break;
                case "share-error": text = _iniStatusDetail; break;
                case "panel": text = _iniStatusDetail; break;
                case "io": text = L("配置操作失败，请检查文件权限与可用空间。", "Profile operation failed. Check file permissions and free space."); break;
                default: text = _iniProfiles == null ? L("配置库不可用。", "Profile library unavailable.")
                    : CaptureIniGame() == null ? L("选择游戏以使用共享配置。", "Select a game to use shared profiles.")
                    : _iniProfileNames.Length == 0 && (_asiProfileCombo == null || _asiProfileCombo.Items.Count <= 1) ? L("暂无共享配置", "No shared profiles") : ""; break;
            }
            _iniProfileStatus.Text = text;
            _iniProfileStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        // ---------------------------------------------------------------- target lock（照搬 MainWindow.TryLockTarget）
        // 与启动器同名的全局互斥：面板和启动器写同一个游戏目录时互斥。
        static bool TryLockTarget(string dir)
        {
            ReleaseLock();
            var hash = Convert.ToBase64String(System.Security.Cryptography.SHA256.Create()
                .ComputeHash(System.Text.Encoding.UTF8.GetBytes((dir ?? "").ToLowerInvariant())))
                .Replace('+', '-').Replace('/', '_').TrimEnd('=');
            var name = @"Global\OptScalerNR.Launcher." + hash;
            bool created;
            _targetMutex = new System.Threading.Mutex(true, name, out created);
            if (created) return true;
            _targetMutex.Dispose();
            _targetMutex = null;
            return false;
        }

        static void ReleaseLock()
        {
            if (_targetMutex != null) {
                try { _targetMutex.ReleaseMutex(); } catch { }
                _targetMutex.Dispose();
                _targetMutex = null;
            }
        }

        static void SetBusy(bool busy)
        {
            _panelBusy = busy;
            RefreshProfileActions();
        }

        // ---------------------------------------------------------------- share codes（照搬 MainController.ShareCode.cs）
        static System.Windows.Controls.Button _styleOutButton;
        static System.Windows.Controls.Button _styleInButton;

        static void InitShareCode()
        {
            _styleOutButton = _window.FindName("StyleOutButton") as System.Windows.Controls.Button;
            if (_styleOutButton != null) _styleOutButton.Click += delegate { ShowShareCode(false); };
            _styleInButton = _window.FindName("StyleInButton") as System.Windows.Controls.Button;
            if (_styleInButton != null) _styleInButton.Click += delegate { ShowShareCode(true); };
        }

        static bool ShareCodeAvailable()
        {
            var game = CaptureIniGame();
            return game != null && File.Exists(ShareIniPath(game.Directory));
        }

        static void RefreshShareCode(bool enabled)
        {
            RefreshShareCodeLanguage();
            if (_styleOutButton != null) _styleOutButton.IsEnabled = enabled;
            if (_styleInButton != null) _styleInButton.IsEnabled = enabled;
        }

        // MZ code inside arbitrary pasted text (share text with a pitch line, chat quotes, anything).
        // The pattern lives with the codec: this used to be a local copy frozen at MZ[1-3], which
        // can never find an MZ4 code - and MochizukiShareCode.Decode only accepts MZ4.
        static string ExtractCode(string text) { return MochizukiShareCode.ExtractCode(text); }

        static string ShareError(Exception error)
        {
            var code = error as MochizukiShareCode.CodeException;
            if (code == null) return L("操作没成功，再试一次或检查文件权限。", "The operation failed. Try again or check file permissions.");
            switch (code.Reason) {
                case "old": return L("旧版风格码不适用于 ASI 版本，请在当前版本重新导出。",
                                     "Old style codes do not apply to the ASI version. Export again with this version.");
                case "prefix": return L("没认出画面分享码。确认复制了完整的分享内容（里面会有一段 MZ5 开头的字符）。",
                                        "No share code found. Make sure you copied the full share text (including the MZ5 part).");
                case "crc": return L("内容好像没复制全，少了一截。把整段分享内容重新复制一遍试试？", "Looks like part of the text was cut off. Try copying the whole thing again.");
                case "index": return L("这段分享码来自更新的版本，更新启动器后再试。", "This share code needs a newer launcher. Update first.");
                case "range": return L("这段分享码的内容有问题，可能没复制全。", "The share code looks incomplete.");
                case "duplicate": return L("这段分享码的内容有问题，可能没复制全。", "The share code looks incomplete.");
                case "encoding": return L("游戏设置文件不是常见的编码，无法读取。", "The game INI uses an unsupported encoding.");
                case "value": return L("这段分享码的内容有问题，可能没复制全。", "The share code looks incomplete.");
                case "unknown": return L("这段分享码包含当前安装包不支持的字段，请更新启动器。",
                                         "This share code uses settings this launcher does not support. Update the launcher.");
                case "layer": return L("分享码里的图层编号无效。", "The share code has an invalid layer number.");
                case "version": return L("分享码版本不受支持，请更新启动器。", "The share code version is not supported. Update the launcher.");
                default: return L("没认出画面分享码。确认复制了完整的分享内容。", "No share code recognized. Copy the full share text.");
            }
        }

        // The code carries ASI plugin parameters ([Network]/[RenoDX]/[Preprocess]/[wilsjo2]/
        // [HudFix]/[NRControl]/[LayerN]), so it reads and writes dlssnr-amd.ini, exactly like the
        // launcher. OptiScaler.ini has none of those sections: encoding from it produced a code with
        // zero entries and applying one rewrote a file the plugin never reads.
        static string ShareIniPath(string directory) { return Path.Combine(directory, "dlssnr-amd.ini"); }

        static void ShowShareCode(bool import)
        {
            var game = CaptureIniGame();
            if (!CanUseIniGame(game)) return;
            string path = ShareIniPath(game.Directory);
            var exeInfo = GameExe();
            string executable = exeInfo != null ? exeInfo.FullName : null;
            if (!File.Exists(path)) { SetIniStatus("noasi", ""); return; }
            try {
                var dialog = DialogTheme.Create(_window, L(L("画面风格分享", "Visual style sharing"), "Visual style sharing"), 620);
                var panel = new StackPanel { Margin = new Thickness(22) };
                var modeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
                var exportRadio = new RadioButton { Content = L("导出（发出我的画面）", "Export (share my look)"), GroupName = "ShareCodeMode", Margin = new Thickness(0, 0, 14, 0) };
                var importRadio = new RadioButton { Content = L("导入（换上别人的画面）", "Import (wear someone's look)"), GroupName = "ShareCodeMode" };
                modeRow.Children.Add(exportRadio); modeRow.Children.Add(importRadio);
                panel.Children.Add(modeRow);
                var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
                panel.Children.Add(hint);
                var input = new TextBox
                {
                    TextWrapping = TextWrapping.Wrap, Height = 130, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Background = TryFindResourceString("ThemeSurface"),
                    Foreground = TryFindResourceString("ThemeInk"),
                    BorderBrush = TryFindResourceString("ThemeBorder"),
                    Padding = new Thickness(6, 4, 6, 4)
                };
                panel.Children.Add(input);
                var includeGame = new CheckBox { Content = L("附带游戏名（朋友导入时会显示这段画面来自哪个游戏）", "Include game title (shown to whoever imports it)"), IsChecked = true, Margin = new Thickness(0, 10, 0, 0) };
                panel.Children.Add(includeGame);
                var sourceRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
                var pickIni = new Button { Content = L("从 INI 文件读取…", "Read from INI file…"), MinWidth = 110, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 3, 10, 3) };
                var sourceHint = new TextBlock { Foreground = TryFindResourceString("ThemeMuted"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 330 };
                sourceHint.Text = L("默认：当前游戏的 dlssnr-amd.ini（ASI 配置）", "Default: the current game's dlssnr-amd.ini (ASI config)");
                sourceRow.Children.Add(pickIni); sourceRow.Children.Add(sourceHint);
                panel.Children.Add(sourceRow);
                var noteHint = new TextBlock { Text = L("备注（可选，随分享码一起发过去）：", "Note (optional, travels with the code):"), Foreground = TryFindResourceString("ThemeMuted"), FontSize = 11, Margin = new Thickness(0, 8, 0, 2) };
                var noteBox = new TextBox { Height = 26, Padding = new Thickness(6, 3, 6, 3), Background = TryFindResourceString("ThemeSurface"), Foreground = TryFindResourceString("ThemeInk"), BorderBrush = TryFindResourceString("ThemeBorder") };
                var notePlaceholder = L("给这段画面起个名字，比如：夜之城 冷蓝电影感", "Name this look, e.g. cold cinematic night");
                noteBox.Text = notePlaceholder; noteBox.Foreground = TryFindResourceString("ThemeMuted");
                bool noteDirty = false;
                noteBox.GotFocus += delegate { if (!noteDirty) { noteBox.Text = ""; noteBox.Foreground = TryFindResourceString("ThemeInk"); } };
                noteBox.LostFocus += delegate { if (!noteDirty && noteBox.Text.Length == 0) { noteBox.Text = notePlaceholder; noteBox.Foreground = TryFindResourceString("ThemeMuted"); } };
                panel.Children.Add(noteHint); panel.Children.Add(noteBox);
                var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10) };
                panel.Children.Add(summary);
                byte[] exportedIni = null;
                string exportSourcePath = path;
                bool isExport = !import;
                Action renderMode = null;
                RoutedEventHandler switchMode = delegate {
                    var nowExport = exportRadio.IsChecked == true;
                    if (nowExport == isExport) return;
                    isExport = nowExport;
                    if (renderMode != null) renderMode();
                };
                exportRadio.Checked += switchMode; importRadio.Checked += switchMode;
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                var close = new Button { Content = L("关闭", "Close"), MinWidth = 75, Margin = new Thickness(6) };
                close.Click += delegate { dialog.Close(); };
                var action = new Button { MinWidth = 100, Margin = new Thickness(6) };
                var apply = new Button { MinWidth = 110, Margin = new Thickness(6), IsEnabled = false, Visibility = Visibility.Collapsed };
                string validated = null, validatedGame = "";
                renderMode = delegate {
                    action.Content = isExport ? L("复制分享码", "Copy code") : L("解析", "Parse");
                    apply.Content = L("立即换上这套画面", "Apply this look");
                    apply.Visibility = isExport ? Visibility.Collapsed : Visibility.Visible;
                    apply.IsEnabled = false; validated = null; validatedGame = "";
                    includeGame.Visibility = isExport ? Visibility.Visible : Visibility.Collapsed;
                    sourceRow.Visibility = noteHint.Visibility = noteBox.Visibility =
                        isExport ? Visibility.Visible : Visibility.Collapsed;
                    hint.Text = isExport
                        ? L("你调好的画面风格会变成下面这段分享码（只含画面参数，不动其他设置）。复制后发给朋友或发到群里，TA 粘贴解析后就能用上一模一样的画面。", "Your tuned look becomes the share code below (visual parameters only, nothing else changes). Send it to friends or chat; they paste, parse and wear your exact look.")
                        : L("粘贴别人分享的码（直接粘贴整段分享文本也行，会自动找出里面的码），解析预览后套用。", "Paste a shared code (pasting the whole share text works too, the code inside is found automatically), parse, then apply.");
                    input.IsReadOnly = isExport;
                    summary.Text = "";
                    if (isExport) {
                        if (exportedIni == null) exportedIni = File.ReadAllBytes(exportSourcePath);
                        input.Text = MochizukiShareCode.Encode(exportedIni, includeGame.IsChecked == true ? executable : null,
                                                               noteDirty ? MochizukiShareCode.SanitizeNote(noteBox.Text) : null);
                        var decoded = MochizukiShareCode.Decode(input.Text);
                        summary.Text = MochizukiShareCode.Summary(decoded, true);
                        if (MochizukiShareCode.NonDefaultCount(decoded) == 0)
                            summary.Text += L("\n当前全部为默认值：分享码有效，导入方应用后将恢复同样的默认画面。",
                                              "\nEverything is at defaults: the code is valid; importing it restores the same defaults.");
                    } else {
                        input.Text = "";
                    }
                };
                input.TextChanged += delegate {
                    if (!isExport) {
                        validated = null; validatedGame = ""; apply.IsEnabled = false; summary.Text = "";
                        var code = ExtractCode(input.Text);
                        if (code == null) return;
                        try {
                            var values = MochizukiShareCode.Decode(code);
                            string tag = values.GameTag.Length > 0 ? "【" + values.GameTag + "】" : "";
                            string noteLine = values.Note.Length > 0 ? L("（备注：", " (note: ") + values.Note + L("）", ")") : "";
                            summary.Text = L("✨ 已识别", "✨ Ready: ") + tag + L("同款画质（色调、质感等专属调校）", "custom look (color and texture tuning)") + noteLine;
                            validated = code; validatedGame = values.GameTag; apply.IsEnabled = true;
                        } catch (Exception ex) { summary.Text = ShareError(ex); }
                    }
                };
                includeGame.Checked += delegate { if (isExport && renderMode != null) renderMode(); };
                includeGame.Unchecked += delegate { if (isExport && renderMode != null) renderMode(); };
                noteBox.TextChanged += delegate {
                    if (!noteDirty && noteBox.Text == notePlaceholder) return;
                    noteDirty = true;
                    if (isExport && renderMode != null) renderMode();
                };
                pickIni.Click += delegate {
                    var dlg = new Microsoft.Win32.OpenFileDialog { Filter = L("INI 文件|*.ini|所有文件|*.*", "INI files|*.ini|All files|*.*"), Title = L("选择要导出的 dlssnr-amd.ini", "Choose the dlssnr-amd.ini to export") };
                    if (dlg.ShowDialog(dialog) == true)
                    {
                        try {
                            exportedIni = File.ReadAllBytes(dlg.FileName);
                            exportSourcePath = dlg.FileName;
                            sourceHint.Text = System.IO.Path.GetFileName(dlg.FileName);
                            if (isExport && renderMode != null) renderMode();
                        } catch (Exception ex) { SetIniStatus("share-error", ShareError(ex)); }
                    }
                };
                action.Click += delegate {
                    try {
                        if (isExport) { Clipboard.SetText(input.Text); return; }
                        if (!CanUseIniGame(game)) return;
                        var code = ExtractCode(input.Text);
                        var values = MochizukiShareCode.Decode(code);
                        int difference = MochizukiShareCode.DifferenceCount(File.ReadAllBytes(path), code);
                        summary.Text = (values.Note.Length > 0 ? L("备注：", "Note: ") + values.Note + "\n" : "") +
                                       MochizukiShareCode.Summary(values, true) + L("\n将更改 ", "\nWill change ") + difference + L(" 项画面设置（其余风格参数恢复默认）。", " settings (remaining visual parameters reset to defaults).");
                        validated = code; validatedGame = values.GameTag; apply.IsEnabled = true;
                    } catch (Exception ex) { validated = null; apply.IsEnabled = false; summary.Text = ShareError(ex); }
                };
                apply.Click += delegate {
                    if (validated == null || !CanUseIniGame(game)) return;
                    if (validatedGame.Length > 0 && !MochizukiShareCode.GameTagMatches(validatedGame, executable) &&
                        DialogTheme.Show(dialog,
                            L("这段画面来自「" + validatedGame + "」，和当前游戏不是同一个，还要换上吗？",
                              "This look was made for '" + validatedGame + "', not this game. Apply anyway?"),
                            L("游戏不一样", "Different game"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    if (ApplyShareCode(game, validated)) dialog.Close();
                };
                buttons.Children.Add(close); buttons.Children.Add(action); buttons.Children.Add(apply);
                panel.Children.Add(buttons);
                DialogTheme.Primary(dialog, action); DialogTheme.SetContent(dialog, panel);

                exportRadio.IsChecked = !import; importRadio.IsChecked = import;
                renderMode();

                // Import mode: prefill only when the clipboard already holds a recognizable code —
                // never dump unrelated clipboard text into the box. Runs AFTER renderMode(),
                // whose import branch clears the input (and would wipe the prefill).
                if (import) {
                    try {
                        if (Clipboard.ContainsText()) {
                            var code = ExtractCode(Clipboard.GetText());
                            if (code != null) input.Text = code;
                        }
                    } catch { }
                }

                dialog.Loaded += delegate { if (!isExport) input.Focus(); };
                dialog.ShowDialog();
            } catch (Exception ex) { SetIniStatus("share-error", ShareError(ex)); }
        }

        // Theme brush lookup for controls built in code (avoids the white system-default chrome)
        static System.Windows.Media.Brush TryFindResourceString(string key)
        {
            var v = _window.TryFindResource(key);
            return v as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.Transparent;
        }

        static bool ApplyShareCode(IniGameIdentity game, string code)
        {
            if (!CanUseIniGame(game)) return false;
            bool locked = false, busy = false; string temporary = null;
            try {
                string path = ShareIniPath(game.Directory);
                if (!File.Exists(path)) { SetIniStatus("noasi", ""); return false; }
                locked = TryLockTarget(game.Directory);
                if (!locked) { SetIniStatus("locked", ""); return false; }
                SetBusy(true); busy = true; RefreshProfileActions();
                byte[] bytes = MochizukiShareCode.Apply(File.ReadAllBytes(path), code);
                temporary = path + ".stage-" + Guid.NewGuid().ToString("N");
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                string backup = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                File.Replace(temporary, path, backup);
                SetIniStatus("share-imported", Path.GetFileName(backup)); return true;
            } catch (Exception ex) { SetIniStatus("share-error", ShareError(ex)); return false; }
            finally {
                if (temporary != null && File.Exists(temporary)) { try { File.Delete(temporary); } catch { } }
                if (locked) ReleaseLock();
                if (busy) SetBusy(false);
                RefreshProfileActions();
            }
        }

        // ---------------------------------------------------------------- helpers
        static bool IsPanelIgnoredExe(string relPath)
        {
            if (string.IsNullOrEmpty(relPath)) return true;
            var lowerRel = relPath.Replace('/', '\\').ToLowerInvariant();
            foreach (var badDir in new[] { "dlssnr-amd\\", "openrr-amd\\", "otterrr\\", "opensr-amd\\", "optiscaler\\", "anticheatexpert\\", "model-tools\\", "reshade\\", "standalone\\", "dxvk\\", "vulkan\\", "rtx-remix-mc\\" })
                if (lowerRel.StartsWith(badDir, StringComparison.Ordinal) || lowerRel.IndexOf("\\" + badDir, StringComparison.Ordinal) >= 0)
                    return true;
            var fileName = Path.GetFileNameWithoutExtension(lowerRel);
            foreach (var badName in new[] { "optiscaler", "nr_present_probe", "dlssnr", "ace-", "unitycrash", "crashhandler", "crashreport", "unins", "cefview", "cef", "webhelper", "crashpad" })
                if (fileName.IndexOf(badName, StringComparison.Ordinal) >= 0)
                    return true;
            return false;
        }

        // EXE 识别走上游 FolderGameScanner（PE 导入表 + 目录优先级递归扫描），后台填充缓存。
        static FileInfo GameExe()
        {
            return string.Equals(_gameExeDir, _dir, StringComparison.OrdinalIgnoreCase) ? _gameExeCache : null;
        }

        // ---- wiki 检测：两级（先按目录命中 profile，再从备注里抽代理名）+ OptiPatcher 支持列表。
        // 名字与推荐基线来自 ProxyRecommendations（启动器同一份）；命令行版 tools/proxy-switch.ps1
        // 已被本面板取代并删除（7a910606），不要再把它当规则出处。 ----

        // DataContractJsonSerializer fills these through reflection; auto-properties keep the
        // compiler from warning CS0649 on the private nested types.
        [System.Runtime.Serialization.DataContract]
        sealed class PanelProxyDoc
        {
            [System.Runtime.Serialization.DataMember(Name = "profiles")] public PanelProxyProfile[] Profiles { get; set; }
        }
        [System.Runtime.Serialization.DataContract]
        sealed class PanelProxyProfile
        {
            [System.Runtime.Serialization.DataMember(Name = "id")] public string Id { get; set; }
            [System.Runtime.Serialization.DataMember(Name = "names")] public string[] Names { get; set; }
            [System.Runtime.Serialization.DataMember(Name = "pathSegments")] public string[] PathSegments { get; set; }
            [System.Runtime.Serialization.DataMember(Name = "preferred")] public string Preferred { get; set; }
            [System.Runtime.Serialization.DataMember(Name = "alternatives")] public string[] Alternatives { get; set; }
        }

        sealed class WikiAdvice
        {
            public PanelProxyProfile Profile;
            public string WikiName;
            public string[] WikiProxies;
            public string OptiDlss, OptiFg;
            public string Recommended
            {
                get
                {
                    if (Profile != null && !string.IsNullOrEmpty(Profile.Preferred)) return Profile.Preferred;
                    if (WikiProxies != null && WikiProxies.Length > 0) return WikiProxies[0];
                    return null;
                }
            }
        }

        const string ProfileCatalogUrl = "https://raw.githubusercontent.com/TheAutomatic/dlss-5-amd-project/main/assets/compatibility/proxy-profiles.json";
        const string WikiUrl = "https://raw.githubusercontent.com/wiki/optiscaler/OptiScaler/Compatibility-List.md";
        const string OptiSupportUrl = "https://raw.githubusercontent.com/optiscaler/OptiPatcher/main/GameSupport.md";

        // Remote only for the catalogue: nothing is written to disk, and the copy embedded in
        // the embedded copy is the fallback when the network is unavailable; the same document is
        // also embedded under OptScalerNR.Launcher.proxy-profiles.json for ProxyRecommendations.
        static PanelProxyDoc LoadProfileCatalog()
        {
            PanelProxyDoc doc = null;
            var text = Fetch(ProfileCatalogUrl, 5000);
            if (!string.IsNullOrEmpty(text))
            {
                try { doc = JsonUtil.Read<PanelProxyDoc>(text); } catch { }
            }
            if (doc == null)
            {
                try
                {
                    using (var stream = typeof(PanelWindow).Assembly.GetManifestResourceStream("OptiScalerNR.Launcher.proxy-profiles.json")
                        ?? typeof(PanelWindow).Assembly.GetManifestResourceStream("OptiScalerPanel.proxy-profiles.json"))
                    using (var reader = new StreamReader(stream))
                        doc = JsonUtil.Read<PanelProxyDoc>(reader.ReadToEnd());
                }
                catch { }
            }
            try
            {
                using (var ovStream = typeof(PanelWindow).Assembly.GetManifestResourceStream("OptiScalerNR.Launcher.launcher-overrides.json"))
                {
                    if (ovStream != null)
                    {
                        using (var reader = new StreamReader(ovStream))
                        {
                            var ovDoc = JsonUtil.Read<PanelProxyDoc>(reader.ReadToEnd());
                            if (ovDoc != null && ovDoc.Profiles != null && ovDoc.Profiles.Length > 0)
                            {
                                if (doc == null) return ovDoc;
                                var merged = new List<PanelProxyProfile>(ovDoc.Profiles);
                                if (doc.Profiles != null) merged.AddRange(doc.Profiles);
                                doc.Profiles = merged.ToArray();
                            }
                        }
                    }
                }
            }
            catch { }
            return doc;
        }

        // Profiles identify a game by (case-insensitive) folder-name segment containment, the
        // profile matching rule: store launchers append the app id to
        // the folder ("Wuthering Waves(2002137)"), so containment is required; short segments
        // are skipped to avoid false hits.
        static PanelProxyProfile FindProfileIn(PanelProxyDoc doc, string folder)
        {
            if (doc == null || doc.Profiles == null) return null;
            var segments = folder.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var profile in doc.Profiles)
            {
                if (profile == null || profile.PathSegments == null) continue;
                foreach (var segment in profile.PathSegments)
                {
                    var needle = segment;
                    if (string.IsNullOrEmpty(needle) || needle.Length < 4) continue;
                    var normNeedle = Normalize(needle);
                    foreach (var actual in segments)
                    {
                        if (actual.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0) return profile;
                        if (normNeedle.Length >= 4 && Normalize(actual).IndexOf(normNeedle, StringComparison.Ordinal) >= 0) return profile;
                    }
                }
            }
            return null;
        }

        // Folder segments that say nothing about which game it is; matching on them would
        // hit unrelated rows (a folder called "game" would match any title containing it).
        static readonly string[] GenericSegments =
        {
            "game", "games", "bin", "binaries", "win64", "win32", "x64", "x86", "client",
            "content", "engine", "app", "apps", "rail_apps", "steamapps", "common",
            "windowsnoeditor", "windows", "project", "build", "release", "shipping"
        };

        // Folders and the wiki disagree on spacing and punctuation
        // ("GhostwireTokyo" vs "Ghostwire: Tokyo"), so compare without them.
        static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            var t = s.ToLowerInvariant();
            foreach (var ch in new[] { ' ', '\t', ':', '-', '.', '(', ')', '\'', '"', '´', '\u2019' })
                t = t.Replace(ch.ToString(), string.Empty);
            return t;
        }

        static string[] GameNameCandidates(string folder)
        {
            return folder.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => System.Text.RegularExpressions.Regex.Replace(s, @"\s*\(\d+\)\s*$", string.Empty))
                .Select(Normalize)
                .Where(s => s.Length >= 4 && Array.IndexOf(GenericSegments, s) < 0)
                .ToArray();
        }

        static string Fetch(string url, int timeoutMs)
        {
            try
            {
                var request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
                request.Timeout = timeoutMs;
                request.UserAgent = "OptiScalerPanel";
                using (var response = request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream()))
                    return reader.ReadToEnd();
            }
            catch { return null; }
        }

        // The catalogue only covers a handful of games, while the OptiScaler wiki lists every
        // tested one. Pull the proxy names out of the note column when no profile matched.
        static void GetWikiEntry(WikiAdvice advice, string folder)
        {
            var text = Fetch(WikiUrl, 10000);
            if (string.IsNullOrEmpty(text)) return;
            var names = GameNameCandidates(folder);
            var rxLink = new System.Text.RegularExpressions.Regex(@"\[([^\]]+)\]\([^)]*\)");
            var rxDll = new System.Text.RegularExpressions.Regex(@"(?i)\b(dxgi|winmm|d3d12|winhttp|wininet|dbghelp|version|d3d11|opengl32)\.dll\b");

            foreach (var line in text.Split('\n'))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith("|", StringComparison.Ordinal)) continue;
                var cells = trimmed.Trim('|').Split('|');
                if (cells.Length < 2) continue;

                var rawName = cells[0].Trim();
                var link = rxLink.Match(rawName);
                var name = link.Success ? link.Groups[1].Value.Trim() : rawName;
                if (System.Text.RegularExpressions.Regex.IsMatch(name, @"(?i)^\s*GAME\s*NAME\s*$")) continue;

                var nameNorm = Normalize(name);
                if (nameNorm.Length < 4) continue;
                if (!cells[1].Contains("✅")) continue;

                var hit = false;
                foreach (var n in names)
                {
                    if (n.Contains(nameNorm) || nameNorm.Contains(n)) { hit = true; break; }
                }
                if (!hit) continue;

                var dlls = rxDll.Matches(line).Cast<System.Text.RegularExpressions.Match>()
                    .Select(m => m.Groups[1].Value.ToLowerInvariant() + ".dll")
                    .Distinct()
                    .ToArray();

                // Keep the entry even without a DLL: "listed but no proxy recorded" is more
                // useful than "no record at all".
                advice.WikiName = name;
                advice.WikiProxies = dlls;
                return;
            }
        }

        // OptiPatcher support list. Upstream decides at runtime: the plugin's PatchResult()
        // returns true and OptiScaler then disables Dxgi/Vulkan spoofing itself. The table is
        // documentation only, so this is an advisory check, not a guarantee.
        static void GetOptiSupport(WikiAdvice advice, string folder)
        {
            var text = Fetch(OptiSupportUrl, 10000);
            if (string.IsNullOrEmpty(text)) return;
            var names = GameNameCandidates(folder);
            foreach (var line in text.Split('\n'))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith("|", StringComparison.Ordinal)) continue;
                var cells = trimmed.Trim('|').Split('|');
                if (cells.Length < 4) continue;
                var name = cells[0].Trim();
                // Skip the table header and the commented-out "GAME NAME" template row.
                if (System.Text.RegularExpressions.Regex.IsMatch(name, @"(?i)^game(\s+name)?$") ||
                    System.Text.RegularExpressions.Regex.IsMatch(name, @"^[-:\s]+$")) continue;
                var nameNorm = Normalize(name);
                if (nameNorm.Length < 4) continue;
                var hit = false;
                foreach (var n in names)
                {
                    if (n.Contains(nameNorm) || nameNorm.Contains(n)) { hit = true; break; }
                }
                if (!hit) continue;
                advice.OptiDlss = cells[1].Trim();
                advice.OptiFg = cells[2].Trim();
                return;
            }
        }

        // UI 线程读缓存；后台线程用 AdviceHitFor 拉取（打开窗口后异步执行，不阻塞渲染）。
        static WikiAdvice AdviceCached()
        {
            if (AdviceHitCache != null && string.Equals(AdviceHitDir, _dir, StringComparison.OrdinalIgnoreCase))
                return AdviceHitCache;
            return null;
        }

        static WikiAdvice AdviceHitFor(string dir)
        {
            if (AdviceHitCache != null && string.Equals(AdviceHitDir, dir, StringComparison.OrdinalIgnoreCase))
                return AdviceHitCache;
            AdviceHitDir = dir;
            var advice = new WikiAdvice();
            advice.Profile = FindProfileIn(LoadProfileCatalog(), dir);
            if (advice.Profile == null)
            {
                GetWikiEntry(advice, dir);
                GetOptiSupport(advice, dir);
            }
            AdviceHitCache = advice;
            return advice;
        }

        // hero 背景图：照上游 library-scan 的思路，在游戏目录里找 Steam library_hero / header /
        // 启动图，命名命中优先、否则按分辨率挑最佳横图；找不到回落到单字母 monogram。
        static string FindHeroImage(string dir)
        {
            try
            {
                var best = ""; long bestScore = 0;
                var queue = new Queue<KeyValuePair<string, int>>();
                queue.Enqueue(new KeyValuePair<string, int>(dir, 0));
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var images = 0;
                while (queue.Count > 0 && images < 400)
                {
                    var item = queue.Dequeue();
                    if (!seen.Add(item.Key)) continue;
                    string[] files;
                    try { files = Directory.GetFiles(item.Key); } catch { continue; }
                    foreach (var file in files)
                    {
                        var ext = System.IO.Path.GetExtension(file);
                        if (!string.Equals(ext, ".jpg", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(ext, ".jpeg", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(ext, ".png", StringComparison.OrdinalIgnoreCase)) continue;
                        if (++images >= 400) break;
                        var name = System.IO.Path.GetFileName(file);
                        var named = System.Text.RegularExpressions.Regex.IsMatch(
                            name, @"(?i)^(?:\d+_)?(?:library_)?(?:hero|header)|splashscreen");
                        long area;
                        if (!TryImageSize(file, out area) && !named) continue;
                        var score = (named ? 100000000L : 0) + area;
                        if (score > bestScore) { bestScore = score; best = file; }
                    }
                    if (item.Value >= 3) continue;
                    string[] subs;
                    try { subs = Directory.GetDirectories(item.Key); } catch { continue; }
                    foreach (var sub in subs)
                    {
                        var low = System.IO.Path.GetFileName(sub).ToLowerInvariant();
                        if (low == "paks" || low == "shadercache" || low == ".git" || low == "node_modules" ||
                            low == "optiscaler" || low == "person-model" || low == "dlssnr-amd" ||
                            low == "redist" || low == "_commonredist" || low == "__installer" || low == "plugins") continue;
                        queue.Enqueue(new KeyValuePair<string, int>(sub, item.Value + 1));
                    }
                }
                return bestScore > 0 ? best : null;
            }
            catch { return null; }
        }

        static bool TryImageSize(string path, out long area)
        {
            area = 0;
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var frame = System.Windows.Media.Imaging.BitmapFrame.Create(stream,
                        System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation,
                        System.Windows.Media.Imaging.BitmapCacheOption.None);
                    var width = frame.PixelWidth;
                    var height = frame.PixelHeight;
                    if (width < 480 || height < 160) return false;
                    var ratio = (double)width / height;
                    if (ratio < 1.5 || ratio > 4.0) return false;
                    area = (long)width * height;
                    return true;
                }
            }
            catch { return false; }
        }

        static string FirstProfileName(PanelProxyProfile profile)
        {
            if (profile == null || profile.Names == null) return null;
            foreach (var name in profile.Names)
                if (!string.IsNullOrWhiteSpace(name)) return name.Trim();
            return null;
        }

        static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }
    }
}
