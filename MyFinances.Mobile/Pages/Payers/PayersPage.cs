using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

public static class PayerRoutes
{
	public const string Payers = "payers";
	public const string Form = "payer-form";
}

/// <summary>Pieces the payer screens and quick add share.</summary>
public static class PayerParts
{
	/// <summary>Not to be confused with a category group: the outbox group for changes to payers.</summary>
	public const string Group = "counterparties";

	/// <summary>Where the list is kept on the phone, for quick add and the forms too.</summary>
	public const string CacheKey = "counterparties";

	public static string Glyph(CounterpartyKind kind) => kind switch
	{
		CounterpartyKind.Employer => Icons.Briefcase,
		CounterpartyKind.Organisation => Icons.Building,
		CounterpartyKind.Merchant => Icons.Store,
		_ => Icons.User
	};

	public static string Text(CounterpartyKind kind) => kind == CounterpartyKind.Merchant ? "Shop or business" : kind.ToString();

	public static readonly CounterpartyKind[] Kinds = Enum.GetValues<CounterpartyKind>();
}

/// <summary>
/// Payers and payees, as the website's page: who money comes from and
/// goes to, with what went each way. Tap one to change, merge or delete it.
/// </summary>
public sealed class PayersPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _pending = new() { Spacing = 10, IsVisible = false };
	private readonly VerticalStackLayout _lists = new() { Spacing = 14 };
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly Action _onSent;
	private readonly Action _onChanged;
	private List<CounterpartyResponse> _all = [];
	private bool _drawn;

	public PayersPage(ApiClient api, DataStore data, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;

		Title = "Payers and payees";
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "Who your money comes from and goes to: employers, relatives, your church, shops. " +
			"Pick or type a name when you add an entry and the totals add up per person here and in the reports. " +
			"Names and notes are private to you.");

		Content = Kit.WithFab(HoldingsParts.Refresher(new VerticalStackLayout
		{
			Padding = PlanParts.FabPadding,
			Spacing = 14,
			Children = { _notice, _pending, _busy, _lists }
		}, ReloadAsync), () => Shell.Current.GoToAsync(PayerRoutes.Form), "Add a payer or payee");

		_onSent = HoldingsParts.OnMain(LoadAsync);
		_onChanged = HoldingsParts.OnMain(() => _changes.ShowWaitingAsync(_pending, PayerParts.Group));
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		_sync.Sent += _onSent;
		_sync.Changed += _onChanged;

		await _changes.ShowWaitingAsync(_pending, PayerParts.Group);

		if (!_drawn && await _data.CachedAsync<List<CounterpartyResponse>>(PayerParts.CacheKey) is { } cached)
		{
			_busy.IsVisible = false;
			Draw(cached);
		}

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
		var loaded = await _data.LoadAsync(PayerParts.CacheKey, () => _api.GetAsync<List<CounterpartyResponse>>("counterparties"));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value != null)
			Draw(loaded.Value);
	}

	private void Draw(List<CounterpartyResponse> all)
	{
		_drawn = true;
		_all = all;
		_lists.Children.Clear();

		if (all.Count == 0)
		{
			_lists.Children.Add(HoldingsParts.Panel(Icons.Users, "Payers and payees", null,
				HoldingsParts.Empty(Icons.Users, "Nobody here yet",
					"Type a name under \"Paid to\" or \"Received from\" when you add an entry, or add someone with the + button.")));
			return;
		}

		foreach (var (title, active) in new[] { ("In use", true), ("Hidden from the pickers", false) })
		{
			var mine = all.Where(c => c.IsActive == active)
				.OrderByDescending(c => c.LastUsed)
				.ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
				.ToList();

			if (mine.Count == 0)
				continue;

			var body = new VerticalStackLayout();
			HoldingsParts.AddRows(body, mine.Select(c => (View)Row(c)));
			_lists.Children.Add(HoldingsParts.Panel(Icons.Users, title, $"{mine.Count}", body));
		}
	}

	private Grid Row(CounterpartyResponse c)
	{
		var uses = c.UseCount == 0 ? "not used yet" : c.UseCount == 1 ? "1 entry" : $"{c.UseCount} entries";
		var sub = $"{PayerParts.Text(c.Kind)}{(c.Relationship != null ? " · " + c.Relationship : "")} · {uses}"
			+ (c.Arrangement is { } a ? " · " + a.Summary : "");

		var end = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };

		if (c.Received > 0)
			end.Children.Add(new Label { Text = "+" + Amounts.Format(c.Received, c.ReportingCurrency), Style = Parts.Style("Amount"), TextColor = Palette.Income, HorizontalTextAlignment = TextAlignment.End });

		if (c.Paid > 0)
			end.Children.Add(new Label { Text = "−" + Amounts.Format(c.Paid, c.ReportingCurrency), Style = Parts.Style("Amount"), HorizontalTextAlignment = TextAlignment.End });

		var row = HoldingsParts.Row(Parts.IconTile(PayerParts.Glyph(c.Kind), Palette.Bright, 34), c.Name, sub, end, () => ActAsync(c), c.IsActive ? 1 : 0.7);
		SemanticProperties.SetDescription(row, $"{c.Name}, {sub}. Tap to change, merge or delete.");
		return row;
	}

	private async Task ActAsync(CounterpartyResponse c)
	{
		const string edit = "Change";
		const string merge = "Merge into someone else";
		const string delete = "Delete";

		var choices = new List<string> { edit };

		if (_all.Count > 1)
			choices.Add(merge);

		if (c.UseCount == 0)
			choices.Add(delete);

		var choice = await DisplayActionSheetAsync(c.Name, "Cancel", null, choices.ToArray());

		try
		{
			if (choice == edit)
			{
				await Shell.Current.GoToAsync($"{PayerRoutes.Form}?id={c.Id}");
			}
			else if (choice == merge)
			{
				var others = _all.Where(o => o.Id != c.Id).OrderBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
				var pick = await DisplayActionSheetAsync($"Merge {c.Name} into", "Cancel", null, others.Select(o => o.Name).ToArray());

				if (others.FirstOrDefault(o => o.Name == pick) is not { } into)
					return;

				if (!await DisplayAlertAsync($"Merge into {into.Name}?",
					$"Every entry and debt of {c.Name} moves to {into.Name}, and {c.Name} is removed. No amounts change.", "Merge", "Cancel"))
					return;

				var result = await _changes.SendAsync<CounterpartyResponse>(HttpMethod.Post, $"counterparties/{c.Id}/merge",
					new CounterpartyMergeRequest { IntoId = into.Id }, $"Merging {c.Name} into {into.Name}", PayerParts.Group);

				PlanParts.Saved(result.Queued, $"Merged into {into.Name}");
				await AfterAsync(result.Queued);
			}
			else if (choice == delete)
			{
				if (!await DisplayAlertAsync($"Delete {c.Name}?", "This cannot be undone.", "Delete", "Cancel"))
					return;

				var queued = await _changes.SendAsync(HttpMethod.Delete, $"counterparties/{c.Id}", null, $"Deleting {c.Name}", PayerParts.Group);

				PlanParts.Saved(queued, "Deleted");
				await AfterAsync(queued);
			}
		}
		catch (ApiException ex)
		{
			await DisplayAlertAsync("Not changed", ex.Message, "OK");
		}
	}

	private async Task AfterAsync(bool queued)
	{
		if (queued)
			await _changes.ShowWaitingAsync(_pending, PayerParts.Group);
		else
			await LoadAsync();
	}
}

