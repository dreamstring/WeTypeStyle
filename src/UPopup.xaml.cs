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
		SizeChanged += (_, _) => Dispatcher.BeginInvoke(Place);   // flip above the caret once the real height is known
		SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW); };
	}

	[DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
	[DllImport("user32")] static extern bool GetWindowRect(IntPtr hwnd, out Bounds rect);
	[StructLayout(LayoutKind.Sequential)] struct Bounds { public int Left, Top, Right, Bottom; }
	Rect anchor;
	public void ShowAt(Rect caret) {
		anchor = caret;
		ApplyTheme(NativeTheme.Dark ?? false);
		// Position the hidden HWND first, including when reusing it across applications.
		new WindowInteropHelper(this).EnsureHandle();
		Place();
		if (!IsVisible) {
			Show();
			Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, NativeTheme.Refresh);
		}
	}
	void Place() {
		var hwnd = new WindowInteropHelper(this).Handle;
		if (!GetWindowRect(hwnd, out var r)) return;
		var dpi = VisualTreeHelper.GetDpi(this);
		int w = (int)Math.Round((double.IsNaN(Width) ? ActualWidth : Width) * dpi.DpiScaleX), h = (int)Math.Round((double.IsNaN(Height) ? ActualHeight : Height) * dpi.DpiScaleY);
		// The code line sits exactly on the caret line (like an inline composition), so the bar lands where the native bar does.
		int x = (int)anchor.Left, y = (int)anchor.Bottom;
		var work = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(x, (int)anchor.Top)).WorkingArea;
		int gap = (int)Math.Round(16 * VisualTreeHelper.GetDpi(this).DpiScaleY);
		if (Expanded) y = (int)anchor.Top - gap - h;   // the expanded grid opens upward, above the caret line
		if (y + h > work.Bottom) y = (int)anchor.Top - h - gap;
		x -= (int)Math.Round(10 * dpi.DpiScaleX);
        y += (int)Math.Round((y < anchor.Top ? 10 : -10) * dpi.DpiScaleY);
        if (y < work.Top) y = work.Top;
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
		InputText.Foreground = dark ? Gray(230) : Gray(40);
		PanelFrame.BorderBrush = dark ? Gray(68) : Gray(217);
		normal.Color = (dark ? Brushes.WhiteSmoke : Gray(40)).Color;
		muted.Color = (dark ? Brushes.Silver : Gray(128)).Color;
		InputText.Foreground = normal;
		HelpText.Foreground = dark ? Gray(213) : Gray(51);
		PageText.Foreground = muted;
		PrevBtn.Background = NextBtn.Background = dark ? Gray(55) : Brushes.White;
		PrevBtn.BorderBrush = NextBtn.BorderBrush = dark ? Gray(72) : Gray(220);
		PrevBtn.Foreground = NextBtn.Foreground = normal;
	}

	public static Style Selection { get; set; } = new Style(Color.FromHex("#EEEEEE"), Color.FromHex("#141414"));
	static byte Darken(int channel) => (byte)Math.Round(channel * 0.70);

	// compact: one row of up to 9, first item selected. expanded: native-style 3-column grid, the selected row
	// (numbered 1-3) sits where the compact bar was and up to two rows are shown above and below it.
	internal int CompactCount(List<string> candidates, int start) {
        double used = 0;
        int count = 0;
        var label = new TextBlock { FontFamily = FontFamily, FontSize = 15 };
        while (count < 9 && start + count < candidates.Count) {
            label.Text = (count + 1).ToString() + candidates[start + count];
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double width = label.DesiredSize.Width + 20;
            if (count > 0 && used + width > 390) break;
            used += width;
            count++;
        }
        return Math.Max(1, count);
    }
    int firstVisibleRow;
    public void Render(string code, List<string> candidates, int page, int pageSize, string? help, bool expanded = false, int selected = 0) {
		if (!expanded || !Expanded || selected == 0) firstVisibleRow = 0;
        Expanded = expanded;
		var selBrush = new SolidColorBrush(Selection.Bg.ToMedia());
		var ink = new SolidColorBrush(Selection.Text.ToMedia());
		Candidates = candidates; Page = page;
		bool hasList = candidates.Count > 0;
        PanelFrame.MinWidth = hasList ? 476 : 0;
		HelpText.Visibility = hasList ? Visibility.Collapsed : Visibility.Visible;
		HelpText.Text = code.Length == 0 ? "笔画 h 横 s 竖 p 撇 n 捺 z 折；拆字输入部件拼音；uu 查符号。空格或数字选字，+ 展开，- 收回，Esc 关闭。" : help ?? "";
		ExpanderHost.Visibility = expanded && hasList ? Visibility.Visible : Visibility.Collapsed;
		ScrollBar.Visibility = expanded && hasList && (candidates.Count + 5) / 6 > 5 ? Visibility.Visible : Visibility.Collapsed;
		Grid.Visibility = !expanded && hasList ? Visibility.Visible : Visibility.Collapsed;
		PrevBtn.Visibility = NextBtn.Visibility = PageText.Visibility = Visibility.Collapsed;
		ExpandBtn.Visibility = Visibility.Collapsed; ExpandBtn.Content = expanded ? "−" : "+";
		PageText.Text = "";
		Grid.Children.Clear(); Expander.Children.Clear();
		if (!hasList) return;
		if (!expanded) {
			var pageItems = candidates.Skip(page).Take(pageSize).ToList();
			for (int i = 0; i < pageItems.Count; i++) {
				bool sel = page + i == selected;
				var sp = new StackPanel { Orientation = Orientation.Horizontal };
				sp.Children.Add(new TextBlock { Text = (i + 1).ToString(), FontSize = 15, Foreground = sel ? ink : muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
				sp.Children.Add(new TextBlock { Text = pageItems[i], FontSize = 15, Foreground = sel ? ink : normal, VerticalAlignment = VerticalAlignment.Center });
				Grid.Children.Add(new Border { Child = sp, Height = 26, Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(0, 3, 1, 3), CornerRadius = new CornerRadius(6), Background = sel ? selBrush : Brushes.Transparent });
			}
			return;
		}
		// Native expanded grid: 6 columns, 4 visible rows, numbers on the selected row, one row of context above it.
		const int Cols = 6, VisibleRows = 5;
		int row = selected / Cols, rows = (candidates.Count + Cols - 1) / Cols;
		firstVisibleRow = Math.Clamp(firstVisibleRow, Math.Max(0, row - VisibleRows + 1), Math.Min(row, Math.Max(0, rows - VisibleRows)));
        int first = firstVisibleRow;
        double track = 34.0 * VisibleRows - 12;
        ScrollBar.Height = Math.Max(16, track * Math.Min(1, (double)VisibleRows / rows));
        ScrollBar.Margin = new Thickness(0, 6 + (track - ScrollBar.Height) * first / Math.Max(1, rows - VisibleRows), 0, 0);
		for (int r = first; r < Math.Min(rows, first + VisibleRows); r++) {
			for (int c = 0; c < Cols; c++) {
				int i = r * Cols + c;
				var sp = new StackPanel { Orientation = Orientation.Horizontal };
				if (i < candidates.Count) {
					sp.Children.Add(new TextBlock { Text = r == row ? (c + 1).ToString() : " ", FontSize = 14, Foreground = i == selected ? ink : muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 1, 0), Width = 9 });
					sp.Children.Add(new TextBlock { Text = candidates[i], FontSize = 15, Foreground = i == selected ? ink : normal, VerticalAlignment = VerticalAlignment.Center });
				}
				var cell = new Border { Child = sp, Height = 26, Padding = new Thickness(5, 0, 2, 0), Margin = new Thickness(1, 4, 3, 4), CornerRadius = new CornerRadius(6), Background = i == selected ? selBrush : Brushes.Transparent };
                var rowEnd = c == Cols - 1 ? 16 : 0;
                Expander.Children.Add(new Border { Margin = new Thickness(0, 0, -rowEnd, 0), Padding = new Thickness(0, 0, rowEnd, 0), Child = cell, BorderBrush = darkTheme == true ? PanelFrame.BorderBrush : Brushes.Gainsboro, BorderThickness = new Thickness(0, 0, 0, r + 1 < Math.Min(rows, first + VisibleRows) ? 0.65 : 0), Height = 34 });
			}
		}
	}
	public bool Expanded { get; private set; }
	public void SetExpanded(bool v) => Expanded = v;
	public event Action? ExpandRequested;
	void ExpandClick(object sender, RoutedEventArgs e) => ExpandRequested?.Invoke();
	void PrevClick(object sender, RoutedEventArgs e) => PageBy(-1);
	void NextClick(object sender, RoutedEventArgs e) => PageBy(1);
	public event Action<int>? PageRequested;
	void PageBy(int d) => PageRequested?.Invoke(d);
	public void TurnPage(int d) => PageRequested?.Invoke(d);
}
