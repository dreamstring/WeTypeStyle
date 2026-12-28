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
	static WeTypeInput? input;
	static bool shiftAlone, automatic, loading;
	static InputTarget owner;
	static nint lastLetterWindow;
	static uint lastLetterTime;
	static uint? lastShiftUp;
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
	static readonly System.Windows.Threading.DispatcherTimer focusCheck = new() { Interval = TimeSpan.FromMilliseconds(120) };
	static int session;
	public static bool Open => locating || popup?.IsVisible == true;
	static void EndPanel() {
		++session;
		focusCheck.Stop();
		locating = false;
		typedThrough = 0;
		owner = default;
		lastLetterWindow = 0;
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

	readonly record struct InputTarget(IntPtr Window, IntPtr Focus) {
		public static InputTarget Current {
			get {
				var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
				if (!GetGUIThreadInfo(0, ref info) || info.hwndActive == IntPtr.Zero ||
					info.hwndFocus == IntPtr.Zero || (info.flags & 0x1e) != 0) return default;
				return new(info.hwndActive, info.hwndFocus);
			}
		}
		public bool IsCurrent => Window != IntPtr.Zero && this == Current;
	}

	internal static void UpdateTheme(bool dark) => popup?.ApplyTheme(dark);
	public static bool Enabled => Current.OnU || Current.Hotkey;
	public static bool Active => hook != IntPtr.Zero && Enabled;

	public static void Start() {
		Stop();
		if (!Enabled) { StatusChanged?.Invoke(); return; }
		if (Current.OnU) input = new WeTypeInput();
		hook = SetWindowsHookEx(13, keep, GetModuleHandle(null), 0);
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
		// A mouse switch to a different editor may not produce a keyboard event.
		focusCheck.Tick += (_, _) => { if (Open && !owner.IsCurrent) CommitRaw(); };
		// Prepare the hidden window before the first U, outside the keyboard callback.
		new WindowInteropHelper(popup).EnsureHandle();
		popup.ExpandRequested += () => { if (!Open) return; expanded = !expanded; if (!expanded) SelectPage(sel); Redraw(); };
		popup.PageRequested += d => { if (!Open) return; int next = d > 0 ? PageStart + PageSize : PageStart - 1; if (next < 0 || next >= cands.Count) return; SelectPage(next); sel = PageStart; Redraw(); };
	}
	public static void Stop() {
		if (hook != IntPtr.Zero && UnhookWindowsHookEx(hook)) hook = IntPtr.Zero;
		EndPanel();
		input = null;
		shiftAlone = automatic = false;
		lastShiftUp = null;
		code = "";
	}
	public static void OpenForTest() { if (Active && DataReady && !Open && popup != null) OpenPanel(InputTarget.Current, false); }

	static bool IsDown(KBDLL k) => (k.flags & 0x80) == 0;
	static bool CtrlDown => (GetAsyncKeyState(0x11) & 0x8000) != 0;
	static bool AltDown => (GetAsyncKeyState(0x12) & 0x8000) != 0;
	static bool ShiftDown => (GetAsyncKeyState(0x10) & 0x8000) != 0;
	static bool WinDown => ((GetAsyncKeyState(0x5B) | GetAsyncKeyState(0x5C)) & 0x8000) != 0;
	static bool IsLetter(uint vk) => vk >= 'A' && vk <= 'Z';
	static bool IsDigit(uint vk) => vk >= '0' && vk <= '9';

	static bool TryStart(KBDLL k) {
		if (!DataReady || AltDown || WinDown) return false;
		var target = InputTarget.Current;
		if (target == default) return false;
		if (CtrlDown || ShiftDown)
			return Current.Hotkey && CtrlDown && ShiftDown && OpenPanel(target, false);
		if (input == null || (GetKeyState(0x14) & 1) != 0) return false;

		// A queued Shift release can precede WeType updating its open status. Never wait
		// for the transition or invert a cached language; leave this key with the IME.
		if (lastShiftUp is uint shift && unchecked(k.time - shift) < 32) return false;
		// Protect "zu" even before the bar has painted, and "zh ... u" after a long pause.
		if (target.Window == lastLetterWindow && unchecked(k.time - lastLetterTime) < 250) return false;
		if (NativeTheme.CandidatesVisible || Application.Current.MainWindow is MainWindow { HasTestCandidates: true }) return false;
		return input.IsChinese(target.Focus, starting: true) && !NativeTheme.CandidatesVisible && OpenPanel(target, true);
	}

	static IntPtr Hook(int nCode, IntPtr w, IntPtr l) {
		if (nCode < 0 || !Active) return CallNextHookEx(IntPtr.Zero, nCode, w, l);
		int msg = w.ToInt32(); if (msg != 0x100 && msg != 0x101 && msg != 0x104 && msg != 0x105) return CallNextHookEx(IntPtr.Zero, nCode, w, l);
		var k = Marshal.PtrToStructure<KBDLL>(l); bool down = IsDown(k);
		if ((k.flags & 0x10) != 0) return CallNextHookEx(IntPtr.Zero, nCode, w, l);
		try {
			if (Open && !owner.IsCurrent) CommitRaw();
			if (k.vk is 0x10 or 0xA0 or 0xA1) {
				if (down) shiftAlone = !CtrlDown && !AltDown && !WinDown;
				else {
					if (shiftAlone) {
						lastShiftUp = k.time;
						lastLetterWindow = 0;
						if (Open) CommitRaw();
					}
					shiftAlone = false;
				}
				return CallNextHookEx(IntPtr.Zero, nCode, w, l);
			}
			if (down) shiftAlone = false;
			if (Open) {
				if (down && (CtrlDown || AltDown || WinDown ||
					(automatic && (input?.IsChinese(owner.Focus) != true || !owner.IsCurrent))))
					CommitRaw();
				else if (HandleOpen(k, down)) return (IntPtr)1;
			} else if (down) {
				if (k.vk == 'U' && TryStart(k)) return (IntPtr)1;
				lastShiftUp = null;
				// Ordinary letters never need an IME, focus-control or modifier query.
				lastLetterWindow = input != null && IsLetter(k.vk) ? GetForegroundWindow() : 0;
				lastLetterTime = k.time;
			}
		} catch { if (Open) CommitRaw(); }
		return CallNextHookEx(IntPtr.Zero, nCode, w, l);
	}

	static bool OpenPanel(InputTarget target, bool onU) {
		if (!target.IsCurrent) return false;
		owner = target;
		code = ""; cands = new(); pageStarts.Clear(); pageStarts.Add(0); page = 0; help = UData.Help; automatic = onU; typedThrough = 0;
		var fg = target.Window;
		int id = ++session;
		expanded = false; sel = 0; page = 0;
		Redraw();
		if (!TypeThrough("u")) return false;
		if (CaretRect(fg) is Rect caret) popup!.ShowAt(caret);
		else {
			// Buffer input without mapping a window until the final anchor is known.
			locating = true;
			LocateAccessibleCaret(fg, id);
		}
		if (Open) focusCheck.Start();
		StatusChanged?.Invoke();
		return true;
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
		if (!owner.IsCurrent) { CommitRaw(); return; }
		if (bounds.IsEmpty || bounds.Height <= 0) {
			if (!GetCursorPos(out var cursor)) { CommitRaw(); return; }
			bounds = new Rect(cursor.X, cursor.Y, 0, 16);
		}
		try { popup!.ShowAt(bounds); }
		catch { CommitRaw(); }
		finally { if (id == session) locating = false; }
	}

	static bool HandleOpen(KBDLL k, bool down) {
		if (!down) return IsLetter(k.vk) || IsDigit(k.vk);
		if (k.vk == 0x1B) { Commit(""); return true; }
		if (k.vk == 0x08) {
			if (code.Length == 0) { Commit(""); return true; }
			if (!SendUnicode("", 1)) { CommitRaw(); return false; }
			code = code[..^1]; typedThrough--; Update(); return true;
		}
		int start = PageStart, count = Math.Min(PageSize, cands.Count - start);
		if (k.vk == 0x28) { if (!expanded) { expanded = true; } else sel = Math.Clamp(sel + Cols, 0, Math.Max(0, cands.Count - 1)); Redraw(); return true; }
		if (k.vk == 0x26) { if (expanded) { if (sel >= Cols) sel -= Cols; else { expanded = false; page = 0; } Redraw(); } return true; }
		if (k.vk == 0x27 || k.vk == 0x25) { int n = cands.Count; if (n > 0) { int step = k.vk == 0x27 ? 1 : -1; int next = Math.Clamp(sel + step, 0, n - 1); if (!expanded) { SelectPage(next); } sel = next; Redraw(); } return true; }
		int pick = Math.Clamp(sel, 0, Math.Max(0, cands.Count - 1));
		if (k.vk is 0x20 or 0x0D) { if (cands.Count == 0) { CommitRaw(); return false; } Commit(cands[pick]); return true; }
		if (IsDigit(k.vk)) {
			if (cands.Count == 0) { CommitRaw(); return false; }
			int i = (expanded ? (sel / Cols) * Cols : start) + (int)k.vk - '0' - 1;
			if (k.vk >= '1' && k.vk < '1' + (expanded ? Cols : count) && i < cands.Count) Commit(cands[i]);
			return true;
		}
		if (k.vk == 0xBD) { if (!expanded) return true; if (sel >= Cols) { sel -= Cols; Redraw(); } else { expanded = false; SelectPage(sel); Redraw(); } return true; }
		if (k.vk == 0xBB) { if (!expanded) { expanded = true; } else sel = Math.Clamp(sel + Cols, 0, Math.Max(0, cands.Count - 1)); Redraw(); return true; }
		if (IsLetter(k.vk) && code.Length < 32) {
			var ch = (char)('a' + k.vk - 'A');
			if (!TypeThrough(ch.ToString())) return false;
			code += ch; Update(); return true;
		}
		CommitRaw(); return false;
	}
	static void Update() {
		expanded = false; page = 0; sel = 0; help = null;
		pageStarts.Clear(); pageStarts.Add(0);
		cands = data!.Candidates(code, out help);
		if (cands.Count == 0 && help == null) {
			// An echo of the raw text is not a dictionary match. The leading u isn't in code.
			if (automatic && code.Length >= 3 && code[0] != 'u') { CommitRaw(); return; }
			cands.Add(UData.Raw(code, automatic));
		}
		Redraw();
	}
	static int typedThrough;
	static bool TypeThrough(string s) {
		if (!owner.IsCurrent || !SendUnicode(s)) { CommitRaw(); return false; }
		typedThrough += s.Length;
		if (typedThrough > 1) Reanchor();
		return true;
	}
	static void Reanchor() { try { var fg = GetForegroundWindow(); if (CaretRect(fg) is Rect r) popup!.ShowAt(r); } catch { } }
	static void CommitRaw() { EndPanel(); StatusChanged?.Invoke(); }
	static void Commit(string text) {
		var target = owner;
		int length = typedThrough;
		// Shift selects a single opener. Never send Shift+Left and select the closer.
		string? pair = ShiftDown ? null : UData.PunctuationPair(code, text);
		EndPanel();
		if (target.IsCurrent) SendUnicode(pair ?? text, length, moveLeft: pair != null);
		StatusChanged?.Invoke();
	}
	static bool SendUnicode(string s, int erase = 0, bool moveLeft = false) {
		var inputs = new List<INPUT>();
		// Replace the code as one input batch, without crossing a switch to another editor.
		for (int i = 0; i < erase; i++) {
			inputs.Add(new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { vk = 0x08 } } });
			inputs.Add(new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { vk = 0x08, flags = 2 } } });
		}
		foreach (char c in s) { inputs.Add(new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { scan = c, flags = 0x04 } } }); inputs.Add(new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { scan = c, flags = 0x06 } } }); }
		if (moveLeft) {
			// All paired closers occupy one caret stop. Move before the next physical key.
			const ushort VK_LEFT = 0x25;
			const uint Extended = 0x01, KeyUp = 0x02;
			inputs.Add(new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { vk = VK_LEFT, flags = Extended } } });
			inputs.Add(new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { vk = VK_LEFT, flags = Extended | KeyUp } } });
		}
		return SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>()) != 0;
	}
}
