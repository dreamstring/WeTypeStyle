using System.Threading;
using System.Windows;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WeTypeStyle;

public partial class App : Application {
	public static ImageSource? IconSource { get; private set; }

	EventWaitHandle? showPanel;
	RegisteredWaitHandle? activation;
	bool FirstPanel() {
		showPanel = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\WeTypeStyle.Panel", out bool first);
		if (!first) { showPanel.Set(); Shutdown(); return false; }
		activation = ThreadPool.RegisterWaitForSingleObject(showPanel, (_, _) => Dispatcher.BeginInvoke(() => {
			if (MainWindow is not { } window) return;
			window.Show();
			if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
			window.Activate();
		}), null, Timeout.Infinite, false);
		return true;
	}
	protected override void OnExit(ExitEventArgs e) {
		UMode.Stop();
		activation?.Unregister(null);
		showPanel?.Dispose();
		base.OnExit(e);
	}

	protected override void OnStartup(StartupEventArgs e) {
		base.OnStartup(e);
		if (e.Args.Length >= 2 && e.Args[0] == "--utest") { // --utest <out.txt> <code> [<code> ...]: offline engine check
			var d = UData.Load(); var sb = new System.Text.StringBuilder();
			foreach (var code in e.Args.Skip(2)) { var r = d.Query(code, out var more); sb.AppendLine($"{code} -> {string.Join(" ", r.Take(9))}{(more ? " …" : "")}"); }
			File.WriteAllText(e.Args[1], sb.ToString()); Shutdown(); return;
		}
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
		// --shot <dir>: render only the application controls, without the OS resize border.
		if (e.Args.Length >= 2 && e.Args[0] == "--shot") {
			Directory.CreateDirectory(e.Args[1]);
			var shotMain = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = 120, Top = 120 };
			shotMain.Show();
			WaitForFrame();
			CaptureClient(shotMain, Path.Combine(e.Args[1], "main.png"));
			var picker = new ColorPickerWindow(System.Windows.Media.Color.FromRgb(0xEE, 0xEE, 0xEE)) { Owner = shotMain, WindowStartupLocation = WindowStartupLocation.CenterOwner };
			picker.Show();
			WaitForFrame();
			CaptureClient(picker, Path.Combine(e.Args[1], "picker.png"));
			CapturePunctuation(Path.Combine(e.Args[1], "uubd.png"));
			picker.Close(); shotMain.Close();
			Shutdown();
			return;
		}
		if (!FirstPanel()) return;
		ShutdownMode = ShutdownMode.OnMainWindowClose;
		UMode.LoadSettings();
		var main = new MainWindow();
		UMode.Start();
		if (!UMode.Active || e.Args.FirstOrDefault() != "--tray") main.Show();
		if (e.Args.Length >= 1 && e.Args[0] == "--uopen") { main.Hide(); var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) }; t.Tick += (_, _) => { if (UMode.DataReady) { t.Stop(); UMode.OpenForTest(); } }; t.Start(); }
	}

	// --shot only. The dispatcher can be idle before the render thread presents the first frame.
	static void WaitForFrame() {
		var frame = new System.Windows.Threading.DispatcherFrame();
		var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
		timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
		timer.Start();
		System.Windows.Threading.Dispatcher.PushFrame(frame);
	}

	static void CaptureClient(Window window, string path) {
		window.UpdateLayout();
		var client = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
		Capture(client, client.RenderSize, path);
	}

	static void CapturePunctuation(string path) {
		const string code = "ubd";
		var candidates = UData.Load().Candidates(code, out var help);
		var popup = new UPopup();
		popup.Render(code, candidates, 0, 9, help, expanded: true, selected: candidates.IndexOf("「"));
		var view = (FrameworkElement)popup.Content;
		view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		view.Arrange(new Rect(view.DesiredSize));
		view.UpdateLayout();
		Capture(view, view.DesiredSize, path);
		popup.Close();
	}

	static void Capture(Visual view, Size size, string path) {
		const int scale = 2;
		var bitmap = new RenderTargetBitmap((int)Math.Ceiling(scale * size.Width),
			(int)Math.Ceiling(scale * size.Height), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
		bitmap.Render(view);
		var encoder = new PngBitmapEncoder();
		encoder.Frames.Add(BitmapFrame.Create(bitmap));
		using var file = File.Create(path);
		encoder.Save(file);
	}
}
