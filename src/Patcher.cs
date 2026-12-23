using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace WeTypeStyle;

public sealed record Style(Color Bg, Color Text) {
	public string BgHex => Bg.ToHex();
	public string TextHex => Text.ToHex();
}

public readonly record struct Color(int R, int G, int B) {
	public int this[int i] => i switch { 0 => R, 1 => G, _ => B };
	public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";
	public static Color FromHex(string hex) {
		hex = hex.Trim().TrimStart('#');
		if (hex.Length != 6) throw new FormatException("颜色需要是 #RRGGBB");
		return new Color(Convert.ToInt32(hex[..2], 16), Convert.ToInt32(hex[2..4], 16), Convert.ToInt32(hex[4..6], 16));
	}
}

// Rewrites the hard-coded selection colors inside wetype_renderer.exe.
// The code sites are found by byte signatures, so a new WeType build only needs the same
// drawing code shape, not the same file offsets.
public static class Patcher {
	public static readonly string VerifiedOriginalSha256 = "4DA31444EAE011893E7769545D5C66FA5DEF54F0B841087005AA64D26B1BE818"; // 3.0.4.27 x64
	public const int VerifiedTextTargetRva = 0x56c8f0;

	// Brand green (0,177,118) light / (0,168,111) dark, as the original binary stores them.
	const float OrigG = 177f / 255f, OrigB = 118f / 255f;

	sealed class Section { public int Va, VirtualSize, RawSize, Raw; }
	sealed class Pe {
		public List<Section> Sections = new();
		public int ToFile(int rva) {
			var s = Sections.FirstOrDefault(x => rva >= x.Va && rva < x.Va + Math.Max(x.VirtualSize, x.RawSize)) ?? throw new InvalidOperationException("RVA 超出节范围");
			return rva - s.Va + s.Raw;
		}
		public int ToRva(int file) {
			var s = Sections.FirstOrDefault(x => file >= x.Raw && file < x.Raw + x.RawSize) ?? throw new InvalidOperationException("文件偏移超出节范围");
			return file - s.Raw + s.Va;
		}
		public Section? SectionOf(int rva) => Sections.FirstOrDefault(x => rva >= x.Va && rva < x.Va + Math.Max(x.VirtualSize, x.RawSize));
	}

	public sealed class Site {
		public int RStore, GLight, GDark, BLight, BDark, FloatR, FloatG, FloatB, TextDisp, TextTargetRva, SlotRva;
		public int PaddingStart, PaddingEnd;
		// Our text-color block lives in the zero padding at the tail of the constant section.
		public bool IsSlot(int rva) => rva >= PaddingStart && rva < PaddingEnd;
	}

	static Pe ParsePe(byte[] b) {
		var pe = new Pe();
		int h = BitConverter.ToInt32(b, 0x3c), count = BitConverter.ToUInt16(b, h + 6), optSize = BitConverter.ToUInt16(b, h + 20), st = h + 24 + optSize;
		if (BitConverter.ToUInt16(b, h + 4) != 0x8664) throw new InvalidOperationException("只支持 x64 版本的渲染器。");
		for (int i = 0; i < count; i++) {
			int o = st + i * 40;
			pe.Sections.Add(new Section { VirtualSize = BitConverter.ToInt32(b, o + 8), Va = BitConverter.ToInt32(b, o + 12), RawSize = BitConverter.ToInt32(b, o + 16), Raw = BitConverter.ToInt32(b, o + 20) });
		}
		return pe;
	}

	static int[] FindAll(byte[] b, string pattern, int from = 0, int? max = null) {
		var tok = pattern.Split(' ').Select(t => t == "??" ? -1 : Convert.ToInt32(t, 16)).ToArray();
		var hits = new List<int>();
		int end = (max ?? b.Length) - tok.Length;
		for (int i = from; i <= end; i++) {
			int k = 0; for (; k < tok.Length; k++) if (tok[k] >= 0 && b[i + k] != tok[k]) break;
			if (k == tok.Length) { hits.Add(i); i += tok.Length - 1; }
		}
		return hits.ToArray();
	}

	static void Check(byte[] b, int offset, params int[] bytes) {
		for (int i = 0; i < bytes.Length; i++) if (bytes[i] >= 0 && b[offset + i] != bytes[i]) throw new InvalidOperationException($"偏移 0x{offset + i:X} 处内容与预期不符。");
	}

