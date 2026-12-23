using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WeTypeStyle;

// Full-screen transparent layer: move to sample, click to pick, Esc to cancel.
static class EyedropperOverlay {
	[DllImport("user32")] static extern bool SetProcessDpiAwarenessContext(IntPtr mode);
	[DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
	[DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
	[DllImport("gdi32")] static extern uint GetPixel(IntPtr dc, int x, int y);

	public static System.Windows.Media.Color? Pick() {
		SetProcessDpiAwarenessContext((IntPtr)(-4));
		var layer = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(1, 0, 0, 0)), Topmost = true, Cursor = Cursors.Cross, ShowInTaskbar = false, WindowState = WindowState.Maximized, ShowActivated = true };
		var ring = new Ellipse { Width = 36, Height = 36, Stroke = Brushes.White, StrokeThickness = 3, IsHitTestVisible = false };
		var label = new System.Windows.Controls.TextBlock { Text = "点击取色 · Esc 取消", Foreground = Brushes.White, Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(200, 0, 0, 0)), Padding = new Thickness(8, 4, 8, 4), FontSize = 12, IsHitTestVisible = false };
		var canvas = new System.Windows.Controls.Canvas();
		canvas.Children.Add(ring); canvas.Children.Add(label);
		layer.Content = canvas;
		System.Windows.Media.Color? result = null;

		System.Windows.Media.Color Sample(Point p) {
			var t = PresentationSource.FromVisual(canvas).CompositionTarget.TransformToDevice;
			p = t.Transform(p);
			var dc = GetDC(IntPtr.Zero);
			try { uint v = GetPixel(dc, (int)p.X, (int)p.Y); return System.Windows.Media.Color.FromRgb((byte)(v & 0xff), (byte)(v >> 8 & 0xff), (byte)(v >> 16 & 0xff)); }
			finally { ReleaseDC(IntPtr.Zero, dc); }
		}
		canvas.MouseMove += (_, e) => {
			var p = e.GetPosition(canvas); var c = Sample(p);
			System.Windows.Controls.Canvas.SetLeft(ring, p.X - 18); System.Windows.Controls.Canvas.SetTop(ring, p.Y - 18);
			ring.Fill = new SolidColorBrush(c);
			System.Windows.Controls.Canvas.SetLeft(label, p.X + 24); System.Windows.Controls.Canvas.SetTop(label, p.Y - 14);
			label.Text = "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2") + "   点击取色 · Esc 取消";
		};
		canvas.MouseLeftButtonDown += (_, e) => { result = Sample(e.GetPosition(canvas)); layer.Close(); };
		layer.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) layer.Close(); };
		layer.Loaded += (_, _) => { Mouse.OverrideCursor = Cursors.None; };
		layer.Closed += (_, _) => Mouse.OverrideCursor = null;
		layer.ShowDialog();
		return result;
	}
}