/// <summary>A new payer or payee, or changes to one.</summary>
public sealed class PayerFormPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Changes _changes;

	private readonly Entry _name = new() { Placeholder = "e.g. a shop, your employer or a relative", MaxLength = Counterparties.MaxName };
	private readonly Picker _kind = new() { Title = "Kind" };
	private readonly Entry _relationship = new() { Placeholder = "e.g. family, friend, church, work", MaxLength = 40 };
	private readonly Editor _notes = new() { Placeholder = "Optional", AutoSize = EditorAutoSizeOption.TextChanges, MaxLength = 1000 };
	private readonly Switch _active = new() { IsToggled = true };
	private readonly Label _nameError = Parts.ErrorLabel();
	private readonly Notice _notice = new();
	private readonly Button _save = new() { Text = "Add" };

	// The standing arrangement, for someone already saved.
	private readonly Border _arrangementCard = new() { IsVisible = false };
	private readonly Label _arrangementStatus = new() { Style = Parts.Style("Secondary") };
	private readonly Entry _arrangementAmount = new() { Placeholder = "0.00", Keyboard = Keyboard.Numeric };
	private readonly Picker _arrangementCurrency = PlanParts.CurrencyPicker();
	private readonly Picker _arrangementFrequency = new() { Title = "How often" };
	private readonly Entry _arrangementNote = new() { Placeholder = "e.g. groceries money, school fees", MaxLength = Arrangements.MaxNote };
	private readonly Label _arrangementError = Parts.ErrorLabel();
	private readonly Button _arrangementSave = new() { Text = "Save arrangement", Style = Parts.Style("LightButton") };
	private readonly Button _arrangementRemove = new() { Text = "Remove", Style = Parts.Style("LightButton"), IsVisible = false };
	private string _payerName = "";

	private IDictionary<string, object> _query = new Dictionary<string, object>();
	private bool _started;
	private int? _id;

	public PayerFormPage(ApiClient api, DataStore data, Changes changes)
	{
		_api = api;
		_data = data;
		_changes = changes;

		Title = "New payer or payee";

		foreach (var k in PayerParts.Kinds)
			_kind.Items.Add(PayerParts.Text(k));

		_kind.SelectedIndex = 0;

		_save.Clicked += async (_, _) => await SaveAsync();

		var cancel = new Button { Text = "Cancel", Style = Parts.Style("LightButton") };
		cancel.Clicked += async (_, _) => await Shell.Current.GoToAsync("..");

		foreach (var f in Arrangements.All)
			_arrangementFrequency.Items.Add(Arrangements.Text(f));

		_arrangementFrequency.SelectedIndex = 0;
		_arrangementSave.Clicked += async (_, _) => await SaveArrangementAsync();
		_arrangementRemove.Clicked += async (_, _) => await RemoveArrangementAsync();

		_arrangementCard.Style = Parts.Style("Card");
		_arrangementCard.Content = new VerticalStackLayout
		{
			Spacing = 4,
			Children =
			{
				new HorizontalStackLayout
				{
					Spacing = 8,
					Children =
					{
						new Label { Text = Icons.Handshake, FontFamily = "FA", FontSize = 15, TextColor = Palette.Bright, VerticalOptions = LayoutOptions.Center },
						new Label { Text = "Standing arrangement", Style = Parts.Style("RowTitle"), VerticalOptions = LayoutOptions.Center }
					}
				},
				new Label { Text = "What you usually send them and how often. Anything beyond it counts as outside the arrangement.", Style = Parts.Style("Secondary") },
				_arrangementStatus,
				Parts.Field("Amount", _arrangementAmount, error: _arrangementError),
				Parts.Field("Currency", _arrangementCurrency),
				Parts.Field("How often", _arrangementFrequency, "Case by case: the usual most for one request, from the buffer."),
				Parts.Field("Note (optional)", _arrangementNote),
				new Grid
				{
					Margin = new Thickness(0, 8, 0, 0),
					ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
					ColumnSpacing = 10,
					Children = { _arrangementRemove, _arrangementSave.Column(1) }
				}
			}
		};

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Spacing = 14,
				Children =
				{
					_notice,
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Children =
							{
								Parts.Field("Name", _name, error: _nameError),
								Parts.Field("Kind", _kind),
								Parts.Field("Relationship (optional)", _relationship),
								Parts.Field("Notes (optional)", _notes),
								new Grid
								{
									Margin = new Thickness(0, 10, 0, 0),
									ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
									Children =
									{
										new Label { Text = "Show in the pickers", Style = Parts.Style("FieldLabel"), VerticalOptions = LayoutOptions.Center },
										_active.Column(1)
									}
								}
							}
						}
					},
					new Grid
					{
						ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
						ColumnSpacing = 10,
						Children = { cancel, _save.Column(1) }
					},
					_arrangementCard
				}
			}
		};
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		_query = new Dictionary<string, object>(query);
		query.Clear();
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		if (_started)
			return;

		_started = true;

		if (_query.TryGetValue("id", out var id) && int.TryParse(id?.ToString(), out var number))
			await LoadAsync(number);
	}

	private async Task LoadAsync(int id)
	{
		_id = id;
		Title = "Change payer or payee";
		_save.Text = "Save";

		var loaded = await _data.LoadAsync($"counterparty-{id}", () => _api.GetAsync<CounterpartyResponse>($"counterparties/{id}"));
		var c = loaded.Value ?? (await _data.CachedAsync<List<CounterpartyResponse>>(PayerParts.CacheKey))?.FirstOrDefault(x => x.Id == id);

		_notice.Show(loaded.Value == null ? loaded.Problem : null);

		if (c == null)
		{
			_save.IsEnabled = false;
			return;
		}

		_name.Text = c.Name;
		_kind.SelectedIndex = Array.IndexOf(PayerParts.Kinds, c.Kind);
		_relationship.Text = c.Relationship;
		_notes.Text = c.Notes;
		_active.IsToggled = c.IsActive;
		_payerName = c.Name;

		ShowArrangement(c.Arrangement);
	}

	private void ShowArrangement(ArrangementResponse? a)
	{
		_arrangementCard.IsVisible = true;
		_arrangementRemove.IsVisible = a != null;
		_arrangementSave.Text = a == null ? "Add arrangement" : "Save arrangement";

		if (a == null)
		{
			_arrangementStatus.Text = "None yet.";
			return;
		}

		var p = a.ThisPeriod;
		string M(decimal v) => Amounts.Format(v, a.Currency);

		_arrangementStatus.Text = $"{a.Summary}. {p.Label}: {M(p.Paid)} paid, {M(p.Inside)} inside"
			+ (p.Outside > 0 ? $", {M(p.Outside)} outside the arrangement" : "")
			+ $". This year: {M(a.InsideThisYear)} inside, {M(a.OutsideThisYear)} outside."
			+ (a.MissingRates > 0 ? $" {a.MissingRates} left out until there's a rate for their date." : "");

		_arrangementAmount.Text = Parts.AmountText(a.Amount);
		_arrangementCurrency.SelectedIndex = Array.IndexOf(PlanParts.Currencies, a.Currency);
		_arrangementFrequency.SelectedIndex = Math.Max(0, Arrangements.All.ToList().IndexOf(a.Frequency));
		_arrangementNote.Text = a.Note;
	}

	private async Task SaveArrangementAsync()
	{
		if (_id is not { } id)
			return;

		_arrangementError.Show(!Parts.TryAmount(_arrangementAmount.Text, out var amount) || amount <= 0 ? "Enter an amount above zero." : null);

		if (_arrangementError.IsVisible)
			return;

		var request = new ArrangementRequest
		{
			Amount = amount,
			Currency = PlanParts.PickedCurrency(_arrangementCurrency),
			Frequency = Arrangements.All[Math.Max(0, _arrangementFrequency.SelectedIndex)],
			Note = _arrangementNote.Text
		};

		_arrangementSave.IsEnabled = false;
		_notice.Hide();

		try
		{
			var result = await _changes.SendAsync<ArrangementResponse>(HttpMethod.Put, $"counterparties/{id}/arrangement", request,
				$"Arrangement with {_payerName}", PayerParts.Group);

			PlanParts.Saved(result.Queued, "Arrangement saved");

			if (result.Value != null)
				ShowArrangement(result.Value);
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
		finally
		{
			_arrangementSave.IsEnabled = true;
		}
	}

	private async Task RemoveArrangementAsync()
	{
		if (_id is not { } id)
			return;

		if (!await DisplayAlertAsync("Remove the arrangement?", $"Payments to {_payerName} stay as they are; they just won't be counted against an arrangement.", "Remove", "Keep"))
			return;

		try
		{
			var queued = await _changes.SendAsync(HttpMethod.Delete, $"counterparties/{id}/arrangement", null,
				$"Remove the arrangement with {_payerName}", PayerParts.Group);

			PlanParts.Saved(queued, "Arrangement removed");

			if (!queued)
				ShowArrangement(null);
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}

	private async Task SaveAsync()
	{
		var name = Counterparties.Clean(_name.Text);

		_nameError.Show(name.Length == 0 ? "Enter a name." : null);

		if (_nameError.IsVisible)
			return;

		var request = new CounterpartyRequest
		{
			Name = name,
			Kind = PayerParts.Kinds[Math.Max(0, _kind.SelectedIndex)],
			Relationship = _relationship.Text,
			Notes = _notes.Text,
			IsActive = _active.IsToggled
		};

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			var result = _id == null
				? await _changes.SendAsync<CounterpartyResponse>(HttpMethod.Post, "counterparties", request, $"New: {name}", PayerParts.Group)
				: await _changes.SendAsync<CounterpartyResponse>(HttpMethod.Put, $"counterparties/{_id}", request, $"Changes to {name}", PayerParts.Group);

			PlanParts.Saved(result.Queued, "Saved");

			await Shell.Current.GoToAsync("..");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
		finally
		{
			_save.IsEnabled = true;
		}
	}
}
