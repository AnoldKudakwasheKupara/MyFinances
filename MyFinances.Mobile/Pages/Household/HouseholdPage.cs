using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

public static class HouseholdRoutes
{
	public const string Household = "household";
	public const string Form = "member-form";
}

/// <summary>Pieces the household screens, quick add and the forms share.</summary>
public static class HouseholdParts
{
	/// <summary>The outbox group for changes to the household.</summary>
	public const string Group = "members";

	/// <summary>Where the list is kept on the phone, for quick add and the forms too.</summary>
	public const string CacheKey = "members";

	public static string Glyph(HouseholdRole role) => role == HouseholdRole.AccountHolder ? Icons.UserCheck : Icons.User;
}

/// <summary>
/// The household, as the website's page: who spending is recorded for,
/// the account holder included, with what each has spent. Tap someone
/// to change, hide or delete them.
/// </summary>
public sealed class HouseholdPage : ContentPage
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
	private bool _drawn;

	public HouseholdPage(ApiClient api, DataStore data, SyncService sync, Changes changes)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;

		Title = "Household";
		Kit.AddSyncSign(this, sync);
		Kit.AddInfo(this, "The people whose spending you record, you included. " +
			"Pick who spent it when you add an expense, and spending adds up per person here and in the reports. " +
			"Everyone is shown the same way, the account holder too. An expense with nobody picked is \"not recorded\".");

		Content = Kit.WithFab(HoldingsParts.Refresher(new VerticalStackLayout
		{
			Padding = PlanParts.FabPadding,
			Spacing = 14,
			Children = { _notice, _pending, _busy, _lists }
		}, ReloadAsync), () => Shell.Current.GoToAsync(HouseholdRoutes.Form), "Add someone to the household");

		_onSent = HoldingsParts.OnMain(LoadAsync);
		_onChanged = HoldingsParts.OnMain(() => _changes.ShowWaitingAsync(_pending, HouseholdParts.Group));
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		_sync.Sent += _onSent;
		_sync.Changed += _onChanged;

		await _changes.ShowWaitingAsync(_pending, HouseholdParts.Group);

		if (!_drawn && await _data.CachedAsync<List<MemberResponse>>(HouseholdParts.CacheKey) is { } cached)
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
		var loaded = await _data.LoadAsync(HouseholdParts.CacheKey, () => _api.GetAsync<List<MemberResponse>>("members"));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value != null)
			Draw(loaded.Value);
	}

	private void Draw(List<MemberResponse> all)
	{
		_drawn = true;
		_lists.Children.Clear();

		if (all.Count == 0)
		{
			_lists.Children.Add(HoldingsParts.Panel(Icons.Users, "Household", null,
				HoldingsParts.Empty(Icons.Users, "Nobody here yet",
					"You appear here once there's a connection. Add others with the + button.")));
			return;
		}

		foreach (var (title, active) in new[] { ("In the pickers", true), ("Hidden from the pickers", false) })
		{
			var mine = all.Where(m => m.IsActive == active).ToList();

			if (mine.Count == 0)
				continue;

			var body = new VerticalStackLayout();
			HoldingsParts.AddRows(body, mine.Select(m => (View)Row(m)));
			_lists.Children.Add(HoldingsParts.Panel(Icons.Users, title, $"{mine.Count}", body));
		}
	}

	private Grid Row(MemberResponse m)
	{
		var uses = m.ExpenseCount == 0 ? "no expenses yet" : m.ExpenseCount == 1 ? "1 expense" : $"{m.ExpenseCount} expenses";
		var sub = $"{Household.Text(m.Role)} · {uses}";

		var end = new Label
		{
			Text = m.Spent > 0 ? Amounts.Format(m.Spent, m.ReportingCurrency) : string.Empty,
			Style = Parts.Style("Amount"),
			HorizontalTextAlignment = TextAlignment.End,
			VerticalOptions = LayoutOptions.Center
		};

		var row = HoldingsParts.Row(Parts.IconTile(HouseholdParts.Glyph(m.Role), Palette.Bright, 34), m.Name, sub, end, () => ActAsync(m), m.IsActive ? 1 : 0.7);
		SemanticProperties.SetDescription(row, $"{m.Name}, {sub}. Tap to change.");
		return row;
	}

	private async Task ActAsync(MemberResponse m)
	{
		const string edit = "Change";
		const string expenses = "See their expenses";
		const string delete = "Delete";

		var choices = new List<string> { edit };

		if (m.ExpenseCount > 0)
			choices.Add(expenses);

		if (!m.IsAccountHolder && m.ExpenseCount == 0)
			choices.Add(delete);

		var choice = await DisplayActionSheetAsync(m.Name, "Cancel", null, choices.ToArray());

		try
		{
			if (choice == edit)
			{
				await Shell.Current.GoToAsync($"{HouseholdRoutes.Form}?id={m.Id}");
			}
			else if (choice == expenses)
			{
				await Shell.Current.GoToAsync($"//{AppShell.Tabs.Transactions}?spenderId={m.Id}");
			}
			else if (choice == delete)
			{
				if (!await DisplayAlertAsync($"Delete {m.Name}?", "This cannot be undone.", "Delete", "Cancel"))
					return;

				var queued = await _changes.SendAsync(HttpMethod.Delete, $"members/{m.Id}", null, $"Deleting {m.Name}", HouseholdParts.Group);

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
			await _changes.ShowWaitingAsync(_pending, HouseholdParts.Group);
		else
			await LoadAsync();
	}
}

/// <summary>Someone new in the household, or changes to someone.</summary>
public sealed class MemberFormPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Changes _changes;

	private readonly Entry _name = new() { Placeholder = "e.g. a partner or a child", MaxLength = Household.MaxName };
	private readonly Picker _role = new() { Title = "Role" };
	private readonly VerticalStackLayout _roleField;
	private readonly Label _holderNote = new() { Text = "Account holder: you. The role stays, and so do you in the pickers.", IsVisible = false };
	private readonly Switch _active = new() { IsToggled = true };
	private readonly Grid _activeRow;
	private readonly Label _nameError = Parts.ErrorLabel();
	private readonly Notice _notice = new();
	private readonly Button _save = new() { Text = "Add" };

	private IDictionary<string, object> _query = new Dictionary<string, object>();
	private bool _started;
	private int? _id;
	private bool _isHolder;

	public MemberFormPage(ApiClient api, DataStore data, Changes changes)
	{
		_api = api;
		_data = data;
		_changes = changes;

		Title = "Someone new";

		foreach (var r in Household.OtherRoles)
			_role.Items.Add(Household.Text(r));

		_role.SelectedIndex = 0;
		_roleField = Parts.Field("Role", _role);
		_holderNote.Style = Parts.Style("Muted");

		_save.Clicked += async (_, _) => await SaveAsync();

		var cancel = new Button { Text = "Cancel", Style = Parts.Style("LightButton") };
		cancel.Clicked += async (_, _) => await Shell.Current.GoToAsync("..");

		_activeRow = new Grid
		{
			Margin = new Thickness(0, 10, 0, 0),
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
			Children =
			{
				new Label { Text = "Show in the pickers", Style = Parts.Style("FieldLabel"), VerticalOptions = LayoutOptions.Center },
				_active.Column(1)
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
								_roleField,
								_holderNote,
								_activeRow
							}
						}
					},
					new Grid
					{
						ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
						ColumnSpacing = 10,
						Children = { cancel, _save.Column(1) }
					}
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
		Title = "Change";
		_save.Text = "Save";

		var loaded = await _data.LoadAsync($"member-{id}", () => _api.GetAsync<MemberResponse>($"members/{id}"));
		var m = loaded.Value ?? (await _data.CachedAsync<List<MemberResponse>>(HouseholdParts.CacheKey))?.FirstOrDefault(x => x.Id == id);

		_notice.Show(loaded.Value == null ? loaded.Problem : null);

		if (m == null)
		{
			_save.IsEnabled = false;
			return;
		}

		_name.Text = m.Name;
		_active.IsToggled = m.IsActive;

		if (m.IsAccountHolder)
		{
			_isHolder = true;
			_roleField.IsVisible = false;
			_activeRow.IsVisible = false;
			_holderNote.IsVisible = true;
		}
		else
		{
			_role.SelectedIndex = Math.Max(0, Household.OtherRoles.ToList().IndexOf(m.Role));
		}
	}

	private async Task SaveAsync()
	{
		var name = Counterparties.Clean(_name.Text);

		_nameError.Show(name.Length == 0 ? "Enter a name." : null);

		if (_nameError.IsVisible)
			return;

		var request = new MemberRequest
		{
			Name = name,
			Role = _isHolder ? HouseholdRole.AccountHolder : Household.OtherRoles[Math.Max(0, _role.SelectedIndex)],
			IsActive = _isHolder || _active.IsToggled
		};

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			var result = _id == null
				? await _changes.SendAsync<MemberResponse>(HttpMethod.Post, "members", request, $"New: {name}", HouseholdParts.Group)
				: await _changes.SendAsync<MemberResponse>(HttpMethod.Put, $"members/{_id}", request, $"Changes to {name}", HouseholdParts.Group);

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
