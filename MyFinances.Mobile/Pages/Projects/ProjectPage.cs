using System.Globalization;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// One project, as the website's page: budget, spent and left; items
/// needed against bought with what is still to buy; spending by
/// category; a business project's sales, costs and result; and the
/// entries tagged to it.
/// </summary>
public sealed class ProjectPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;
	private readonly Changes _changes;
	private readonly Session _session;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _pending = new() { Spacing = 10, IsVisible = false };
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private readonly Action _onSent;
	private readonly Action _onChanged;

	private int _id;
	private ProjectDetailResponse? _detail;

	public ProjectPage(ApiClient api, DataStore data, SyncService sync, Changes changes, Session session)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;
		_session = session;

		Title = "Project";
		Kit.AddInfo(this, "Its money comes from the entries tagged to it. Items are for planning: what is needed, what you have, " +
			"and roughly what is still to buy. A business project also shows its sales; what you take out for yourself is a transfer, so it is not counted.");

		Content = HoldingsParts.Refresher(new VerticalStackLayout
		{
			Padding = new Thickness(16, 16, 16, 32),
			Spacing = 14,
			Children = { _notice, _pending, _body }
		}, ReloadAsync);

		_onSent = HoldingsParts.OnMain(LoadAsync);
		_onChanged = HoldingsParts.OnMain(() => _changes.ShowWaitingAsync(_pending, Group));
	}

	private string Group => $"project:{_id}";

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("id", out var id))
			_id = int.Parse(id.ToString()!);
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		_sync.Sent += _onSent;
		_sync.Changed += _onChanged;

		await _changes.ShowWaitingAsync(_pending, Group);
		await LoadAsync();
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();

		_sync.Sent -= _onSent;
		_sync.Changed -= _onChanged;
	}

	private async Task ReloadAsync()
	{
		_sync.Kick();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync(ProjectsRoutes.CacheKeyOf(_id), () => _api.GetAsync<ProjectDetailResponse>($"projects/{_id}"));
		var detail = loaded.Value;

		// Without a connection and no copy of this one, the list's copy gives its figures.
		if (detail == null && (await _data.CachedAsync<List<ProjectResponse>>(ProjectsRoutes.ListKey))?.FirstOrDefault(p => p.Id == _id) is { } p)
			detail = new ProjectDetailResponse(p, [], [], [], []);

		_notice.Show(loaded.Problem);

		if (detail != null)
			Draw(detail);
	}

	private void Draw(ProjectDetailResponse detail)
	{
		var p = detail.Project;
		var c = p.Currency;
		var format = _session.Me?.DateFormat;
		var business = p.Kind == ProjectKind.Business;
		var over = p.Budget > 0 && p.Left < 0;

		_detail = detail;
		Title = p.Name;
		_body.Children.Clear();

		// What kind of project, and what it builds.
		var tags = new HorizontalStackLayout { Spacing = 8 };
		tags.Children.Add(Parts.Pill(ProjectsRoutes.Words(p.Status), ProjectsRoutes.Ink(p.Status), ProjectsRoutes.Tint(p.Status)));
		tags.Children.Add(Parts.Pill(business ? "Business" : "Personal", Palette.Muted, ("#F1EFEA", "#262C30")));
		tags.Children.Add(Parts.CurrencyTag(c));
		_body.Children.Add(tags);

		if (p.HoldingName != null && p.HoldingId is { } holding)
		{
			var builds = new Label { Text = $"Builds {p.HoldingName}: its spending is part of that asset's cost.", Style = Parts.Style("Secondary") };
			builds.OnTap(() => Shell.Current.GoToAsync($"{HoldingsRoutes.Holding}?id={holding}"));
			_body.Children.Add(builds);
		}

		// Budget, spent and left.
		_body.Children.Add(HoldingsParts.Hero(
			p.Budget > 0 ? (over ? "Over budget" : "Left") : "Spent",
			Amounts.Format(p.Budget > 0 ? Math.Abs(p.Left) : p.Spent, c),
			p.Budget > 0 ? $"{Amounts.Format(p.Spent, c)} spent of {Amounts.Format(p.Budget, c)}" : "No budget set"));

		if (p.Budget > 0)
			_body.Children.Add(new Border { Style = Parts.Style("Card"), Content = ProjectsRoutes.Meter(p) });

		_body.Children.Add(HoldingsParts.Pair(
			HoldingsParts.Stat("Spent", Amounts.Format(p.Spent, c), p.EntryCount == 1 ? "1 entry tagged" : $"{p.EntryCount} entries tagged"),
			HoldingsParts.Stat("Still to buy", Amounts.Format(p.StillToBuy, c), p.ItemCount == 0 ? "No items listed" : $"Estimate · {p.ItemsDone} of {p.ItemCount} bought")));

		if (p.Unconverted > 0)
		{
			_body.Children.Add(HoldingsParts.Alert(
				$"{p.Unconverted} {(p.Unconverted == 1 ? "entry has" : "entries have")} no exchange rate to {c} and {(p.Unconverted == 1 ? "is" : "are")} left out of these figures.",
				action: () => Shell.Current.GoToAsync(HoldingsRoutes.ExchangeRates), actionText: "Record a rate"));
		}

		// A business: sales in, costs out and the result.
		if (business)
		{
			var result = p.Result ?? 0;
			var rows = new VerticalStackLayout { Padding = new Thickness(16, 0, 16, 14), Spacing = 6 };
			rows.Children.Add(Line("Sales in", Amounts.Format(p.SalesIn ?? 0, c)));
			rows.Children.Add(Line("Costs out", Amounts.Format(p.Spent, c)));
			rows.Children.Add(Line("Result", (result >= 0 ? "+" : "−") + Amounts.Format(Math.Abs(result), c), result < 0 ? Palette.Expense : Palette.Income));
			rows.Children.Add(PlanParts.Muted("What you take out for yourself is a transfer, so it is not counted here."));
			_body.Children.Add(HoldingsParts.Panel(Icons.HandCoins, "Sales and costs", null, rows));
		}

		// Actions.
		var edit = new Button { Text = "Edit", Style = Parts.Style("LightButton") };
		edit.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{ProjectsRoutes.ProjectForm}?id={p.Id}");

		var status = new Button { Text = "Status", Style = Parts.Style("LightButton") };
		status.Clicked += async (_, _) => await StatusAsync(p);

		var delete = new Button { Text = "Delete", Style = Parts.Style("LightButton"), TextColor = Palette.Expense };
		delete.Clicked += async (_, _) => await DeleteAsync(p);

		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star), new(GridLength.Star) },
			ColumnSpacing = 8,
			Children = { edit, status.Column(1), delete.Column(2) }
		});

		// Items needed and bought.
		var items = new VerticalStackLayout();

		if (detail.Items.Count == 0)
		{
			items.Children.Add(HoldingsParts.Empty(Icons.ListCheck, "No items yet",
				"List what the project needs, how many, and what you already have. What is still to buy shows here."));
		}
		else
		{
			HoldingsParts.AddRows(items, detail.Items.Select(i => ItemRow(i, c)));
		}

		var add = Parts.SmallButton("Add an item", () => AddItemAsync(p));
		add.HorizontalOptions = LayoutOptions.Start;
		add.Margin = new Thickness(16, 4, 16, 14);
		items.Children.Add(add);

		_body.Children.Add(HoldingsParts.Panel(Icons.ListCheck, "Items needed and bought", $"{p.ItemsDone} of {p.ItemCount} bought", items));

		// Spending by category.
		if (detail.SpendingByCategory.Count > 0)
		{
			var cats = new VerticalStackLayout { Padding = new Thickness(16, 0, 16, 14), Spacing = 10 };

			foreach (var cat in detail.SpendingByCategory)
			{
				cats.Children.Add(new VerticalStackLayout
				{
					Spacing = 4,
					Children =
					{
						Line(cat.Name, Amounts.Format(cat.Amount, c)),
						PlanParts.Meter(p.Spent > 0 ? cat.Amount / p.Spent * 100 : 0, Palette.Income, 5)
					}
				});
			}

			_body.Children.Add(HoldingsParts.Panel(Icons.Tags, "Spending by category", null, cats));
		}

		if (business && detail.SalesByCategory.Count > 0)
		{
			var sales = new VerticalStackLayout { Padding = new Thickness(16, 0, 16, 14), Spacing = 6 };

			foreach (var cat in detail.SalesByCategory)
				sales.Children.Add(Line(cat.Name, Amounts.Format(cat.Amount, c)));

			_body.Children.Add(HoldingsParts.Panel(Icons.ArrowDown, "Sales by category", null, sales));
		}

		// The entries.
		var entries = new VerticalStackLayout();

		if (detail.Entries.Count == 0)
		{
			entries.Children.Add(HoldingsParts.Empty(Icons.Transactions, "Nothing tagged yet",
				"Pick this project in quick add or on the entry form" + (business ? ", for spending and for sales," : "") + " and it shows here."));
		}
		else
		{
			HoldingsParts.AddRows(entries, detail.Entries.Take(50).Select(t => (View)Parts.TransactionRow(t, format,
				() => Shell.Current.GoToAsync($"{AppShell.Routes.Transaction}?id={t.Id}"))));
		}

		_body.Children.Add(HoldingsParts.Panel(Icons.Transactions, "Entries", detail.Entries.Count > 50 ? "The newest 50" : null, entries));

		if (!string.IsNullOrWhiteSpace(p.Notes))
			_body.Children.Add(new Label { Text = p.Notes, Style = Parts.Style("Secondary") });
	}

	private static Grid Line(string label, string value, Color? ink = null)
	{
		var amount = new Label { Text = value, Style = Parts.Style("Amount"), FontSize = 14, HorizontalOptions = LayoutOptions.End };

		if (ink != null)
			amount.TextColor = ink;

		return new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 10,
			Children = { new Label { Text = label, Style = Parts.Style("Secondary"), VerticalOptions = LayoutOptions.Center }, amount.Column(1) }
		};
	}

	private static string Qty(decimal q) => q.ToString("0.##", CultureInfo.InvariantCulture);

	private View ItemRow(ProjectItemResponse i, Currency c)
	{
		var end = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };

		if (!i.IsDone)
		{
			end.Children.Add(new Label { Text = Amounts.Format(i.StillToBuy, c), Style = Parts.Style("Amount"), HorizontalOptions = LayoutOptions.End });
			end.Children.Add(new Label { Text = "still to buy", Style = Parts.Style("Muted"), HorizontalOptions = LayoutOptions.End });
		}

		return HoldingsParts.Row(
			Parts.IconTile(i.IsDone ? Icons.ListCheck : Icons.Cart, i.IsDone ? Palette.Income : Palette.Muted, 34),
			i.Description,
			$"{Qty(i.QuantityOnHand)} of {Qty(i.Quantity)} on hand" + (i.IsDone ? " · done" : $" · {Qty(i.StillNeeded)} still needed") + $" · planned {Amounts.Format(i.PlannedAmount, c)}",
			end,
			() => ItemAsync(i),
			i.IsDone ? 0.75 : 1);
	}

	// ---------- Changes ----------

	private async Task AddItemAsync(ProjectResponse p)
	{
		var description = (await DisplayPromptAsync("Add an item", "What is needed? For example, bags of cement.", "Next", "Cancel", maxLength: Projects.MaxItem))?.Trim();

		if (string.IsNullOrEmpty(description))
			return;

		if (await NumberAsync("How many are needed?", "1", above: true) is not { } quantity)
			return;

		if (await NumberAsync("How many do you have already?", "0") is not { } onHand)
			return;

		if (await NumberAsync($"Planned cost of all {Qty(quantity)}, in {p.Currency}", "0") is not { } planned)
			return;

		await SendAsync(HttpMethod.Post, $"projects/{p.Id}/items",
			new ProjectItemRequest { Description = description, Quantity = quantity, QuantityOnHand = onHand, PlannedAmount = planned },
			$"New item for {p.Name}: {description}");
	}

	private async Task ItemAsync(ProjectItemResponse i)
	{
		if (_detail == null)
			return;

		var p = _detail.Project;
		var choice = await DisplayActionSheetAsync(i.Description, "Cancel", "Remove", "Change how many I have", i.Done == true ? "Not done yet" : "Mark as done");

		var request = new ProjectItemRequest
		{
			Description = i.Description, Quantity = i.Quantity, QuantityOnHand = i.QuantityOnHand, PlannedAmount = i.PlannedAmount, Done = i.Done
		};

		switch (choice)
		{
			case "Change how many I have":
				if (await NumberAsync($"How many of {Qty(i.Quantity)} do you have?", Qty(i.QuantityOnHand)) is not { } onHand)
					return;

				request.QuantityOnHand = onHand;
				await SendAsync(HttpMethod.Put, $"projects/{p.Id}/items/{i.Id}", request, $"{i.Description}: {Qty(onHand)} on hand");
				break;

			case "Mark as done":
				request.Done = true;
				await SendAsync(HttpMethod.Put, $"projects/{p.Id}/items/{i.Id}", request, $"{i.Description} done");
				break;

			case "Not done yet":
				request.Done = null;
				await SendAsync(HttpMethod.Put, $"projects/{p.Id}/items/{i.Id}", request, $"{i.Description} not done yet");
				break;

			case "Remove":
				if (await DisplayAlertAsync($"Remove {i.Description}?", "Only the item goes; the project's entries stay.", "Remove", "Cancel"))
					await SendAsync(HttpMethod.Delete, $"projects/{p.Id}/items/{i.Id}", null, $"Removing {i.Description}");
				break;
		}
	}

	private async Task<decimal?> NumberAsync(string question, string initial, bool above = false)
	{
		while (true)
		{
			var typed = await DisplayPromptAsync("Add an item", question, "OK", "Cancel", initialValue: initial, keyboard: Keyboard.Numeric);

			if (typed == null)
				return null;

			if (Parts.TryAmount(typed, out var value) && (above ? value > 0 : value >= 0))
				return value;

			await DisplayAlertAsync("Check the number", above ? "Enter a number above zero." : "Enter zero or more.", "OK");
			initial = typed;
		}
	}

	private async Task StatusAsync(ProjectResponse p)
	{
		var choices = Enum.GetValues<ProjectStatus>().Where(s => s != p.Status).Select(ProjectsRoutes.Words).ToArray();
		var choice = await DisplayActionSheetAsync($"{p.Name} is {ProjectsRoutes.Words(p.Status).ToLowerInvariant()}", "Cancel", null, choices);

		if (Enum.TryParse<ProjectStatus>(choice, out var status))
			await SendAsync(HttpMethod.Post, $"projects/{p.Id}/status", new ProjectStatusRequest { Status = status }, $"{p.Name}: {choice}");
	}

	private async Task SendAsync(HttpMethod method, string path, object? body, string summary)
	{
		_notice.Hide();

		try
		{
			var result = await _changes.SendAsync<ProjectDetailResponse>(method, path, body, summary, Group);

			if (result.Queued)
				await _changes.ShowWaitingAsync(_pending, Group);
			else if (result.Value != null)
				Draw(result.Value);
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}

	private async Task DeleteAsync(ProjectResponse p)
	{
		if (!await DisplayAlertAsync($"Delete {p.Name}?", "Its items go with it. Its entries are kept, without the project.", "Delete", "Cancel"))
			return;

		try
		{
			await _changes.SendAsync(HttpMethod.Delete, $"projects/{p.Id}", null, $"Deleting {p.Name}", ProjectsRoutes.Group);
			await Shell.Current.GoToAsync("..");
		}
		catch (ApiException ex)
		{
			await DisplayAlertAsync("Not deleted", ex.Message, "OK");
		}
	}
}
