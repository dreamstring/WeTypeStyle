using System.Runtime.InteropServices;

namespace WeTypeStyle;

// TSF UI-less sink on the panel's own UI thread: reads WeType's candidate list and asks the IME
// not to draw its native bar while the test box is focused. Selection and commit stay with WeType.
[ComImport, Guid("3e90ade3-7594-4cb0-bb58-69628f5f458c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ITfThreadMgr {
	void Activate(out int id); void Deactivate(); void CreateDocumentMgr(); void EnumDocumentMgrs(); void GetFocus(); void SetFocus();
	void AssociateFocus(); void IsThreadFocus(); void GetFunctionProvider(); void EnumFunctionProviders(); void GetGlobalCompartment(); void ActivateEx(out int id, int flags);
}
[ComImport, Guid("4ea48a35-60ae-446f-8fd6-e6a8d82459f7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ITfSource { void Advise(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] object obj, out int cookie); void Unadvise(int cookie); }
[ComImport, Guid("ea1ea135-19df-11d7-a6d2-00065b84435c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ITfUIElementMgr { void BeginUIElement(int id, ref int show); void UpdateUIElement(int id); void EndUIElement(int id); void GetUIElement(int id, [MarshalAs(UnmanagedType.IUnknown)] out object el); }
[ComVisible(true), Guid("ea1ea136-19df-11d7-a6d2-00065b84435c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface ITfUIElementSink { void BeginUIElement(int id, ref int show); void UpdateUIElement(int id); void EndUIElement(int id); }
[ComImport, Guid("ea1ea138-19df-11d7-a6d2-00065b84435c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ITfCandidateListUIElement {
	void GetDescription(); void GetGUID(); void Show(); void IsShown(); void GetUpdatedFlags(); void GetDocumentMgr();
	void GetCount(out int n); void GetSelection(out int i); void GetString(int i, [MarshalAs(UnmanagedType.BStr)] out string s);
}

public sealed class TsfCandidateInput : ITfUIElementSink, IDisposable {
	ITfThreadMgr? manager; ITfSource? source; ITfUIElementMgr? elements; int cookie = -1, active = -1;
	public Func<bool>? Ready { get; set; }
	public Action<string[], int>? Display { get; set; }

	public void Start() {
		var type = Type.GetTypeFromCLSID(new Guid("529a9e6b-6587-4f23-ab9e-9c7d683e3c50"));
		if (type == null) return;
		manager = (ITfThreadMgr)Activator.CreateInstance(type)!;
		manager.Activate(out _);
		source = (ITfSource)manager; elements = (ITfUIElementMgr)manager;
		var iid = typeof(ITfUIElementSink).GUID;
		source.Advise(ref iid, this, out cookie);
	}
	public void BeginUIElement(int id, ref int show) {
		try {
			if (Ready == null || !Ready()) return;
			elements!.GetUIElement(id, out var o);
			if (o is not ITfCandidateListUIElement list) return;
			list.GetCount(out var initial);
			if (initial == 0) { show = 1; return; }   // V-mode and other panels start with an empty list: leave them native
			active = id; Read(list); show = 0;
		} catch { active = -1; show = 1; }
	}
	void Read(ITfCandidateListUIElement list) {
		list.GetCount(out var n); list.GetSelection(out var index);
		if (n < 0 || n > 10000) throw new InvalidOperationException();
		var start = Math.Max(0, Math.Min(n - 9, index - 5));
		var words = new string[Math.Min(9, n)];
		for (int i = 0; i < words.Length; i++) list.GetString(start + i, out words[i]);
		Display?.Invoke(words, index - start);
	}
	public void UpdateUIElement(int id) {
		if (id != active) return;
		try { elements!.GetUIElement(id, out var o); Read((ITfCandidateListUIElement)o); } catch { EndUIElement(id); }
	}
	public void EndUIElement(int id) { if (id != active) return; active = -1; Display?.Invoke(Array.Empty<string>(), 0); }
	public void Dispose() {
		if (cookie != -1) { try { source!.Unadvise(cookie); } catch { } cookie = -1; }
		if (manager != null) { try { manager.Deactivate(); } catch { } manager = null; }
	}
}
