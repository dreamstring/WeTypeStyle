using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Runtime.InteropServices;

namespace WeTypeStyle;

public partial class MainWindow : Window {
	static readonly Color PresetGrayBg = Color.FromHex("#EEEEEE"), PresetGrayText = Color.FromHex("#141414");
	static readonly Color PresetBlueBg = Color.FromHex("#DCE8FF"), PresetBlueText = Color.FromHex("#0B3D91");
	static readonly Color OriginalGreen = Color.FromHex("#00B176"), OriginalWhite = Color.FromHex("#FFFFFF");

	readonly WeTypeInstall install = new();
	readonly StateStore store = new();
	Style? installedStyle;
	readonly DispatcherTimer noticeTimer = new() { Interval = TimeSpan.FromSeconds(7) };
	readonly DispatcherTimer themeTimer = new() { Interval = TimeSpan.FromSeconds(3) };
	readonly TsfCandidateInput tsf = new();
	string[] stripWords = Array.Empty<string>(); int stripSel;

	bool initializingU = true;
	bool paused;
	internal bool HasTestCandidates => IsActive && TestBox.IsFocused && stripWords.Length > 0;
	void UpdateUStatus() {
		UTryButton.IsEnabled = UMode.Active && UMode.DataReady;
		UStatus.Text = !UMode.Enabled ? "已关闭" : paused ? "已暂停，可在托盘恢复" : !UMode.Active ? "未能启动" :
			!UMode.DataReady ? "加载中…" : UMode.Current.OnU ? "中文模式下按 u 打开" : "仅快捷键";
	}

	public MainWindow() {
		InitializeComponent();
		Height = Math.Min(Height, SystemParameters.WorkArea.Height);
		Icon = App.IconSource;
		InitTray();
		UOnU.IsChecked = UMode.Current.OnU; UHotkey.IsChecked = UMode.Current.Hotkey;
		initializingU = false;
		UMode.StatusChanged += UpdateUStatus;
		UpdateUStatus();
		noticeTimer.Tick += (_, _) => Notice.Visibility = Visibility.Collapsed;
		Refresh(true);
		Loaded += (_, _) => {
			try {
				tsf.Ready = () => IsLoaded && TestBox.IsFocused && IsActive;
				tsf.Display = (words, index) => Dispatcher.BeginInvoke(() => ShowStrip(words, index));
				tsf.Start();
			} catch { }
		};
		// Don't repeatedly request a repaint from WeType while the panel is in the tray.
		NativeTheme.Changed += UpdateThemeEmphasis;
		themeTimer.Tick += (_, _) => { if (!UMode.Open && !TestBox.IsFocused) NativeTheme.Refresh(); };
		Activated += (_, _) => { NativeTheme.Refresh(); themeTimer.Start(); };
		Deactivated += (_, _) => themeTimer.Stop();
		IsVisibleChanged += (_, _) => { if (!IsVisible) themeTimer.Stop(); };
		Closed += (_, _) => { themeTimer.Stop(); NativeTheme.Changed -= UpdateThemeEmphasis; tsf.Dispose(); };
		UpdateThemeEmphasis();
		BgHex.Text = PresetGrayBg.ToHex(); TextHex.Text = PresetGrayText.ToHex();
		var saved = store.Load();
		if (installedStyle != null) {
			BgHex.Text = installedStyle.BgHex; TextHex.Text = installedStyle.TextHex;
		} else if (saved != null) {
			BgHex.Text = saved.Style.BgHex; TextHex.Text = saved.Style.TextHex;
		}
	}

	void OpenPicker(object sender, MouseButtonEventArgs e) => OpenPickerFor(ReferenceEquals(sender, TextSwatch) || ReferenceEquals(sender, TextHex) ? TextHex : BgHex);

	void ShowNotice(string text, bool ok) {
		NoticeText.Text = text;
		Notice.Background = new SolidColorBrush(ok ? Color.FromHex("#EEF7F1").ToMedia() : Color.FromHex("#FBEEEE").ToMedia());
		NoticeText.Foreground = new SolidColorBrush(ok ? Color.FromHex("#1B7F4B").ToMedia() : Color.FromHex("#A33A3A").ToMedia());
		Notice.Visibility = Visibility.Visible;
		Dispatcher.BeginInvoke(() => Notice.BringIntoView(), DispatcherPriority.Loaded);
		noticeTimer.Stop(); noticeTimer.Start();
	}

	void OpenPickerFor(TextBox box) {
		var start = TryParse(box.Text) ?? new Color(0, 0, 0);
		var before = box.Text;
		var picker = new ColorPickerWindow(start.ToMedia()) { Owner = this };
		// Live: every change in the picker updates the swatch, preview and test strip immediately; cancel restores.
		picker.ColorChanged += c => box.Text = "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
		if (picker.ShowDialog() != true) box.Text = before;
	}