	public static Site Locate(byte[] b) {
		var pe = ParsePe(b);
		// Several functions may contain the same immediates; accept the first fully consistent set.
		// R store + light/dark G immediates + theme select + int->float conversion. Immediates are wildcards so patched files still resolve.
		const string gPat = "C7 45 ?? ?? ?? ?? ?? B8 ?? 00 00 00 41 B8 ?? 00 00 00 84 D2 41 0F 45 C0 0F 57 C0 F3 48 0F 2A C0";
		const string bPat = "B8 ?? 00 00 00 41 B8 ?? 00 00 00 41 0F 45 C0 0F 57 C0 F3 48 0F 2A C0 F3 41 0F 5E";
		const string fPat = "48 8D 54 24 ?? C7 44 24 ?? ?? ?? ?? ?? C7 44 24 ?? ?? ?? ?? ?? C7 44 24 ?? ?? ?? ?? ?? 48 8B 01 FF 50 40";
		foreach (int g in FindAll(b, gPat)) {
			int bb = FindAll(b, bPat, g, g + 0x80).FirstOrDefault(-1);
			if (bb < 0) continue;
			foreach (int fl in FindAll(b, fPat)) {
				foreach (int tx in FindAll(b, "66 0F 6F 05 ?? ?? ?? ?? 0F 11 45 ?? 48 8B 01 48 8D 55 ?? FF 50 40")) {
					int dispRva, target; Section? sec;
					try { dispRva = pe.ToRva(tx + 4); target = dispRva + 4 + BitConverter.ToInt32(b, tx + 4); sec = pe.SectionOf(target); } catch { continue; }
					if (sec == null) continue;
					int slotRva = sec.Va + ((sec.VirtualSize + 15) & ~15);
					if (slotRva + 16 > sec.Va + sec.RawSize) continue;
					return new Site {
						RStore = g + 3, GLight = g + 8, GDark = g + 14, BLight = bb + 1, BDark = bb + 7,
						FloatR = fl + 9, FloatG = fl + 17, FloatB = fl + 25, TextDisp = tx + 4, TextTargetRva = target, SlotRva = slotRva,
						PaddingStart = sec.Va + sec.VirtualSize, PaddingEnd = sec.Va + sec.RawSize
					};
				}
			}
		}
		throw new InvalidOperationException("没有在这个版本的渲染器里找到候选高亮的绘制代码，面板暂时不支持该版本。");
	}

	static bool IsZero(byte[] b, int offset, int count) { for (int i = 0; i < count; i++) if (b[offset + i] != 0) return false; return true; }

	public static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

	public static bool IsPatched(byte[] data) { try { var s = Locate(data); return s.IsSlot(ReadTextTarget(data)); } catch { return false; } }

	public static byte[] Build(byte[] original, Style style) {
		var s = Locate(original);
		var b = (byte[])original.Clone();
		void F32(int o, float v) => BitConverter.GetBytes(v).CopyTo(b, o);
		void U32(int o, uint v) => BitConverter.GetBytes(v).CopyTo(b, o);
		// Original must be unpatched: text brush still points at the white constant.
		if (s.IsSlot(ReadTextTarget(b))) throw new InvalidOperationException("这个文件已经被修改过，请先恢复原版再应用。");
		if (!IsZero(b, ParsePe(b).ToFile(s.SlotRva), 16)) throw new InvalidOperationException("没有可用的空白区域存放自定义文字颜色。");
		if (BitConverter.ToUInt32(b, s.GLight) != 177 || BitConverter.ToUInt32(b, s.GDark) != 168 || BitConverter.ToUInt32(b, s.BLight) != 118 || BitConverter.ToUInt32(b, s.BDark) != 111)
			throw new InvalidOperationException("这个渲染器的候选颜色不是腾讯原版的绿色，可能被其他工具修改过。");
		F32(s.RStore, style.Bg.R / 255f);
		U32(s.GLight, (uint)style.Bg.G); U32(s.GDark, (uint)style.Bg.G);
		U32(s.BLight, (uint)style.Bg.B); U32(s.BDark, (uint)style.Bg.B);
		F32(s.FloatR, style.Bg.R / 255f); F32(s.FloatG, style.Bg.G / 255f); F32(s.FloatB, style.Bg.B / 255f);
		var pe = ParsePe(b); int slotFile = pe.ToFile(s.SlotRva);
		F32(slotFile, style.Text.R / 255f); F32(slotFile + 4, style.Text.G / 255f); F32(slotFile + 8, style.Text.B / 255f); F32(slotFile + 12, 1f);
		U32(s.TextDisp, unchecked((uint)(s.SlotRva - (pe.ToRva(s.TextDisp) + 4))));
		return b;
	}

