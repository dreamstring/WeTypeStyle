using System.Threading;
using System.Windows;
using System.IO;
using System.Runtime.InteropServices;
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
		// --shot <dir>: capture the real windows (with title bar) for documentation.
		if (e.Args.Length >= 2 && e.Args[0] == "--shot") {
			Directory.CreateDirectory(e.Args[1]);
			var shotMain = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = 120, Top = 120 };
			shotMain.Show();
			Idle(shotMain);
			Capture(shotMain, Path.Combine(e.Args[1], "main.png"));
			var picker = new ColorPickerWindow(System.Windows.Media.Color.FromRgb(0xEE, 0xEE, 0xEE)) { Owner = shotMain, WindowStartupLocation = WindowStartupLocation.CenterOwner };
			picker.Show();
			Idle(picker);
			Capture(picker, Path.Combine(e.Args[1], "picker.png"));
			picker.Close(); shotMain.Close();
			Shutdown();
			return;
}
		if (!FirstPanel()) return;
		ShutdownMode = ShutdownMode.OnMainWindowClose;
		UMode.LoadSettings();
		var main = new MainWindow();
		main.Show();
		UMode.Start();
		if (e.Args.Length >= 1 && e.Args[0] == "--uopen") { main.Hide(); var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) }; t.Tick += (_, _) => { if (UMode.DataReady) { t.Stop(); UMode.OpenForTest(); } }; t.Start(); }
	}

	static void Idle(Window w) => w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

	[DllImport("user32")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
	[DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out RECT r);
	[DllImport("user32")] static extern bool SetProcessDpiAwarenessContext(IntPtr m);
	[StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

	[DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
	[DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr dc, int[] bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
	[DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
	[DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
	[DllImport("gdi32")] static extern bool DeleteObject(IntPtr o);
	[DllImport("gdi32")] static extern bool GdiFlush();

	// Prints the whole window (title bar included) into a 32-bit DIB and encodes it as PNG.
	static void Capture(Window w, string path) {
		SetProcessDpiAwarenessContext((IntPtr)(-4));
		IntPtr h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
		GetWindowRect(h, out var r);
		int width = r.R - r.L, height = r.B - r.T;
		IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
		IntPtr dib = CreateDIBSection(dc, new[] { 40, width, -height, 0x200001, 0, 0, 0, 0, 0, 0 }, 0, out IntPtr bits, IntPtr.Zero, 0);
		IntPtr old = SelectObject(dc, dib);
		PrintWindow(h, dc, 2); GdiFlush();
		var pixels = new byte[width * height * 4];
		System.Runtime.InteropServices.Marshal.Copy(bits, pixels, 0, pixels.Length);
		var wb = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
		wb.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
		var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(wb));
		using var fs = File.Create(path); enc.Save(fs);
		SelectObject(dc, old); DeleteObject(dib); DeleteDC(dc);
	}}
