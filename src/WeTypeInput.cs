using System.Runtime.InteropServices;

namespace WeTypeStyle;

// The TSF profile identifies the input method. Its Chinese/English switch belongs to
// the focused application's IME window, not to this panel's TSF thread manager.
internal sealed class WeTypeInput {
	static readonly Guid KeyboardCategory = new("34745c63-b2f0-4784-8b67-5e12c8701a31");
	static readonly Guid WeTypeTip = new("86598fb9-66a2-463e-b9c2-aeb906d477ad");
	const ushort ChinesePRC = 0x0804;
	const uint WM_IME_CONTROL = 0x0283, IMC_GETOPENSTATUS = 0x0005;
	const uint SMTO_BLOCK = 1, SMTO_ABORTIFHUNG = 2, SMTO_ERRORONEXIT = 0x20;
	const uint TimeoutMs = 12;

	[DllImport("user32")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
	[DllImport("user32")] static extern nint GetKeyboardLayout(uint thread);
	[DllImport("user32", CharSet = CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint after, string cls, string? title);
	[DllImport("user32")] static extern bool IsWindowVisible(nint hwnd);
	[DllImport("imm32")] static extern nint ImmGetDefaultIMEWnd(nint hwnd);
	[DllImport("user32")] static extern nint SendMessageTimeoutW(nint hwnd, uint message,
		nuint wParam, nint lParam, uint flags, uint timeout, out nuint result);

	[StructLayout(LayoutKind.Sequential)]
	struct Profile {
		public uint Type;
		public ushort Language;
		public Guid ClassId, ProfileId, Category;
		public nint SubstituteLayout;
		public uint Capabilities;
		public nint Layout;
		public uint Flags;
	}
	[ComImport, Guid("71c6e74c-0f28-11d8-a82a-00065b84435c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	interface ITfInputProcessorProfileMgr {
		void ActivateProfile(); void DeactivateProfile(); void GetProfile(); void EnumProfiles();
		void ReleaseInputProcessor(); void RegisterProfile(); void UnregisterProfile();
		[PreserveSig] int GetActiveProfile(in Guid category, out Profile profile);
	}

	readonly ITfInputProcessorProfileMgr? profiles;
	public WeTypeInput() {
		// Create the COM object on the panel's STA, outside the keyboard hook.
		try {
			var type = Type.GetTypeFromCLSID(new Guid("33c53a50-f456-4884-b049-85fd643ecfed"));
			if (type != null) profiles = Activator.CreateInstance(type) as ITfInputProcessorProfileMgr;
		} catch (COMException) { }
	}

	// Some editors delegate the marked text to Windows. A composition can still be
	// visible while WeType is creating, updating or dismissing its own candidate bar.
	// This is a veto only. Don't read the text or change the host's IME windows.
	static bool HasComposition(uint thread) {
		for (nint h = FindWindowEx(0, 0, "MSCTFIME Composition", null); h != 0;
			h = FindWindowEx(0, h, "MSCTFIME Composition", null)) {
			if (GetWindowThreadProcessId(h, out _) == thread && IsWindowVisible(h)) return true;
		}
		for (nint h = FindWindowEx(0, 0, "CiceroUIWndFrame", null); h != 0;
			h = FindWindowEx(0, h, "CiceroUIWndFrame", null)) {
			if (GetWindowThreadProcessId(h, out _) == thread && IsWindowVisible(h) &&
				IsWindowVisible(FindWindowEx(h, 0, "MSCTFIME Composition", null))) return true;
		}
		return false;
	}

	public bool IsChinese(nint focus, bool starting = false) {
		uint thread = GetWindowThreadProcessId(focus, out _);
		if (thread == 0 || (ushort)GetKeyboardLayout(thread) != ChinesePRC) return false;
		if (starting && HasComposition(thread)) return false;
		nint ime = ImmGetDefaultIMEWnd(focus);
		if (ime == 0) return false;

		// WeType 3.0.4.27 reports conversion mode 1 in BOTH languages. Only a successful
		// open-status query returning 1 is affirmative. Never reuse a previous result.
		if (SendMessageTimeoutW(ime, WM_IME_CONTROL, IMC_GETOPENSTATUS, 0,
			SMTO_BLOCK | SMTO_ABORTIFHUNG | SMTO_ERRORONEXIT, TimeoutMs, out var open) == 0 || open != 1)
			return false;
		return profiles != null && profiles.GetActiveProfile(in KeyboardCategory, out var p) == 0
			&& p.Type == 1 && p.Language == ChinesePRC && p.ClassId == WeTypeTip;
	}
}