	void PresetChecked(object sender, RoutedEventArgs e) {
		if (BgHex == null) return;
		if (PresetGray.IsChecked == true) { BgHex.Text = PresetGrayBg.ToHex(); TextHex.Text = PresetGrayText.ToHex(); }
		else if (PresetBlue.IsChecked == true) { BgHex.Text = PresetBlueBg.ToHex(); TextHex.Text = PresetBlueText.ToHex(); }
	}

	Color ParseBg() => TryParse(BgHex.Text) ?? PresetGrayBg;
	Color ParseText() => TryParse(TextHex.Text) ?? PresetGrayText;
	static Color? TryParse(string s) { try { return Color.FromHex(s); } catch { return null; } }

	void TestGotFocus(object sender, RoutedEventArgs e) { if (stripWords.Length > 0) ShowStrip(stripWords, stripSel); }

	void UpdateThemeEmphasis() {
		bool dark = NativeTheme.Dark ?? false;
		PreviewLabel.Text = NativeTheme.Dark == null ? "预览" : dark ? "预览，输入法为深色" : "预览，输入法为浅色";
		PreviewLightBorder.Opacity = dark ? 0.4 : 1; PreviewDarkBorder.Opacity = dark ? 1 : 0.4;
	}
	void TestLostFocus(object sender, RoutedEventArgs e) {
		stripWords = Array.Empty<string>();
		Strip.Visibility = Visibility.Collapsed;
	}

