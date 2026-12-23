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
		SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW); };
	}

	public void ShowAt(System.Windows.Point caret, int screenW, int screenH) {
		double x = caret.X, y = caret.Y + 4;
		if (x + Width > screenW - 8) x = screenW - Width - 8;
		if (y + 260 > screenH - 8) y = caret.Y - 260;
		Left = System.Math.Max(8, x); Top = System.Math.Max(8, y);
		Show();
	}

	public void Render(string code, List<string> candidates, int page, int pageSize, string? help) {
		InputText.Text = code.Length == 3 && code[0] == 'u' && UData.Symbols.ContainsKey(code[1..]) ? "uu'" + code[1..] : "u" + code; Candidates = candidates; Page = page;
		bool hasList = candidates.Count > 0;
		HelpText.Visibility = hasList ? Visibility.Collapsed : Visibility.Visible;
		HelpText.Text = help ?? "";
		Grid.Visibility = hasList ? Visibility.Visible : Visibility.Collapsed;
		Grid.Children.Clear();
		var pageItems = candidates.Skip(page * pageSize).Take(pageSize).ToList();
		for (int i = 0; i < pageSize; i++) {
			var cell = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(2), Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF7, 0xF7, 0xF7)) };
			var sp = new StackPanel { Orientation = Orientation.Horizontal };
			if (i < pageItems.Count) {
				sp.Children.Add(new TextBlock { Text = (i + 1).ToString(), FontSize = 12, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8A, 0x8F, 0x98)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
				sp.Children.Add(new TextBlock { Text = pageItems[i], TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 61, FontSize = 20, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1B, 0x1F, 0x24)), VerticalAlignment = VerticalAlignment.Center });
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