	public static int ReadTextTarget(byte[] data) {
		var s = Locate(data); var pe = ParsePe(data);
		return pe.ToRva(s.TextDisp) + 4 + BitConverter.ToInt32(data, s.TextDisp);
	}

	// Reads the colors back out of a patched renderer so the panel can show what is actually installed.
	public static Style? ReadStyle(byte[] data) {
		try {
			var s = Locate(data); var pe = ParsePe(data);
			float F(int o) => Math.Clamp(BitConverter.ToSingle(data, o), 0, 1);
			var bg = new Color((int)Math.Round(F(s.RStore) * 255), (int)Math.Round(F(s.FloatG) * 255), (int)Math.Round(F(s.FloatB) * 255));
			int target = ReadTextTarget(data); Color text;
			if (s.IsSlot(target)) { int f = pe.ToFile(target); text = new Color((int)Math.Round(BitConverter.ToSingle(data, f) * 255), (int)Math.Round(BitConverter.ToSingle(data, f + 4) * 255), (int)Math.Round(BitConverter.ToSingle(data, f + 8) * 255)); }
			else if (IsRgba(data, pe, target, 1, 1, 1, 1)) text = new Color(255, 255, 255);
			else if (IsRgba(data, pe, target, 0, 0, 0, 1)) text = new Color(0, 0, 0);
			else return null;
			return new Style(bg, text);
		} catch { return null; }
	}

	static bool IsRgba(byte[] b, Pe pe, int rva, params float[] v) {
		int f; try { f = pe.ToFile(rva); } catch { return false; }
		for (int i = 0; i < 4; i++) if (Math.Abs(BitConverter.ToSingle(b, f + i * 4) - v[i]) > 1e-6) return false;
		return true;
	}

	// Reverses this panel's patch to reconstruct the Tencent original.
	public static byte[]? Unpatch(byte[] data, int? whiteTextRva) {
		Site s; try { s = Locate(data); } catch { return null; }
		int target = ReadTextTarget(data);
		if (!s.IsSlot(target) || whiteTextRva is null) return null;
		var b = (byte[])data.Clone(); var pe = ParsePe(b);
		void F32(int o, float v) => BitConverter.GetBytes(v).CopyTo(b, o);
		void U32(int o, uint v) => BitConverter.GetBytes(v).CopyTo(b, o);
		F32(s.RStore, 0f); U32(s.GLight, 177); U32(s.GDark, 168); U32(s.BLight, 118); U32(s.BDark, 111);
		F32(s.FloatR, 0f); F32(s.FloatG, OrigG); F32(s.FloatB, OrigB);
		Array.Clear(b, pe.ToFile(target), 16);
		U32(s.TextDisp, unchecked((uint)(whiteTextRva.Value - (pe.ToRva(s.TextDisp) + 4))));
		return b;
	}

	public static string DescribeState(string installedSha, StateStore store) {
		if (installedSha == VerifiedOriginalSha256) return "腾讯原版";
		var s = store.Load();
		if (s != null && string.Equals(s.Hash, installedSha, StringComparison.OrdinalIgnoreCase)) return $"已定制 · 底色 {s.Style.BgHex} · 文字 {s.Style.TextHex}";
		return "已定制（由其他方式修改）";
	}
}


public sealed record SavedState(string Hash, Style Style, DateTime AppliedUtc, int? TextTargetRva = null, string? OriginalHash = null);

public class StateStore {
	readonly string dir;
	public StateStore() { dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WeTypeStyle"); }
	public string Dir => dir;
	public string BackupPath => Path.Combine(dir, "wetype_renderer.exe.orig");
	public string BuildPath => Path.Combine(dir, "wetype_renderer.exe.custom");
	public string ResultPath => Path.Combine(dir, "result.txt");
	public string StatePath => Path.Combine(dir, "state.json");
	public void EnsureDir() => Directory.CreateDirectory(dir);
	public SavedState? Load() {
		try { return File.Exists(StatePath) ? JsonSerializer.Deserialize<SavedState>(File.ReadAllText(StatePath)) : null; } catch { return null; }
	}
	public void Save(SavedState s) { EnsureDir(); File.WriteAllText(StatePath, JsonSerializer.Serialize(s)); }
}
