using System.IO;

namespace WeTypeStyle;

public sealed class WeTypeInstall {
	public string Root { get; }
	public string? Version { get; private set; }
	public string RendererPath => Path.Combine(Root, Version ?? "", "wetype_renderer.exe");
	public bool Found => Version != null && File.Exists(RendererPath);

	public WeTypeInstall() {
		Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tencent", "WeType");
		if (!Directory.Exists(Root)) return;
		Version = Directory.GetDirectories(Root)
			.Where(d => File.Exists(Path.Combine(d, "wetype_renderer.exe")))
			.Select(d => new { dir = d, v = TryVersion(Path.GetFileName(d)) })
			.Where(x => x.v != null).OrderByDescending(x => x.v).Select(x => Path.GetFileName(x.dir)).FirstOrDefault();
	}
	static System.Version? TryVersion(string s) => System.Version.TryParse(s, out var v) ? v : null;
}
