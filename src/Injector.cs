using System.Diagnostics;
using System.IO;

namespace WeTypeStyle;

public static class Injector {
	const string ServiceDisplayName = "WeType Management Service";

	// Runs inside the elevated relaunch. Returns a process exit code.
	public static int RunElevated(bool restore, string src, string dst, string? resultPath) {
		string result;
		try {
			var ok = false;
			for (int i = 0; i < 15 && !ok; i++) {
				foreach (var name in new[] { "wetype_renderer", "wetype_server" })
					foreach (var p in Process.GetProcessesByName(name)) { try { p.Kill(); } catch { } finally { p.Dispose(); } }
				Thread.Sleep(400);
				try { File.Copy(src, dst, true); ok = true; } catch { Thread.Sleep(500); }
			}
			if (!ok) throw new IOException("渲染器文件仍被占用。");
			RunPs($"Get-Service | Where-Object {{ $_.DisplayName -eq '{ServiceDisplayName}' }} | Restart-Service -Force");
			result = "OK " + Patcher.Sha256(File.ReadAllBytes(dst));
		} catch (Exception e) { result = "ERR " + e.Message; }
		if (resultPath != null) { try { File.WriteAllText(resultPath, result); } catch { } }
		return result.StartsWith("OK") ? 0 : 1;
	}

	static void RunPs(string command) {
		var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + command + "\"") { UseShellExecute = false, CreateNoWindow = true };
		using var p = Process.Start(psi)!;
		p.WaitForExit(20000);
	}

	// Launches an elevated copy of this app, waits, and returns the result line.
	public static string LaunchElevated(bool restore, string src, string dst, string resultPath) {
		try { File.Delete(resultPath); } catch { }
		var exe = Environment.ProcessPath!;
		var psi = new ProcessStartInfo(exe, $"{(restore ? "--restore" : "--apply")} \"{src}\" \"{dst}\" \"{resultPath}\"") {
			UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
		};
		using var p = Process.Start(psi)!;
		p.WaitForExit();
		return File.Exists(resultPath) ? File.ReadAllText(resultPath).Trim() : "ERR 没有收到结果";
	}
}
