using System.Runtime.InteropServices;
using System.Windows;

namespace WeTypeStyle;

internal static class CandidatePosition {
	[StructLayout(LayoutKind.Sequential)] struct Bounds { public int Left, Top, Right, Bottom; }
	[DllImport("user32")] static extern bool GetWindowRect(IntPtr hwnd, out Bounds bounds);
	[DllImport("user32")] static extern uint GetDpiForWindow(IntPtr hwnd);

	internal static Rect ForQQ(IntPtr window, Rect editor, Rect caret, bool empty) {
		var hwnd = NativeTheme.CandidateWindow;
		Rect native = Rect.Empty;
		if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out var r) && r.Right > r.Left && r.Bottom > r.Top)
			native = new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
		var dpi = GetDpiForWindow(window);
		return Resolve(editor, caret, empty, native, dpi == 0 ? 1 : dpi / 96.0);
	}

	// QQ NT may return a toolbar or emoji rectangle for an empty ProseMirror editor.
	// A hidden native bar can belong to a different application, so match both axes.
	internal static Rect Resolve(Rect editor, Rect caret, bool empty, Rect native, double scale) {
		if (editor.IsEmpty || editor.Width < 1 || editor.Height < 1) return Rect.Empty;
		bool valid = !empty && !caret.IsEmpty && caret.Height > 0 &&
			editor.Contains(new Point(caret.Left, caret.Top + caret.Height / 2));
		double x = valid ? caret.Left : editor.Left + Math.Round(20 * scale);
		double y = valid ? caret.Bottom + Math.Round(9 * scale) : editor.Top + Math.Round(33 * scale);
		if (!native.IsEmpty && Math.Abs(native.Left - x) <= 16 * scale &&
			Math.Abs(native.Top - y) <= 12 * scale) {
			x = native.Left;
			y = native.Top;
		}
		// ShowAt adds a small gap and uses the top of this rectangle for flipping.
		double top = valid ? caret.Top : editor.Top;
		return new Rect(x, top, 0, Math.Max(0, y - top - Math.Round(3 * scale)));
	}
}
