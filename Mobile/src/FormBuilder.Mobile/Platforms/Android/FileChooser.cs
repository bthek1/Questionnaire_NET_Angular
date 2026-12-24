using Android.App;
using Android.Content;
using Android.Webkit;
using AndroidX.Activity;
using AndroidX.Activity.Result;
using AndroidX.Activity.Result.Contract;
using FormBuilder.Mobile.Core.Bridge;
using Microsoft.Maui.Handlers;
using AWebView = Android.Webkit.WebView;
using Uri = Android.Net.Uri;

namespace FormBuilder.Mobile;

// Opens the phone's file picker for a file question. HybridWebView has none of its own, so
// "Select File" would do nothing.
public sealed class FileChooser : WebChromeClient
{
	public static void Use() =>
		HybridWebViewHandler.Mapper.AppendToMapping(nameof(FileChooser), (handler, _) => handler.PlatformView.SetWebChromeClient(new FileChooser()));

	public override bool OnShowFileChooser(AWebView? webView, IValueCallback? callback, FileChooserParams? options)
	{
		if (callback is null || Platform.CurrentActivity is not ComponentActivity activity) return false;
		var types = FileAccept.MimeTypes(options?.GetAcceptTypes(), extension => MimeTypeMap.Singleton?.GetMimeTypeFromExtension(extension));
		var intent = new Intent(Intent.ActionGetContent);
		intent.AddCategory(Intent.CategoryOpenable);
		intent.SetType(types.Length == 1 ? types[0] : FileAccept.Anything);
		if (types.Length > 1) intent.PutExtra(Intent.ExtraMimeTypes, types);
		intent.PutExtra(Intent.ExtraAllowMultiple, options?.Mode == ChromeFileChooserMode.OpenMultiple);

		ActivityResultLauncher? launcher = null;
		launcher = activity.ActivityResultRegistry.Register($"survey-file-{Guid.NewGuid():N}", new ActivityResultContracts.StartActivityForResult(), new Result(result =>
		{
			launcher?.Unregister();
			// Also without a file: the page opens no second picker until it has an answer.
			callback.OnReceiveValue(Chosen(result));
		}));
		try
		{
			launcher.Launch(intent);
			return true;
		}
		catch (ActivityNotFoundException)
		{
			launcher.Unregister();
			return false;
		}
	}

	private static Uri[]? Chosen(ActivityResult? result)
	{
		if (result?.ResultCode != (int)Android.App.Result.Ok || result.Data is not { } data) return null;
		if (data.ClipData is not { } clip) return data.Data is { } one ? [one] : null;
		return [.. Enumerable.Range(0, clip.ItemCount).Select(i => clip.GetItemAt(i)?.Uri).OfType<Uri>()];
	}

	private sealed class Result(Action<ActivityResult?> done) : Java.Lang.Object, IActivityResultCallback
	{
		public void OnActivityResult(Java.Lang.Object? result) => done(result as ActivityResult);
	}
}
