using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Bridge;
using FormBuilder.Mobile.Core.Offline;

namespace FormBuilder.Mobile.Pages;

// One form.
public sealed class TakePage(Connections connections, ISettings settings, BuildInfo build, INavigator navigator, Outbox outbox)
	: SurveyPage(connections, settings, build, navigator, outbox), IQueryAttributable
{
	public const string Route = "take";

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (HasForm || query["link"] is not ShareLink link) return;
		Title = query.TryGetValue("title", out var title) ? title as string ?? "" : "";
		Content = ShowForm(link);
	}
}
