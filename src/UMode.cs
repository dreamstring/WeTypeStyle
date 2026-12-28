using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace WeTypeStyle;

// Global U mode: a low-level keyboard hook watches for a lone "u" that starts a new composition,
// swallows it, and drives the non-activating candidate panel. The IME itself is never switched.
public static class UMode {
	public sealed record Settings(bool OnU = false, bool Hotkey = false);
	public static Settings Current = new();
	static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WeTypeStyle", "umode.json");
	public static void LoadSettings() { try { if (File.Exists(SettingsPath)) Current = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath)) ?? Current; } catch { } }
	public static bool SaveSettings() { try { Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!); File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Current)); return true; } catch { return false; } }

	static UData? data; static UPopup? popup; static IntPtr hook; static readonly HookProc keep = Hook;
	static bool chinese = true, shiftAlone, composing, replay, loading; static DateTime lastKey = DateTime.MinValue;
	static string code = ""; static List<string> cands = new(); static int page = 0; static string? help;
	static bool expanded; static int sel;
	const int Cols = 6;
	static readonly List<int> pageStarts = new() { 0 };
    static int PageStart => pageStarts[page];
    static int PageSize => popup!.CompactCount(cands, PageStart);
    static void SelectPage(int index) {
        int known = pageStarts.BinarySearch(index);
        page = known >= 0 ? known : ~known - 1;
        while (index >= PageStart + PageSize && index < cands.Count) {
            pageStarts.Add(PageStart + PageSize);
            page++;
        }
    }
	static void Redraw() => popup!.Render(code, cands, PageStart, PageSize, help, expanded, sel);
	static bool locating;
	static int session;
	public static bool Open => locating || popup?.IsVisible == true;
	static void EndPanel() {
		++session;
		locating = false;
		if (popup?.IsVisible == true) popup.Hide();
	}
	public static bool DataReady => data?.Ready == true;
	public static event Action? StatusChanged;

	[DllImport("user32")] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
	[DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr h);
	[DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
	[DllImport("kernel32")] static extern IntPtr GetModuleHandle(string? name);
	[DllImport("user32")] static extern IntPtr GetForegroundWindow();
	[DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
	[DllImport("user32")] static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
	[DllImport("user32")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
	[DllImport("user32")] static extern bool GetCursorPos(out POINT p);
	[DllImport("user32")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
	[DllImport("user32")] static extern short GetKeyState(int vk);
	[DllImport("user32")] static extern short GetAsyncKeyState(int vk);
	delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
	[StructLayout(LayoutKind.Sequential)] struct KBDLL { public uint vk, scan, flags, time; public IntPtr extra; }
	[StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
	[StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
	[StructLayout(LayoutKind.Sequential)] struct GUITHREADINFO { public int cbSize, flags; public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret; public RECT rcCaret; }
	[StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
	[StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, flags, time; public IntPtr extra; }
	[StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
	[StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }

	internal static void UpdateTheme(bool dark) => popup?.ApplyTheme(dark);
	public static bool Enabled => Current.OnU || Current.Hotkey;
	public static bool Active => hook != IntPtr.Zero && Enabled;

	public static void Start() {
		Stop();
		if (!Enabled) { StatusChanged?.Invoke(); return; }
		hook = SetWindowsHookEx(13, keep, GetModuleHandle(null), 0);
		watcher = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) }; watcher.Tick += Watch; watcher.Start();
		if (!Active) { StatusChanged?.Invoke(); return; }
		if (!DataReady && !loading) LoadData();
		if (popup == null) CreatePopup();
		StatusChanged?.Invoke();
	}
	static async void LoadData() {
		loading = true;
		try { data = await Task.Run(() => UData.Load()); }
		catch { data = null; Stop(); }
		finally { loading = false; StatusChanged?.Invoke(); }
	}
	static void CreatePopup() {
		popup = new UPopup();
		popup.ExpandRequested += () => { if (!Open) return; expanded = !expanded; if (!expanded) SelectPage(sel); Redraw(); };
		popup.PageRequested += d => { if (!Open) return; int next = d > 0 ? PageStart + PageSize : PageStart - 1; if (next < 0 || next >= cands.Count) return; SelectPage(next); sel = PageStart; Redraw(); };
	}
	public static void Stop() {
		try { watcher?.Stop(); } catch { }
		if (hook != IntPtr.Zero && UnhookWindowsHookEx(hook)) hook = IntPtr.Zero;
		EndPanel();
		composing = shiftAlone = replay = false;
		chinese = true;
		code = "";
	}
	public static void OpenForTest() { if (Active && DataReady && !Open && popup != null) OpenPanel(replayU: false); }

	// WeType shows its native candidate bar for letters only in Chinese mode. Watching it keeps the
	// Chinese/English guess in sync, so English typing never triggers U mode.
	static DateTime lastLetterAt = DateTime.MinValue;
	static System.Windows.Threading.DispatcherTimer? watcher;
	[DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string? title);
	[DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
	static void Watch(object? s, EventArgs e) {
		try {
			if (Open) return;
			IntPtr bar = FindWindow("WeType.NativeCandidate.Direct2D.v2", null);
			if (bar != IntPtr.Zero && IsWindowVisible(bar)) { chinese = true; lastLetterAt = DateTime.MinValue; return; }
			if (lastLetterAt != DateTime.MinValue && (DateTime.Now - lastLetterAt).TotalMilliseconds > 600) { chinese = false; lastLetterAt = DateTime.MinValue; }
		} catch { }
	}

	static bool IsDown(KBDLL k) => (k.flags & 0x80) == 0;
	static bool CtrlDown => (GetAsyncKeyState(0x11) & 0x8000) != 0;
	static bool AltDown => (GetAsyncKeyState(0x12) & 0x8000) != 0;
	static bool ShiftDown => (GetAsyncKeyState(0x10) & 0x8000) != 0;
	static bool IsLetter(uint vk) => vk >= 'A' && vk <= 'Z';
	static bool IsDigit(uint vk) => vk >= '0' && vk <= '9';
	static bool IsCommit(uint vk) => vk == 0x20 || vk == 0x0D || vk == 0x1B || IsDigit(vk);

	static IntPtr Hook(int nCode, IntPtr w, IntPtr l) {
		if (nCode < 0 || !Active) return CallNextHookEx(IntPtr.Zero, nCode, w, l);
		int msg = w.ToInt32(); if (msg != 0x100 && msg != 0x101 && msg != 0x104 && msg != 0x105) return CallNextHookEx(IntPtr.Zero, nCode, w, l);
		var k = Marshal.PtrToStructure<KBDLL>(l); bool down = IsDown(k);
		if ((k.flags & 0x10) != 0) return CallNextHookEx(IntPtr.Zero, nCode, w, l);
		try {
			// Let the IME see both Shift edges. Commit only on a solo release.
			if (k.vk is 0x10 or 0xA0 or 0xA1) {
				if (down) shiftAlone = !CtrlDown && !AltDown;
				else {
					if (shiftAlone) {
						chinese = !chinese;
						composing = false;
						if (Open) CommitRaw();
					}
					shiftAlone = false;
				}
				return CallNextHookEx(IntPtr.Zero, nCode, w, l);
			}
			if (down) shiftAlone = false;
			if (Open) { if (HandleOpen(k, down)) return (IntPtr)1; return CallNextHookEx(IntPtr.Zero, nCode, w, l); }
			bool fresh = !composing || (DateTime.Now - lastKey).TotalSeconds > 4;   // judged before this key joins a composition
			if (down) {
				if (IsLetter(k.vk)) { composing = true; lastKey = DateTime.Now; }
				else if (IsCommit(k.vk) || k.vk == 0x08 || k.vk == 0x09 || (k.vk >= 0xBA && k.vk <= 0xE2)) { composing = false; lastKey = DateTime.Now; }
			}
			if (down && DataReady && Current.Hotkey && k.vk == 'U' && CtrlDown && ShiftDown && !AltDown) { OpenPanel(replayU: false); return (IntPtr)1; }
		if (down && IsLetter(k.vk) && !Open) lastLetterAt = DateTime.Now;
		if (down && Current.OnU && k.vk == 'U' && !CtrlDown && !AltDown && !ShiftDown && (GetKeyState(0x14) & 1) == 0 && chinese && fresh && DataReady) { OpenPanel(replayU: true); return (IntPtr)1; }
		} catch { if (Open) Close(false); }
		return CallNextHookEx(IntPtr.Zero, nCode, w, l);
	}

	static void OpenPanel(bool replayU) {
		code = ""; cands = new(); pageStarts.Clear(); pageStarts.Add(0); page = 0; help = UData.Help; replay = replayU; typedThrough = 0;
		var fg = GetForegroundWindow();
		int id = ++session;
		expanded = false; sel = 0; page = 0;
		Redraw();
		TypeThrough("u");   // the code lives in the editor itself, exactly like a native composition
		if (CaretRect(fg) is Rect caret) popup.ShowAt(caret);
		else {
			// Buffer input without mapping a window until the final anchor is known.
			locating = true;
			LocateAccessibleCaret(fg, id);
		}
		StatusChanged?.Invoke();
	}
	static Rect? CaretRect(IntPtr fg) {
		if (Application.Current.MainWindow is { IsActive: true } &&
			System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.TextBox box) {
			var r = box.GetRectFromCharacterIndex(box.CaretIndex);
			if (!r.IsEmpty) return new Rect(box.PointToScreen(r.TopLeft), box.PointToScreen(r.BottomRight));
		}
		var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
		if (GetGUIThreadInfo(GetWindowThreadProcessId(fg, out _), ref info) && info.hwndCaret != IntPtr.Zero && info.rcCaret.B > info.rcCaret.T) {
			var pt = new POINT { X = info.rcCaret.L, Y = info.rcCaret.T };
			if (ClientToScreen(info.hwndCaret, ref pt)) return new Rect(pt.X, pt.Y, 0, info.rcCaret.B - info.rcCaret.T);
		}
		return null;
	}
	// Browser editors often expose only an accessibility selection, not a Win32 caret.
	static async void LocateAccessibleCaret(IntPtr fg, int id) {
		Rect bounds = Rect.Empty;
		try {
			var lookup = Task.Run(() => {
				var e = System.Windows.Automation.AutomationElement.FocusedElement;
				if (e == null || e.Current.IsPassword) return Rect.Empty;
				var cls = e.Current.ClassName ?? "";
				bool qq = cls.Contains("ExEditor-qq-msg-editor", StringComparison.Ordinal);
				var editor = e.Current.BoundingRectangle;
				bool empty = cls.Split(' ').Contains("is-empty");
				Rect Position(Rect caret) {
					if (qq) return CandidatePosition.ForQQ(fg, editor, caret, empty);
					if (caret.IsEmpty || (!editor.IsEmpty && !editor.IntersectsWith(caret))) return Rect.Empty;
					return caret;
				}
				if (qq && empty) return Position(Rect.Empty);
				if (!e.TryGetCurrentPattern(System.Windows.Automation.TextPattern.Pattern, out var p)) return Position(Rect.Empty);
				var range = ((System.Windows.Automation.TextPattern)p).GetSelection().FirstOrDefault();
				if (range == null) return Position(Rect.Empty);
				var rects = range.GetBoundingRectangles();
				if (rects.Length > 0 && rects[0].Height > 0) return Position(rects[0]);
				var unit = System.Windows.Automation.Text.TextUnit.Character;
				var end = System.Windows.Automation.Text.TextPatternRangeEndpoint.End;
				var start = System.Windows.Automation.Text.TextPatternRangeEndpoint.Start;
				bool previous = range.MoveEndpointByUnit(end, unit, 1) == 0;
				if (previous) range.MoveEndpointByUnit(start, unit, -1);
				rects = range.GetBoundingRectangles();
				if (rects.Length == 0) return Position(Rect.Empty);
				var r = rects[0];
				return Position(new Rect(previous ? r.Right : r.Left, r.Top, 0, r.Height));
			});
			if (await Task.WhenAny(lookup, Task.Delay(450)) == lookup) bounds = await lookup;
		} catch (Exception) { /* Unsupported accessibility provider. */ }
		if (id != session || !locating) return;
		if (fg != GetForegroundWindow()) { Close(false); return; }
		if (bounds.IsEmpty || bounds.Height <= 0) {
			if (!GetCursorPos(out var cursor)) { Close(false); return; }
			bounds = new Rect(cursor.X, cursor.Y, 0, 16);
		}
		try { popup!.ShowAt(bounds); }
		catch { Close(false); }
		finally { if (id == session) locating = false; }
	}

	static bool HandleOpen(KBDLL k, bool down) {
		if (!down) return IsLetter(k.vk) || IsDigit(k.vk);
		if (k.vk == 0x1B) { Close(false); return true; }
		if (k.vk == 0x08) { if (code.Length == 0) { Close(false); return true; } code = code[..^1]; typedThrough--; SendKey(0x08); Update(); return true; }
		int start = PageStart, count = Math.Min(PageSize, cands.Count - start);
		if (k.vk == 0x28) { if (!expanded) { expanded = true; } else sel = Math.Clamp(sel + Cols, 0, Math.Max(0, cands.Count - 1)); Redraw(); return true; }
		if (k.vk == 0x26) { if (expanded) { if (sel >= Cols) sel -= Cols; else { expanded = false; page = 0; } Redraw(); } return true; }
		if (k.vk == 0x27 || k.vk == 0x25) { int n = cands.Count; if (n > 0) { int step = k.vk == 0x27 ? 1 : -1; int next = Math.Clamp(sel + step, 0, n - 1); if (!expanded) { SelectPage(next); } sel = next; Redraw(); } return true; }
		int pick = Math.Clamp(sel, 0, Math.Max(0, cands.Count - 1));
		if (k.vk == 0x20) { if (cands.Count > 0) Commit(cands[pick]); else Close(false); return true; }
		if (k.vk == 0x0D) { if (cands.Count > 0) Commit(cands[pick]); else Close(false); return true; }
		if (IsDigit(k.vk)) { int i = (expanded ? (sel / Cols) * Cols : start) + (int)k.vk - '0' - 1; if (k.vk >= '1' && k.vk < '1' + (expanded ? Cols : count) && i < cands.Count) Commit(cands[i]); return true; }
		if (k.vk == 0xBD) { if (!expanded) return true; if (sel >= Cols) { sel -= Cols; Redraw(); } else { expanded = false; SelectPage(sel); Redraw(); } return true; }
		if (k.vk == 0xBB) { if (!expanded) { expanded = true; } else sel = Math.Clamp(sel + Cols, 0, Math.Max(0, cands.Count - 1)); Redraw(); return true; }
		if (IsLetter(k.vk) && !CtrlDown && !AltDown) { if (code.Length < 32) { var ch = (char)('a' + k.vk - 'A'); code += ch; TypeThrough(ch.ToString()); Update(); } return true; }
		Close(false); return false;
	}
	static void Update() {
		expanded = false; page = 0; sel = 0; help = null;
		pageStarts.Clear(); pageStarts.Add(0);
        cands = data!.Candidates(code, replay, out help);
		// Nothing matches after three letters: probably an English word (user, update). Hand the letters back and get out of the way.
		if (cands.Count == 0 && help == null && code.Length >= 3 && !code.StartsWith("uu")) { typedThrough = 0; Close(false); return; }   // letters are already in the editor
		Redraw();
	}
	static int typedThrough;
	static void TypeThrough(string s) { SendUnicode(s); typedThrough += s.Length; Reanchor(); }
	static void Reanchor() { try { var fg = GetForegroundWindow(); if (CaretRect(fg) is Rect r) popup!.ShowAt(r); } catch { } }
	static void EraseTyped() { for (int i = 0; i < typedThrough; i++) SendKey(0x08); typedThrough = 0; }
	static void CommitRaw() { typedThrough = 0; Close(false); }   // raw text is already in the editor
	static void CommitText(string text) {
		if (text.Length == 0) Close(false); else Commit(text);
	}
	static void Commit(string s) { EraseTyped(); EndPanel(); composing = false; StatusChanged?.Invoke(); SendUnicode(s); }
	static void Close(bool replayU) { EraseTyped(); EndPanel(); composing = false; StatusChanged?.Invoke(); }
	static void SendUnicode(string s) {
		var inputs = new List<INPUT>();
		foreach (char c in s) { inputs.Add(new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { scan = c, flags = 0x04 } } }); inputs.Add(new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { scan = c, flags = 0x06 } } }); }
		SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
	}
	static void SendKey(ushort vk) {
		var inputs = new[] { new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { vk = vk } } }, new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { vk = vk, flags = 0x02 } } } };
		SendInput(2, inputs, Marshal.SizeOf<INPUT>());
	}
}
