using System.Runtime.InteropServices;
using System.Drawing;

namespace WeTypeStyle;

internal static class NativeTheme {
	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	static extern IntPtr FindWindow(string className, string? title);
	[DllImport("user32.dll")]
	static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);

	internal static IntPtr CandidateWindow => FindWindow("WeType.NativeCandidate.Direct2D.v2", null);
	internal static bool? Dark { get; private set; }
	static bool busy;
	internal static async void Refresh() {
		if (busy) return;
		busy = true;
		try {
			if (await Task.Run(Sample) is bool dark) {
				Dark = dark;
				UMode.UpdateTheme(dark);
			}
		} catch { /* Retain the last known WeType theme while the renderer restarts. */ }
		finally { busy = false; }
	}

	// Only render the top padding, even when the last candidate bar is hidden.
	internal static bool? Sample() {
		var hwnd = CandidateWindow;
		if (hwnd == IntPtr.Zero) return null;
		using var strip = new Bitmap(56, 4);
		using var g = Graphics.FromImage(strip);
		g.Clear(System.Drawing.Color.Magenta);
		var dc = g.GetHdc();
		try { if (!PrintWindow(hwnd, dc, 3)) return null; }
		finally { g.ReleaseHdc(dc); }
		int light = 0, dark = 0;
		for (int x = 16; x < 56; x += 4) {
			var c = strip.GetPixel(x, 2);
			if (c.R > 190 && c.G > 190 && c.B > 190) light++;
			if (c.R is > 0 and < 115 && c.G < 115 && c.B < 115) dark++;
		}
		return light >= 6 ? false : dark >= 6 ? true : null;
	}
}
