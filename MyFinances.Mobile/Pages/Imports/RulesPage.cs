using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Import rules: "description contains X" fills in who and the category.
/// Most are learned from corrections on the review queue; add, change or
/// delete them here.
/// </summary>
public sealed class RulesPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly DataStore _data;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _body = new() { Spacing = 12 };
	private List<CategoryResponse> _categories = [];

	public RulesPage(ApiClient api, DataStore data)
	{
		_api = api;
		_data = data;

		Title = "Import rules";
		Kit.AddInfo(this, "When an imported description contains the words of a rule, the rule fills in who and the category. Changing a row on the review queue teaches a rule on its own.");

		Content = Kit.WithFab(new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = PlanParts.FabPadding,
				Spacing = 12,
				Children = { _notice, _body }
			}
		}, () => EditAsync(null), "Add a rule");
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		_categories = ((await _data.LoadAsync("categories", _api.CategoriesAsync)).Value ?? []).Where(c => c.IsActive).OrderBy(c => c.Name).ToList();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync("import-rules", _api.RulesAsync);
		_notice.Show(loaded.Problem);
		_body.Children.Clear();

		if (loaded.Value is not { } rules || rules.Count == 0)
		{
			_body.Children.Add(PlanParts.Muted(loaded.Problem == null ? "No rules yet. They are learned as you correct imported rows, or add one with +." : ""));
			return;
		}

		var rows = new VerticalStackLayout();

		foreach (var rule in rules)
		{
			if (rows.Children.Count > 0)
				rows.Children.Add(new BoxView { Style = Parts.Style("Rule") });

			var does = new List<string>();
			if (rule.CounterpartyName != null) does.Add(rule.CounterpartyName);
			if (rule.CategoryName != null) does.Add(rule.CategoryName);

			var sub = (does.Count > 0 ? "→ " + string.Join(" · ", does) : "→ nothing set") +
				(rule.Learned ? " · learned" : "") +
				(rule.Used > 0 ? $" · used {rule.Used} time{(rule.Used == 1 ? "" : "s")}" : "");

			var r = rule;
			rows.Children.Add(new VerticalStackLayout
			{
				Padding = new Thickness(16, 12),
				Spacing = 2,
				Children =
				{
					new Label { Text = $"Contains “{rule.Contains}”", Style = Parts.Style("RowTitle") },
					new Label { Text = sub, Style = Parts.Style("Muted") }
				}
			}.OnTap(() => ActionsAsync(r)));
		}

		_body.Children.Add(new Border { Style = Parts.Style("Card"), Padding = 0, Content = rows });
	}

	private async Task ActionsAsync(MatchRuleResponse rule)
	{
		var choice = await DisplayActionSheetAsync($"“{rule.Contains}”", "Cancel", "Delete", "Change");

		if (choice == "Change")
			await EditAsync(rule);
		else if (choice == "Delete" && await DisplayAlertAsync("Delete this rule?", "Imported rows are no longer filled in by it.", "Delete", "Keep"))
			await SendAsync(HttpMethod.Delete, $"rules/{rule.Id}", null, "Rule deleted");
	}

	private async Task EditAsync(MatchRuleResponse? rule)
	{
		var contains = await DisplayPromptAsync(rule == null ? "New rule" : "Change rule", "When the description contains", "Next", "Cancel",
			"e.g. ZESA", initialValue: rule?.Contains ?? "");

		if (string.IsNullOrWhiteSpace(contains))
			return;

		var none = "No category";
		var names = new[] { none }.Concat(_categories.Select(c => $"{c.Name} ({(c.Kind == CategoryKind.Income ? "in" : "out")})")).ToArray();
		var picked = await DisplayActionSheetAsync("Set the category", "Cancel", null, names);

		if (picked == null || picked == "Cancel")
			return;

		int? categoryId = picked == none ? null : _categories[Array.IndexOf(names, picked) - 1].Id;

		var payer = await DisplayPromptAsync("Who", "Paid to or from (leave empty for nobody)", "Save", "Cancel",
			initialValue: rule?.CounterpartyName ?? "");

		if (payer == null)
			return;

		if (categoryId == null && string.IsNullOrWhiteSpace(payer))
		{
			_notice.Show("A rule needs a category or who, or both.", Icons.Warning);
			return;
		}

		var request = new MatchRuleRequest
		{
			Contains = contains.Trim(),
			CategoryId = categoryId,
			Counterparty = string.IsNullOrWhiteSpace(payer) ? null : payer.Trim()
		};

		await SendAsync(rule == null ? HttpMethod.Post : HttpMethod.Put, rule == null ? "rules" : $"rules/{rule.Id}", request, "Rule saved");
	}

	private async Task SendAsync(HttpMethod method, string path, object? body, string done)
	{
		try
		{
			await _api.SendAsync(method, path, body);
			Feedback.Done(done);
			await LoadAsync();
		}
		catch (OfflineException)
		{
			_notice.Show("Changing rules needs a connection.");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}
}
