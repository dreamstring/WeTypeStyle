using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace WeTypeStyle;

// U-mode lookup table: stroke codes, component spellings and readings for ~110k characters,
// embedded as a gzipped TSV (sources: rime-stroke, chaizi, pinyin-data).
public sealed class UData {
	public sealed record Entry(string Code, string Char, long Freq);
	readonly List<Entry> strokes = new(), spells = new();
	public readonly Dictionary<string, string> Readings = new();
	public bool Ready { get; private set; }

	public static UData Load() {
		var d = new UData();
		using var s = typeof(UData).Assembly.GetManifestResourceStream("udata.bin.gz")!;
		using var gz = new GZipStream(s, CompressionMode.Decompress);
		using var sr = new StreamReader(gz, Encoding.UTF8);
		string? line;
		while ((line = sr.ReadLine()) != null) {
			if (line.Length == 0 || line[0] == '#') continue;
			var f = line.Split('\t');
			if (f.Length < 5) continue;
			long freq = long.TryParse(f[3], out var v) ? v : 0;
			foreach (var code in f[1].Split(',')) if (code.Length > 0) d.strokes.Add(new Entry(code, f[0], freq));
			foreach (var spell in f[4].Split('|')) if (spell.Length > 0) d.spells.Add(new Entry(spell, f[0], freq));
			d.Readings[f[0]] = f[2];
		}
		d.strokes.Sort((a, b) => string.CompareOrdinal(a.Code, b.Code));
		d.spells.Sort((a, b) => string.CompareOrdinal(a.Code, b.Code));
		d.Ready = true;
		return d;
	}

	static IEnumerable<Entry> Prefix(List<Entry> index, string code) {
		int lo = 0, hi = index.Count;
		while (lo < hi) { int mid = (lo + hi) / 2; if (string.CompareOrdinal(index[mid].Code, code) < 0) lo = mid + 1; else hi = mid; }
		for (int i = lo; i < index.Count && i - lo < 4000; i++) {
			if (!index[i].Code.StartsWith(code, StringComparison.Ordinal)) break;
			yield return index[i];
		}
	}

	// Returns candidates ordered by frequency; `more` tells whether the list was truncated.
	public List<string> Query(string code, out bool more) {
		more = false;
		if (code.Length == 0) return new List<string>();
		var seen = new HashSet<string>(); var result = new List<(string ch, long freq)>();
		foreach (var e in Prefix(strokes, code)) if (seen.Add(e.Char)) result.Add((e.Char, e.Freq));
		foreach (var e in Prefix(spells, code)) if (seen.Add(e.Char)) result.Add((e.Char, e.Freq));
		var ordered = result.OrderByDescending(x => x.freq).ThenBy(x => x.ch, StringComparer.Ordinal).Select(x => x.ch).ToList();
		if (ordered.Count > 900) { ordered = ordered.Take(900).ToList(); more = true; }
		return ordered;
	}

	// The popup owns the initial u. Only the remaining keys are in code.
	public List<string> Candidates(string code, out string? help) {
		help = null;
		if (code.Length == 0) { help = Help; return new(); }
		if (code == "u") {
			help = "符号模式：uudw 单位，uuxh 序号，uuts 特殊，uubd 标点（左符号自动配对），uujh 几何，uusz 数字，uuzm 字母";
			return new();
		}
		if (code[0] == 'u') {
			if (code.Length == 3 && Symbols.TryGetValue(code[1..], out var sym))
				return sym.Chars.Distinct().Select(c => c.ToString()).ToList();
			return new();
		}
		return Query(code, out _);
	}

	public static string Raw(string code, bool typedU) => (typedU ? "u" : "") + code;
	public static string EnterText(string code, bool typedU, List<string> candidates, int first)
		=> first >= 0 && first < candidates.Count ? candidates[first] : Raw(code, typedU);

	// Keep candidate labels and shortcuts stable. Only expand a selected opener in uubd.
	internal static string? PunctuationPair(string code, string symbol) => code != "ubd" ? null : symbol switch {
		"【" => "【】", "〖" => "〖〗", "“" => "“”", "‘" => "‘’",
		"（" => "（）", "《" => "《》", "〈" => "〈〉", "「" => "「」",
		"『" => "『』", "〔" => "〔〕", "﹁" => "﹁﹂", "﹃" => "﹃﹄",
		_ => null
	};

	// "uu" + two-letter category, as in Microsoft Pinyin: dw 单位, xh 序号, ts 特殊, bd 标点, jh 几何, sz 数字, zm 字母.
	public static readonly Dictionary<string, (string Name, string Chars)> Symbols = new() {
		["dw"] = ("单位", "㎎㎏⑧℃‰°㎡㎞⑦⑤㏄㎜㎝№㎡℃℉°㎖㎛㎞㎢㎥㎧㎬㎰㎃㎙㎜㎝㎞㎡㏎"),
		["xh"] = ("序号", "①②③④⑤⑥⑦⑧⑨⑩⑪⑫⑬⑭⑮⑯⑰⑱⑲⑳⑴⑵⑶㈠㈡㈢㈣㈤ⅠⅡⅢⅣⅤⅥⅦⅧⅨⅩⅰⅱⅲⅳⅴⅵⅶⅶⅷⅸⅹ"),
		["ts"] = ("特殊", "★☆◆◇▲△■□●○♥♡※→←↑↓≈≠≤≥±×÷√∞∵∴♂♀°℃‰§№㊣㈱☮☯☑☒✓✔✘✖➤★☆"),
		["bd"] = ("标点", "【】〖〗，。、；：？！“”‘’（）《》〈〉「」『』〔〕…—～·﹏＿﹁﹂﹃｜﹄"),
		["jh"] = ("几何", "∠⊥∥△▽△▲▽◆◇○●◎◇◆□■☆★◢◣◤◥▼▽▲△╱╲▁▂▃▄▅▆▇█"),
		["sz"] = ("数字", "①②③④⑤⑥⑦⑧⑨⑩⑪⑫⑬⑭⑮⑯⑰⑱⑲⑳㈠㈡㈢㈣㈤ⅠⅡⅢⅣⅤⅥⅦⅧⅨⅩⅰⅱⅲⅳⅴⅵⅶⅷⅸⅹ"),
		["zm"] = ("字母", "ⓐⓑⓒⓓⓔⓕⓖⓗⓘⓙⓚⓛⓜⓝⓞⓟⓠⓡⓢⓣⓤⓥⓦⓧⓨⓩⒶⒷⒸⒹⒺⒻⒼⒽⒾⒿⓀⓁⓂⓃⓄⓅⓆⓇⓈⓉⓊⓋⓌⓍⓎⓏ"),
	};
	public static readonly string Help = "U模式输入。支持笔画（h/横、s/竖、p/撇、n/捺、z/折）、拆分（水+水+水=>淼）、笔画拆分混合输入，以及符号（uudw：单位，uuxh：序号，uuts：特殊，uubd：标点，uujh：几何，uusz：数字，uuzm：字母）输入。";
}
