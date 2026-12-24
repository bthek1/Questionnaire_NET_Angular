using System.Diagnostics;
using System.Text.Json;

namespace FormBuilder.Mobile.Services;

// Time marks in the phone's log, only in the build of `just mobile-measure` (Mobile/scripts/measure.py).
// The clock is Android's time since boot, so a mark compares with the start of the process.
public static class Timeline
{
	[Conditional("MEASURE")]
	public static void Mark(string what)
	{
#if ANDROID
		var now = Android.OS.SystemClock.UptimeMillis();
		var start = OperatingSystem.IsAndroidVersionAtLeast(24) ? Android.OS.Process.StartUptimeMillis : 0;
		Android.Util.Log.Info("inform-time", $"{now - start} {what}");
#endif
	}

	// A message of the survey page: its type, method and the end of its path. Never its body, which
	// holds answers, or its token.
	[Conditional("MEASURE")]
	public static void Mark(string from, string? message)
	{
		using var json = JsonDocument.Parse(message ?? "{}");
		string? Text(string name) => json.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
		var end = Text("url")?.Split("/by-token/").Last().Split('?')[0];
		end = end?.Contains('/') == true ? end[end.IndexOf('/')..] : "";
		Mark($"{from} {Text("type")} {Text("method")} {end}".TrimEnd());
	}
}
