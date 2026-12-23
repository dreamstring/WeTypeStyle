using System.Windows;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WeTypeStyle;

public partial class App : Application {
	public static ImageSource? IconSource { get; private set; }

	protected override void OnStartup(StartupEventArgs e) {
		base.OnStartup(e);
		try {
			using var s = typeof(App).Assembly.GetManifestResourceStream("WeTypeStyle.app.ico");
			if (s != null) IconSource = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
		} catch { }
		// Elevated relaunch: apply or restore a prepared renderer, then exit.
		if (e.Args.Length >= 3 && e.Args[0] is "--apply" or "--restore") {
			Environment.ExitCode = Injector.RunElevated(e.Args[0] == "--restore", e.Args[1], e.Args[2], e.Args.Length > 3 ? e.Args[3] : null);
			Shutdown();
			return;
		}
		// --shot <dir>: render the windows off-screen to PNG for documentation.
		if (e.Args.Length >= 2 && e.Args[0] == "--shot") {
			Directory.CreateDirectory(e.Args[1]);
			var main = new MainWindow();
			Snap(main, 960, 600, Path.Combine(e.Args[1], "main.png"));
			var picker = new ColorPickerWindow(System.Windows.Media.Color.FromRgb(0xEE, 0xEE, 0xEE));
			Snap(picker, 356, 336, Path.Combine(e.Args[1], "picker.png"));
			Shutdown();
			return;
		}
		new MainWindow().Show();
	}

	static void Snap(Window w, int? fixedWidth, int? fixedHeight, string path) {
		w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -10000; w.Top = -10000;
		if (fixedWidth is { } fw && fixedHeight is { } fh) { w.SizeToContent = SizeToContent.Manual; w.Width = fw; w.Height = fh; }
		w.Show();
		w.UpdateLayout();
		w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
		var content = (FrameworkElement)w.Content;
		w.Content = null;   // detach so the visual renders exactly at the arranged size
		content.Measure(new Size(fixedWidth ?? double.PositiveInfinity, fixedHeight ?? double.PositiveInfinity));
		int width = (int)Math.Ceiling(fixedWidth ?? Math.Max(content.DesiredSize.Width, w.ActualWidth)), height = (int)Math.Ceiling(fixedHeight ?? Math.Max(content.DesiredSize.Height, w.ActualHeight));
		content.Arrange(new Rect(0, 0, width, height)); content.UpdateLayout();
		var visual = new DrawingVisual();
		using (var dc = visual.RenderOpen()) {
			dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
			dc.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, width, height));
		}
		var rtb = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
		rtb.Render(visual);
		var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
		using var fs = File.Create(path); enc.Save(fs);
		w.Close();
	}
}