	// Keeps running in the tray so the U-mode hook stays alive after the window is closed.
	System.Windows.Forms.NotifyIcon? tray; bool exiting;
	void InitTray() {
		var menu = new System.Windows.Forms.ContextMenuStrip();
		menu.Items.Add("打开样式面板", null, (_, _) => { Show(); Activate(); WindowState = WindowState.Normal; });
		var pause = menu.Items.Add("暂停输入增强", null, (_, _) => {
			if (!UMode.Enabled) return;
			paused = !paused;
			if (paused) UMode.Stop(); else UMode.Start();
			UpdateUStatus();
		});
		menu.Opening += (_, _) => {
			pause.Enabled = UMode.Enabled;
			pause.Text = paused ? "恢复输入增强" : "暂停输入增强";
		};
		menu.Items.Add("退出", null, (_, _) => { exiting = true; Close(); });
		tray = new System.Windows.Forms.NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)!, Text = "WeType Style，U 模式", ContextMenuStrip = menu, Visible = true };
		tray.DoubleClick += (_, _) => { Show(); Activate(); WindowState = WindowState.Normal; };
	}
	protected override void OnClosing(System.ComponentModel.CancelEventArgs e) {
		if (!exiting && (UMode.Active || paused)) { e.Cancel = true; Hide(); } else { tray!.Visible = false; tray.Dispose(); UMode.StatusChanged -= UpdateUStatus; UMode.Stop(); }
		base.OnClosing(e);
	}
	void USettingChanged(object sender, RoutedEventArgs e) {
		if (initializingU) return;
		paused = false;
		UMode.Current = new UMode.Settings(UOnU.IsChecked == true, UHotkey.IsChecked == true);
		UMode.Start();
		if (!UMode.SaveSettings()) ShowNotice("设置保存失败，本次更改仅在当前运行期间有效。", false);
	}
	void UTryClick(object sender, RoutedEventArgs e) {
		TestBox.Focus();
		UMode.OpenForTest();
	}

	void ShowStrip(string[] words, int index) {
		stripWords = IsActive && TestBox.IsFocused ? words : Array.Empty<string>();
		stripSel = index;
		StripPanel.Children.Clear();
		if (stripWords.Length == 0) { Strip.Visibility = Visibility.Collapsed; return; }
		var bg = ParseBg(); var tx = ParseText();
		for (int i = 0; i < words.Length; i++) {
			var border = (Border)Item(i + 1, words[i], i == index, bg, tx, dark: false);
			border.Cursor = Cursors.Hand;
			int n = i + 1;
			border.MouseLeftButtonUp += (_, _) => PickDigit(n);
			StripPanel.Children.Add(border);
		}
		AppendBarTail(StripPanel, false);
		Strip.Visibility = Visibility.Visible;
	}
	[DllImport("user32")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
	void PickDigit(int n) {
		if (n < 1 || n > 9 || !TestBox.IsFocused || !IsActive) return;
		TestBox.Focus();
		byte vk = (byte)('0' + n);
		keybd_event(vk, 0, 0, UIntPtr.Zero); keybd_event(vk, 0, 2, UIntPtr.Zero);
	}

	void HexChanged(object sender, TextChangedEventArgs e) {
		var bg = ParseBg(); var tx = ParseText();
		BgSwatch.Background = new SolidColorBrush(bg.ToMedia());
		TextSwatch.Background = new SolidColorBrush(tx.ToMedia());
		PresetCustom.IsChecked = !(bg == PresetGrayBg && tx == PresetGrayText) && !(bg == PresetBlueBg && tx == PresetBlueText);
		PreviewLight.Children.Clear(); PreviewDark.Children.Clear();
		for (int i = 0; i < SampleWords.Length; i++) {
			PreviewLight.Children.Add(Item(i + 1, SampleWords[i], i == 0, bg, tx, dark: false));
			PreviewDark.Children.Add(Item(i + 1, SampleWords[i], i == 0, bg, tx, dark: true));
		}
		AppendBarTail(PreviewLight, false); AppendBarTail(PreviewDark, true);
		if (stripWords.Length > 0) ShowStrip(stripWords, stripSel);
	}

	// Geometry measured from the native bar (3.0.4.27): 1px #D9D9D9 border, 5px outer padding, 33px items,
	// 15px text, 6px number gap, 9px item padding. Values here are DIPs (physical / 1.5).
	static System.Windows.Media.Color Media(byte r, byte g, byte b) => System.Windows.Media.Color.FromRgb(r, g, b);
	static FrameworkElement Item(int number, string word, bool selected, Color bg, Color tx, bool dark) {
		var plain = new SolidColorBrush(dark ? Media(0xFF, 0xFF, 0xFF) : Media(0x33, 0x33, 0x33));
		var numberBrush = selected ? new SolidColorBrush(tx.ToMedia()) : new SolidColorBrush(dark ? Media(0x9A, 0x9A, 0x9A) : Media(0x66, 0x66, 0x66));
		var panel = new StackPanel { Orientation = Orientation.Horizontal };
		panel.Children.Add(new TextBlock { Text = number.ToString(), FontSize = 15, Foreground = numberBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
		panel.Children.Add(new TextBlock { Text = word, FontSize = 15, Foreground = selected ? new SolidColorBrush(tx.ToMedia()) : plain, VerticalAlignment = VerticalAlignment.Center });
		var border = new Border { Child = panel, Padding = new Thickness(8, 0, 8, 0), Height = 22, Margin = new Thickness(0, 0, 2, 0), CornerRadius = new CornerRadius(4) };
		if (selected) border.Background = new SolidColorBrush(bg.ToMedia());
		return border;
	}
	static void AppendBarTail(StackPanel bar, bool dark) {
		var icon = new SolidColorBrush(dark ? Media(0x9A, 0x9A, 0x9A) : Media(0x88, 0x88, 0x88));
		bar.Children.Add(new TextBlock { Text = "\uE70D", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 8, Foreground = icon, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 18, 0) });
		bar.Children.Add(new Rectangle { Width = 1, Height = 12, Fill = new SolidColorBrush(Media(0xA4, 0xA4, 0xA4)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) });
		var grid = new Canvas { Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
		foreach (var (x, y) in new[] { (0.0, 0.0), (7.0, 0.0), (0.0, 7.0), (7.0, 7.0) })
		{
			var sq = new Rectangle { Width = 5, Height = 5, Fill = icon, RadiusX = 1, RadiusY = 1 };
			Canvas.SetLeft(sq, x); Canvas.SetTop(sq, y); grid.Children.Add(sq);
		}
		bar.Children.Add(grid);
	}
	static readonly string[] SampleWords = { "血洗", "学习", "学希", "学系", "血系", "学戏" };
	void Refresh(bool sync = false) {
		installedStyle = null;
		if (!install.Found) {
			StatusPill.Text = "未找到微信输入法";
			StateText.Text = "请在安装微信输入法后重新打开本面板。";
			ApplyButton.IsEnabled = RestoreButton.IsEnabled = false;
			return;
		}
		var data = File.ReadAllBytes(install.RendererPath);
		var sha = Patcher.Sha256(data);
		bool patched = Patcher.IsPatched(data);
		installedStyle = Patcher.ReadStyle(data) ?? new Style(OriginalGreen, OriginalWhite);
		UPopup.Selection = patched ? installedStyle : new Style(PresetGrayBg, PresetGrayText);
		StatusPill.Text = $"{install.Version}，{(patched ? "已定制" : "腾讯原版")}{(install.Version == "3.0.4.27" ? "" : "，未验证版本")}";
		StateText.Text = patched ? $"已定制，底色 {installedStyle.BgHex}，文字 {installedStyle.TextHex}" : Patcher.DescribeState(sha, store);
		if (sync && installedStyle != null) { BgHex.Text = installedStyle.BgHex; TextHex.Text = installedStyle.TextHex; }
		var saved = store.Load();
		FooterText.Text = $"渲染器 SHA-256 {sha[..16]}…\n备份 {(File.Exists(store.BackupPath) ? "已保存" : "尚未保存")}，上次应用 {(saved?.AppliedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "无")}";
	}

	void ApplyClick(object sender, RoutedEventArgs e) {
		if (!install.Found) return;
		var style = new Style(ParseBg(), ParseText());
		if (!EnsureOriginal(out var original)) return;

		byte[] build;
		int textTarget; string originalHash;
		try { var o = File.ReadAllBytes(original); originalHash = Patcher.Sha256(o); build = Patcher.Build(o, style); textTarget = Patcher.ReadTextTarget(o); }
		catch (Exception ex) { ShowNotice(ex.Message, false); return; }
		store.EnsureDir(); File.WriteAllBytes(store.BuildPath, build);
		var expect = Patcher.Sha256(build);
		var sync = false; ApplyButton.IsEnabled = RestoreButton.IsEnabled = false;
		try {
			var result = Injector.LaunchElevated(false, store.BuildPath, install.RendererPath, store.ResultPath);
			if (result == "OK " + expect) {
				store.Save(new SavedState(expect, style, DateTime.UtcNow, textTarget, originalHash));
				ShowNotice(install.Version == "3.0.4.27" ? "已应用，输入几个字就能看到新的候选条。" : $"已应用到 {install.Version}。这个版本尚未经过实机验证，如果候选条显示异常，请立即点“恢复原版”。", true);
				sync = true;
			}
			else ShowNotice(result.StartsWith("OK") ? "文件已替换，但校验值不一致，建议恢复原版。" : result.Substring(4), false);
		} finally { ApplyButton.IsEnabled = RestoreButton.IsEnabled = true; Refresh(sync); }
	}

	// Makes sure a pristine Tencent renderer is available: the installed one, an earlier backup,
	// or a reconstruction by reversing this panel's own patch.
	bool IsOriginal(byte[] data) {
		if (install.Version == "3.0.4.27")
			return Patcher.Sha256(data) == Patcher.VerifiedOriginalSha256;
		// Reading a style also succeeds on stock renderers. Require a recognized stock palette.
		return Patcher.ReadStyle(data) == new Style(OriginalGreen, OriginalWhite) && !Patcher.IsPatched(data);
	}

	bool EnsureOriginal(out string original) {
		try {
			if (FindOriginal(out original)) return true;
			ShowNotice("无法验证当前版本的原版渲染器或备份，已取消操作。", false);
			return false;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
			original = "";
			ShowNotice("读取或备份渲染器失败：" + ex.Message, false);
			return false;
		}
	}

	bool FindOriginal(out string original) {
		original = install.RendererPath;
		var installed = File.ReadAllBytes(original);
		if (IsOriginal(installed)) {
			store.EnsureDir();
			File.WriteAllBytes(store.BackupPath, installed);
			return true;
		}
		if (!Patcher.IsPatched(installed)) return false;
		var saved = store.Load();
		bool known = install.Version == "3.0.4.27";
		bool matched = saved?.Hash == Patcher.Sha256(installed);
		if (File.Exists(store.BackupPath)) {
			var backup = File.ReadAllBytes(store.BackupPath);
			if (IsOriginal(backup) && (known || (matched && saved?.OriginalHash == Patcher.Sha256(backup)))) {
				original = store.BackupPath;
				return true;
			}
		}
		int? white = known ? Patcher.VerifiedTextTargetRva : matched ? saved?.TextTargetRva : null;
		if (Patcher.Unpatch(installed, white) is not { } rebuilt || !IsOriginal(rebuilt)) return false;
		if (!known && saved?.OriginalHash != null && saved.OriginalHash != Patcher.Sha256(rebuilt)) return false;
		store.EnsureDir();
		File.WriteAllBytes(store.BackupPath, rebuilt);
		original = store.BackupPath;
		return true;
	}

	void RestoreClick(object sender, RoutedEventArgs e) {
		if (!install.Found) return;
		if (IsOriginal(File.ReadAllBytes(install.RendererPath))) { ShowNotice("当前已经是腾讯原版。", true); return; }
		if (!EnsureOriginal(out var original)) return;
		var expect = Patcher.Sha256(File.ReadAllBytes(original));
		ApplyButton.IsEnabled = RestoreButton.IsEnabled = false;
		try {
			var result = Injector.LaunchElevated(true, original, install.RendererPath, store.ResultPath);
			ShowNotice(result == "OK " + expect ? "已恢复为腾讯原版。" : result.Substring(4), result == "OK " + expect);
		} finally { ApplyButton.IsEnabled = RestoreButton.IsEnabled = true; Refresh(); }
	}
}

static class ColorExtensions {
	public static System.Windows.Media.Color ToMedia(this Color c) => System.Windows.Media.Color.FromRgb((byte)c.R, (byte)c.G, (byte)c.B);
}
