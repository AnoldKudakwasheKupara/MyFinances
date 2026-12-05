using System.Globalization;
using MyFinances.Contracts;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// The whole watch list, as the website's Settings, Watch list page:
/// every item that applies now, most pressing first. Muting an item
/// mutes its rule; rules are switched back on in the settings.
/// </summary>
public sealed class WatchPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly VerticalStackLayout _body = new() { Spacing = 12 };
	private readonly VerticalStackLayout _waiting = new() { Spacing = 10, IsVisible = false };

	public WatchPage(ApiClient api, DataStore data, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_changes = changes;

		Title = "Watch list";
		Kit.RedrawOnAmounts(this, LoadAsync);
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "Things in your own numbers worth a look: a plan line running out, a bill the account can't cover, " +
			"income later than usual. Facts, not judgement. Mute a rule you don't need, or change when it speaks up, in Settings.");

		ToolbarItems.Add(new ToolbarItem
		{
			Text = "Watch settings",
			IconImageSource = new FontImageSource { FontFamily = "FA", Glyph = Icons.Sliders, Size = 17, Color = Palette.Muted },
			Command = new Command(async () => await Shell.Current.GoToAsync(ReviewRoutes.WatchSettings))
		});

		Content = PlanParts.Refresher(new VerticalStackLayout
		{
			Padding = new Thickness(16, 16, 16, 32),
			Spacing = 14,
			Children = { _notice, _busy, _body, _waiting }
		}, LoadAsync);
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync(ReviewRoutes.WatchKey, () => _api.GetAsync<WatchListResponse>("watch?all=true"));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value is { } watch)
			Draw(watch);

		await _changes.ShowWaitingAsync(_waiting, ReviewRoutes.Group);
	}

	private void Draw(WatchListResponse watch)
	{
		_body.Children.Clear();

		if (watch.Items.Count == 0)
			_body.Children.Add(PlanParts.Empty(Icons.ListCheck, "Nothing needs attention",
				watch.Muted > 0 ? $"{watch.Muted} {(watch.Muted == 1 ? "rule is" : "rules are")} muted." : "Each rule is on and quiet."));

		foreach (var item in watch.Items)
			_body.Children.Add(WatchParts.ItemCard(item, () => MuteAsync(item)));
	}

	private async Task MuteAsync(WatchItemResponse item)
	{
		try
		{
			var result = await _changes.SendAsync<WatchListResponse>(HttpMethod.Post, $"watch/{Uri.EscapeDataString(item.Rule)}/mute", null,
				$"Muting: {item.Title}", ReviewRoutes.Group);

			PlanParts.Saved(result.Queued, "Muted. Switch it back on in Watch settings.");
			await LoadAsync();
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}
}

/// <summary>Each watch rule: on or muted, and its threshold where it has one.</summary>
public sealed class WatchSettingsPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly VerticalStackLayout _body = new() { Spacing = 12 };
	private readonly VerticalStackLayout _waiting = new() { Spacing = 10, IsVisible = false };

	public WatchSettingsPage(ApiClient api, DataStore data, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_changes = changes;

		Title = "Watch settings";
		Kit.RedrawOnAmounts(this, LoadAsync);
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "Switch each rule on or off, and set when it speaks up. Empty uses the default.");

		Content = PlanParts.Refresher(new VerticalStackLayout
		{
			Padding = new Thickness(16, 16, 16, 32),
			Spacing = 14,
			Children = { _notice, _busy, _body, _waiting }
		}, LoadAsync);
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync(ReviewRoutes.WatchSettingsKey, () => _api.GetAsync<List<WatchRuleResponse>>("watch/settings"));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value is { } rules)
			Draw(rules);

		await _changes.ShowWaitingAsync(_waiting, ReviewRoutes.Group);
	}

	private void Draw(List<WatchRuleResponse> rules)
	{
		_body.Children.Clear();

		foreach (var rule in rules)
			_body.Children.Add(RuleCard(rule));
	}

	private Border RuleCard(WatchRuleResponse rule)
	{
		var on = new Switch { IsToggled = !rule.Muted, VerticalOptions = LayoutOptions.Center };
		SemanticProperties.SetDescription(on, $"{rule.Name}: on");

		var stack = new VerticalStackLayout
		{
			Spacing = 6,
			Children =
			{
				new Grid
				{
					ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
					ColumnSpacing = 10,
					Children =
					{
						new Label { Text = rule.Name, Style = Parts.Style("RowTitle"), VerticalOptions = LayoutOptions.Center },
						on.Column(1)
					}
				},
				PlanParts.Muted(rule.Description)
			}
		};

		Entry? threshold = null;
		var error = Parts.ErrorLabel();

		if (rule.ThresholdLabel != null)
		{
			threshold = new Entry
			{
				Keyboard = Keyboard.Numeric,
				Text = rule.Threshold?.ToString("0.##", CultureInfo.InvariantCulture),
				Placeholder = rule.DefaultThreshold is { } d ? $"Default {d.ToString("0.##", CultureInfo.InvariantCulture)}" : "Default"
			};

			var range = (rule.Min, rule.Max) switch
			{
				({ } min, { } max) => $"From {min:0.##} to {max:0.##}.",
				({ } min, null) => $"{min:0.##} or more.",
				_ => null
			};

			stack.Children.Add(Parts.Field(rule.ThresholdLabel, threshold, range, error));
		}

		var save = Parts.SmallButton("Save", async () =>
		{
			decimal? value = null;

			if (threshold != null && !string.IsNullOrWhiteSpace(threshold.Text))
			{
				if (!Parts.TryAmount(threshold.Text, out var typed))
				{
					error.Show("Enter a number, or leave it empty for the default.");
					return;
				}

				value = typed;
			}

			error.Show(null);
			await SaveAsync(rule, new WatchRuleRequest { Muted = !on.IsToggled, Threshold = value }, error);
		});

		stack.Children.Add(save.Let(b => b.HorizontalOptions = LayoutOptions.End));

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	private async Task SaveAsync(WatchRuleResponse rule, WatchRuleRequest request, Label error)
	{
		try
		{
			var result = await _changes.SendAsync<List<WatchRuleResponse>>(HttpMethod.Put, $"watch/settings/{Uri.EscapeDataString(rule.Rule)}", request,
				$"Watch rule: {rule.Name}", ReviewRoutes.Group);

			PlanParts.Saved(result.Queued, request.Muted ? $"{rule.Name}: muted" : $"{rule.Name}: on");

			if (result.Value is { } rules)
				Draw(rules);
			else
				await _changes.ShowWaitingAsync(_waiting, ReviewRoutes.Group);
		}
		catch (ApiException ex)
		{
			error.Show(ex.Message);
		}
	}
}
