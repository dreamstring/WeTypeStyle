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
	public sealed record Settings(bool OnU = true, bool Hotkey = false);
	public static Settings Current = new();
	static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WeTypeStyle", "umode.json");
	public static void LoadSettings() { try { if (File.Exists(SettingsPath)) Current = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath)) ?? Current; } catch { } }
	public static void SaveSettings() { try { Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!); File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Current)); } catch { } }

	static UData? data; static UPopup? popup; static IntPtr hook; static HookProc keep;
	static bool chinese = true, shiftAlone, composing, replay, ignoreReplayedU; static DateTime lastKey = DateTime.MinValue;
	static string code = ""; static List<string> cands = new(); static int page = 0; static string? help;
	const int PageSize = 9;
	public static bool Open => popup != null && popup.IsVisible;
	public static bool DataReady => data?.Ready == true;
	public static event Action? StatusChanged;
	static string LogPath => Path.Combine(Path.GetTempPath(), "wetypestyle-u.log");
	static void Log(string s) { try { File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss ") + s + "\n"); } catch { } }

	[DllImport("user32")] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
	[DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr h);
	[DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
	[DllImport("kernel32")] static extern IntPtr GetModuleHandle(string name);
	[DllImport("user32")] static extern IntPtr GetForegroundWindow();
	[DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
	[DllImport("user32")] static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
	[DllImport("user32")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
	[DllImport("user32")] static extern bool GetCursorPos(out POINT p);
	[DllImport("user32")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
	[DllImport("user32")] static extern short GetKeyState(int vk);
	delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
	[StructLayout(LayoutKind.Sequential)] struct KBDLL { public uint vk, scan, flags, time; public IntPtr extra; }
	[StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
	[StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
	[StructLayout(LayoutKind.Sequential)] struct GUITHREADINFO { public int cbSize, flags; public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret; public RECT rcCaret; }
	[StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
	[StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, flags, time; public IntPtr extra; }
	[StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
	[StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }

	public static void Start() {
		LoadSettings();
		Task.Run(() => { try { var d = UData.Load(); data = d; Log("data ready"); Application.Current.Dispatcher.BeginInvoke(() => StatusChanged?.Invoke()); } catch (Exception e) { Log("data " + e.Message); } });
		popup = new UPopup();
		popup.PageRequested += d => { if (!Open) return; int pages = (cands.Count + PageSize - 1) / PageSize; int p = Math.Clamp(page + d, 0, Math.Max(0, pages - 1)); if (p != page) { page = p; popup.Render(code, cands, page, PageSize, help); } };
		keep = Hook; hook = SetWindowsHookEx(13, keep, GetModuleHandle(null), 0);
		Log("hook=" + (hook != IntPtr.Zero) + " onU=" + Current.OnU + " hotkey=" + Current.Hotkey);
	}
	public static void Stop() { try { if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook); } catch { } }
	public static void OpenForTest() { if (!Open && popup != null) OpenPanel(replayU: false); }

	static bool IsDown(KBDLL k) => (k.flags & 0x80) == 0;
	static bool CtrlDown => (GetKeyState(0x11) & 0x80) != 0;
	static bool AltDown => (GetKeyState(0x12) & 0x80) != 0;
	static bool ShiftDown => (GetKeyState(0x10) & 0x80) != 0;
	static bool IsLetter(uint vk) => vk >= 'A' && vk <= 'Z';
	static bool IsDigit(uint vk) => vk >= '0' && vk <= '9';
	static bool IsCommit(uint vk) => vk == 0x20 || vk == 0x0D || vk == 0x1B || IsDigit(vk);

	static IntPtr Hook(int nCode, IntPtr w, IntPtr l) {
		if (nCode < 0) return CallNextHookEx(IntPtr.Zero, nCode, w, l);
		int msg = w.ToInt32(); if (msg != 0x100 && msg != 0x101 && msg != 0x104 && msg != 0x105) return CallNextHookEx(IntPtr.Zero, nCode, w, l);
		var k = Marshal.PtrToStructure<KBDLL>(l); bool down = IsDown(k);
		try {
			if (Open) { if (HandleOpen(k, down)) return (IntPtr)1; return CallNextHookEx(IntPtr.Zero, nCode, w, l); }
			// Track the IME's Chinese/English toggle (a lone Shift tap) and Caps Lock.
			if (k.vk == 0x10) { if (down) shiftAlone = true; else { if (shiftAlone) chinese = !chinese; shiftAlone = false; } return CallNextHookEx(IntPtr.Zero, nCode, w, l); }
			if (k.vk == 0x14 && down) chinese = false;
			if (down && !IsLetter(k.vk)) shiftAlone = false;
			bool fresh = !composing || (DateTime.Now - lastKey).TotalSeconds > 4;   // judged before this key joins a composition
			if (down) {
				if (IsLetter(k.vk)) { composing = true; lastKey = DateTime.Now; }
				else if (IsCommit(k.vk) || k.vk == 0x08 || k.vk == 0x09 || (k.vk >= 0xBA && k.vk <= 0xE2)) { composing = false; lastKey = DateTime.Now; }
			}
			if (down && Current.Hotkey && k.vk == 'U' && CtrlDown && ShiftDown && !AltDown) { OpenPanel(replayU: false); return (IntPtr)1; }
			if (down && k.vk == 'U' && ignoreReplayedU) { ignoreReplayedU = false; return CallNextHookEx(IntPtr.Zero, nCode, w, l); }   // our own replay must reach the IME
			if (down && Current.OnU && k.vk == 'U' && !CtrlDown && !AltDown && !ShiftDown && chinese && fresh && DataReady) { OpenPanel(replayU: true); return (IntPtr)1; }
		} catch (Exception e) { Log("hook " + e.Message); }
		return CallNextHookEx(IntPtr.Zero, nCode, w, l);
	}

	static void OpenPanel(bool replayU) {
		code = ""; cands = new(); page = 0; help = UData.Help; replay = replayU;
		var p = CaretPoint(GetForegroundWindow());
		var screen = SystemParameters.WorkArea;
		double scale = Application.Current.MainWindow != null ? VisualTreeHelper.GetDpi(Application.Current.MainWindow).DpiScaleX : 1.0;
		popup!.ShowAt(new Point(p.X / scale, p.Y / scale), (int)screen.Right, (int)screen.Bottom);
		popup.Render(code, cands, 0, PageSize, help); StatusChanged?.Invoke();
		Log("open replay=" + replayU);
	}
	static Point CaretPoint(IntPtr fg) {
		GetWindowThreadProcessId(fg, out _);
		var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
		if (GetGUIThreadInfo(GetWindowThreadProcessId(fg, out _), ref info) && info.hwndCaret != IntPtr.Zero && (info.rcCaret.R - info.rcCaret.L > 0 || info.rcCaret.B - info.rcCaret.T > 0)) {
			var pt = new POINT { X = info.rcCaret.L, Y = info.rcCaret.B }; if (ClientToScreen(info.hwndCaret, ref pt)) return new Point(pt.X, pt.Y);
		}
		if (GetCursorPos(out var c)) return new Point(c.X, c.Y + 18);
		return new Point(200, 200);
	}

	static bool HandleOpen(KBDLL k, bool down) {
		if (!down) return true; // swallow key-ups while open so the app never sees half a sequence
		if (k.vk == 0x1B) { Close(code.Length == 0 && replay); return true; }
		if (k.vk == 0x08) { if (code.Length == 0) { Close(replay); return true; } code = code[..^1]; Update(); return true; }
		if (k.vk == 0x20) { if (cands.Count > 0) Commit(cands[Math.Min(cands.Count - 1, page * PageSize)]); else Close(code.Length == 0 && replay); return true; }
		if (k.vk == 0x0D) { if (cands.Count > 0) Commit(cands[page * PageSize]); else Close(false); return true; }
		if (IsDigit(k.vk)) { int i = page * PageSize + (int)k.vk - '0' - 1; if (i >= page * PageSize && i < cands.Count) Commit(cands[i]); return true; }
		if (k.vk == 0x21 || k.vk == 0xBD) { popup!.TurnPage(-1); return true; }
		if (k.vk == 0x22 || k.vk == 0xBB) { popup!.TurnPage(1); return true; }
		if (IsLetter(k.vk) && !CtrlDown && !AltDown) { if (code.Length < 32) { code += (char)('a' + k.vk - 'A'); Update(); } return true; }
		Close(false); return false;
	}
	static void Update() {
		page = 0; help = null;
		if (code == "uu") { cands = new(); help = "符号模式：uudw 单位 · uuxh 序号 · uuts 特殊 · uubd 标点 · uujh 几何 · uusz 数字 · uuzm 字母"; }
		else if (code.StartsWith("uu") && code.Length >= 4 && UData.Symbols.TryGetValue(code.Substring(2, 2), out var sym)) { cands = sym.Chars.Select(c => c.ToString()).ToList(); }
		else if (code.StartsWith("uu")) { cands = new(); help = "没有这个符号类别。可用：uudw 单位 · uuxh 序号 · uuts 特殊 · uubd 标点 · uujh 几何 · uusz 数字 · uuzm 字母"; }
		else if (code.Length == 0) { cands = new(); help = UData.Help; }
		else if (data != null) cands = data.Query(code, out _);
		popup!.Render(code, cands, page, PageSize, help);
		Log("update " + code + " -> " + cands.Count);
	}
	static void Commit(string s) { popup!.Hide(); composing = false; StatusChanged?.Invoke(); SendUnicode(s); Log("commit " + s); }
	static void Close(bool replayU) { popup!.Hide(); composing = false; StatusChanged?.Invoke(); if (replayU) SendKey((ushort)'U'); Log("close replay=" + replayU); }

	static void SendUnicode(string s) {
		var inputs = new List<INPUT>();
		foreach (char c in s) { inputs.Add(new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { scan = c, flags = 0x04 } } }); inputs.Add(new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { scan = c, flags = 0x06 } } }); }
		SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
	}
	static void SendKey(ushort vk) {
		ignoreReplayedU = vk == 'U';
		var inputs = new[] { new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { vk = vk } } }, new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { vk = vk, flags = 0x02 } } } };
		SendInput(2, inputs, Marshal.SizeOf<INPUT>());
	}
}
