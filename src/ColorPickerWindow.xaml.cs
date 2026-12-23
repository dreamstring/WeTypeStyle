using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace WeTypeStyle;

public partial class ColorPickerWindow : Window {
	readonly System.Windows.Media.Color original;
	double hue, sat, val;
	bool syncingHsl;
	public System.Windows.Media.Color? Result { get; private set; }
	public event Action<System.Windows.Media.Color>? ColorChanged;

	public ColorPickerWindow(System.Windows.Media.Color start) {
		InitializeComponent();
		Icon = App.IconSource;
		original = start;
		OldSwatch.Background = new SolidColorBrush(start);
		var (h, s, v) = Hsv.FromRgb(start);
		SetHsv(h, s, v);
	}

	void SetHsv(double h, double s, double v) {
		hue = (h % 360 + 360) % 360; sat = Math.Clamp(s, 0, 1); val = Math.Clamp(v, 0, 1);
		var c = Hsv.ToRgb(hue, sat, val);
		SvCanvas.Background = new SolidColorBrush(Hsv.ToRgb(hue, 1, 1));
		NewSwatch.Background = new SolidColorBrush(c);
		System.Windows.Controls.Canvas.SetLeft(SvCursor, sat * 272 - 7); System.Windows.Controls.Canvas.SetTop(SvCursor, (1 - val) * 180 - 7);
		System.Windows.Controls.Canvas.SetLeft(HueCursor, hue / 360 * 266);
		var hex = "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
		if (HexBox.Text != hex) HexBox.Text = hex;
		var (hh2, s2, l) = Hsl.FromRgb(c);
		syncingHsl = true;
		HBox.Text = ((int)Math.Round(hh2)).ToString(); SBox.Text = ((int)Math.Round(s2 * 100)).ToString(); LBox.Text = ((int)Math.Round(l * 100)).ToString();
		syncingHsl = false;
		ColorChanged?.Invoke(c);
	}

	void SvDown(object sender, MouseButtonEventArgs e) { UpdateFromSv(e.GetPosition(SvCanvas)); }
	void SvMove(object sender, MouseEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) UpdateFromSv(e.GetPosition(SvCanvas)); }
	void UpdateFromSv(Point p) { SetHsv(hue, p.X / 272, 1 - p.Y / 180); }
	void HueDown(object sender, MouseButtonEventArgs e) { UpdateFromHue(e.GetPosition(HueBar)); }
	void HueMove(object sender, MouseEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) UpdateFromHue(e.GetPosition(HueBar)); }
	void UpdateFromHue(Point p) { SetHsv(p.X / 272 * 360, sat, val); }

	void HexChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) {
		if (HexBox.Text.Length != 7) return;
		try {
			var c = (System.Windows.Media.Color)ColorConverter.ConvertFromString(HexBox.Text);
			var (h, s, v) = Hsv.FromRgb(c); SetHsv(h, s, v);
		} catch { }
	}

	void PickClick(object sender, RoutedEventArgs e) {
		Hide();
		var picked = EyedropperOverlay.Pick();
		Show(); Activate();
		if (picked is { } c) { var (h, s, v) = Hsv.FromRgb(c); SetHsv(h, s, v); }
	}
	void HslChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) {
		if (syncingHsl) return;
		if (!double.TryParse(HBox.Text, out var h) || !double.TryParse(SBox.Text, out var s) || !double.TryParse(LBox.Text, out var l)) return;
		var c = Hsl.ToRgb(h, Math.Clamp(s, 0, 100) / 100, Math.Clamp(l, 0, 100) / 100);
		NewSwatch.Background = new SolidColorBrush(c);
		var (hh, ss, vv) = Hsv.FromRgb(c); SetHsv(hh, ss, vv);
	}
	void OkClick(object sender, RoutedEventArgs e) { Result = ((SolidColorBrush)NewSwatch.Background).Color; DialogResult = true; }
	void CancelClick(object sender, RoutedEventArgs e) { DialogResult = false; }
}

static class Hsv {
	public static System.Windows.Media.Color ToRgb(double h, double s, double v) {
		h = ((h % 360) + 360) % 360;
		int i = (int)(h / 60) % 6;
		double f = h / 60 - Math.Floor(h / 60), p = v * (1 - s), q = v * (1 - f * s), t = v * (1 - (1 - f) * s);
		var (r, g, b) = i switch { 0 => (v, t, p), 1 => (q, v, p), 2 => (p, v, t), 3 => (p, q, v), 4 => (t, p, v), _ => (v, p, q) };
		return System.Windows.Media.Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
	}
	public static (double h, double s, double v) FromRgb(System.Windows.Media.Color c) {
		double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
		double h = 0;
		if (d > 0) h = max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
		if (h < 0) h += 360;
		return (h, max == 0 ? 0 : d / max, max);
	}
}

static class Hsl {
	public static System.Windows.Media.Color ToRgb(double h, double s, double l) {
		h = ((h % 360) + 360) % 360;
		double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
		int i = (int)(h / 60);
		var (r, g, b) = i switch { 0 => (c, x, 0.0), 1 => (x, c, 0.0), 2 => (0.0, c, x), 3 => (0.0, x, c), 4 => (x, 0.0, c), _ => (c, 0.0, x) };
		return System.Windows.Media.Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
	}
	public static (double h, double s, double l) FromRgb(System.Windows.Media.Color col) {
		double r = col.R / 255.0, g = col.G / 255.0, b = col.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, d = max - min;
		if (d == 0) return (0, 0, l);
		double s = l > 0.5 ? d / (2 - max - min) : d / (max + min), h = max == r ? ((g - b) / d + (g < b ? 6 : 0)) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
		return (h * 60, s, l);
	}
}
