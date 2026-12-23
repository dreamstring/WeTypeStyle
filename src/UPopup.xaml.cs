using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Runtime.InteropServices;

namespace WeTypeStyle;

// Non-activating candidate panel shown next to the caret; keystrokes are handled by the global hook.
public partial class UPopup : Window {
	[DllImport("user32")] static extern int SetWindowLong(IntPtr h, int index, int value);
	[DllImport("user32")] static extern int GetWindowLong(IntPtr h, int index);
	const int GWL_EXSTYLE = -20, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80;
	public int Page { get; private set; }
	public List<string> Candidates { get; private set; } = new();

	public UPopup() {
		InitializeComponent();
		ApplyTheme(NativeTheme.Dark ?? false);
		DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
		SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW); };
	}

	[DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
	[DllImport("user32")] static extern bool GetWindowRect(IntPtr hwnd, out Bounds rect);
	[StructLayout(LayoutKind.Sequential)] struct Bounds { public int Left, Top, Right, Bottom; }
	Rect anchor;
	public void ShowAt(Rect caret) {
		anchor = caret;
		ApplyTheme(NativeTheme.Dark ?? false);
		NativeTheme.Refresh();
		// Position the hidden HWND first, including when reusing it across applications.
		new WindowInteropHelper(this).EnsureHandle();
		Place();
		if (!IsVisible) Show();
	}
	void Place() {
		var hwnd = new WindowInteropHelper(this).Handle;
		if (!GetWindowRect(hwnd, out var r)) return;
		var dpi = VisualTreeHelper.GetDpi(this);
		int w = (int)Math.Round(Width * dpi.DpiScaleX), h = (int)Math.Round(Height * dpi.DpiScaleY);
		int x = (int)anchor.Left, y = (int)anchor.Bottom;
		var work = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(x, (int)anchor.Top)).WorkingArea;
		int gap = (int)Math.Round(3 * VisualTreeHelper.GetDpi(this).DpiScaleY);
		y = y + gap + h <= work.Bottom ? y + gap : (int)anchor.Top - h - gap;
		x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - w));
		y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - h));
		if (x != r.Left || y != r.Top) SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x15);
	}

	readonly SolidColorBrush normal = new(), muted = new();
	bool? darkTheme;
	internal void ApplyTheme(bool dark) {
		if (darkTheme == dark) return;
		darkTheme = dark;
		static SolidColorBrush Gray(byte value) => new(System.Windows.Media.Color.FromRgb(value, value, value));
		PanelFrame.Background = dark ? Gray(43) : Brushes.White;
		PanelFrame.BorderBrush = dark ? Gray(68) : Gray(217);
		InputFrame.Background = dark ? Gray(56) : Gray(243);
		normal.Color = (dark ? Brushes.WhiteSmoke : Gray(40)).Color;
		muted.Color = (dark ? Brushes.Silver : Gray(102)).Color;
		InputText.Foreground = normal;
		HelpText.Foreground = dark ? Gray(213) : Gray(51);
		PageText.Foreground = muted;
		PrevBtn.Background = NextBtn.Background = dark ? Gray(55) : Brushes.White;
		PrevBtn.BorderBrush = NextBtn.BorderBrush = dark ? Gray(72) : Gray(220);
		PrevBtn.Foreground = NextBtn.Foreground = normal;
	}

	public static Style Selection { get; set; } = new Style(Color.FromHex("#EEEEEE"), Color.FromHex("#141414"));
	static byte Darken(int channel) => (byte)Math.Round(channel * 0.70);

	public void Render(string code, List<string> candidates, int page, int pageSize, string? help) {
		var bg = Selection.Bg;
		AccentLine.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(Darken(bg.R), Darken(bg.G), Darken(bg.B)));
		var selected = new SolidColorBrush(bg.ToMedia());
		var ink = new SolidColorBrush(Selection.Text.ToMedia());
		InputText.Text = code.Length == 3 && code[0] == 'u' && UData.Symbols.ContainsKey(code[1..]) ? "uu'" + code[1..] : "u" + code; Candidates = candidates; Page = page;
		bool hasList = candidates.Count > 0;
		HelpText.Visibility = hasList ? Visibility.Collapsed : Visibility.Visible;
		HelpText.ToolTip = help;
		HelpText.Text = code.Length == 0 ? "笔画，h 横、s 竖、p 撇、n 捺、z 折。拆字，输入部件拼音。\n输入 uu 查符号，空格或回车选字，Shift 输入原文。" : help ?? "";
		Grid.Visibility = hasList ? Visibility.Visible : Visibility.Collapsed;
		Grid.Children.Clear();
		var pageItems = candidates.Skip(page * pageSize).Take(pageSize).ToList();
		for (int i = 0; i < pageItems.Count; i++) {
			var cell = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 4, 5, 4), Margin = new Thickness(1), Width = pageItems.Count == 1 ? double.NaN : 48, Background = i == 0 ? selected : Brushes.Transparent };
			var sp = new StackPanel { Orientation = Orientation.Horizontal };
			if (i < pageItems.Count) {
				sp.Children.Add(new TextBlock { Text = (i + 1).ToString(), FontSize = 12, Foreground = i == 0 ? ink : muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
				sp.Children.Add(new TextBlock { Text = pageItems[i], TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = pageItems.Count == 1 ? 412 : 24, FontSize = 17, Foreground = i == 0 ? ink : normal, VerticalAlignment = VerticalAlignment.Center });
			}
			cell.Child = sp; Grid.Children.Add(cell);
		}
		int pages = (candidates.Count + pageSize - 1) / pageSize;
		PageText.Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
		PageText.Text = $"{page + 1}/{pages}";
	}

	void PrevClick(object sender, RoutedEventArgs e) => PageBy(-1);
	void NextClick(object sender, RoutedEventArgs e) => PageBy(1);
	public event Action<int>? PageRequested;
	void PageBy(int d) => PageRequested?.Invoke(d);
	public void TurnPage(int d) => PageRequested?.Invoke(d);
}
