using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// A new project or changes to one, with the website form's fields:
/// name, status, budget, currency, personal or business, and the asset
/// it builds. Offline, it waits to be sent.
/// </summary>
public sealed class ProjectFormPage : ContentPage, IQueryAttributable
{
	private static readonly ProjectStatus[] Statuses = Enum.GetValues<ProjectStatus>();
	private static readonly ProjectKind[] Kinds = Enum.GetValues<ProjectKind>();
	private static readonly Currency[] Currencies = Enum.GetValues<Currency>();

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Changes _changes;
	private readonly Session _session;

	private readonly Entry _name = new() { Placeholder = "e.g. Building the cottage", MaxLength = Projects.MaxName };
	private readonly Picker _status = new() { Title = "Status" };
	private readonly Picker _kind = new() { Title = "Kind" };
	private readonly Entry _budget = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly Picker _currency = new() { Title = "Currency" };
	private readonly Picker _holding = new() { Title = "The asset it builds" };
	private readonly Editor _notes = new() { Placeholder = "Optional", AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = 70 };

	private readonly Label _nameError = Parts.ErrorLabel();
	private readonly Label _budgetError = Parts.ErrorLabel();
	private readonly Notice _notice = new();
	private readonly Button _save = new() { Text = "Add project" };

	private IDictionary<string, object> _query = new Dictionary<string, object>();
	private List<HoldingResponse> _assets = [];
	private bool _started;
	private int? _id;

	public ProjectFormPage(ApiClient api, DataStore data, Changes changes, Session session)
	{
		_api = api;
		_data = data;
		_changes = changes;
		_session = session;

		Title = "New project";

		foreach (var s in Statuses)
			_status.Items.Add(ProjectsRoutes.Words(s));

		_kind.Items.Add("Personal: spending only");
		_kind.Items.Add("Business: sales and costs");

		foreach (var c in Currencies)
			_currency.Items.Add(c.ToString());

		_status.SelectedIndex = Array.IndexOf(Statuses, ProjectStatus.Active);
		_kind.SelectedIndex = 0;
		_currency.SelectedIndex = Math.Max(0, Array.IndexOf(Currencies, _session.Me?.ReportingCurrency ?? Currency.USD));
		_save.Clicked += async (_, _) => await SaveAsync();

		var cancel = new Button { Text = "Cancel", Style = Parts.Style("LightButton") };
		cancel.Clicked += async (_, _) => await Shell.Current.GoToAsync("..");

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Spacing = 14,
				Children =
				{
					_notice,
					new Label { Text = "A budget for something you are building or running. Its money comes from the entries you tag to it.", Style = Parts.Style("Secondary") },
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Children =
							{
								Parts.Field("Name", _name, error: _nameError),
								Parts.Field("Status", _status),
								Parts.Field("Budget", _budget, "What it should cost in all. Leave it empty for no budget.", _budgetError),
								Parts.Field("Currency", _currency, "Entries in other currencies count at the rate on their date."),
								Parts.Field("Kind", _kind, "A business project also takes its sales in. What you take out for yourself is a transfer, so it counts as neither."),
								Parts.Field("The asset it builds", _holding, "Optional. Its spending is added to that asset's cost, so the asset shows what it has gained or lost."),
								Parts.Field("Notes", _notes)
							}
						}
					},
					new Grid
					{
						Margin = new Thickness(0, 6, 0, 0),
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

		_assets = ((await _data.LoadAsync(HoldingsPage.Group, () => _api.GetAsync<List<HoldingResponse>>("holdings"))).Value ?? [])
			.Where(h => h.Kind == HoldingKind.Asset)
			.ToList();

		int? holdingId = null;

		if (_query.TryGetValue("id", out var id))
			holdingId = await LoadAsync(int.Parse(id.ToString()!));

		FillAssets(holdingId);
	}

	private void FillAssets(int? keep)
	{
		_assets = _assets.Where(h => !h.IsClosed || h.Id == keep).OrderBy(h => h.Name).ToList();

		_holding.Items.Clear();
		_holding.Items.Add("None");

		foreach (var h in _assets)
			_holding.Items.Add($"{h.Name} ({h.Currency})");

		_holding.SelectedIndex = keep is { } k ? _assets.FindIndex(h => h.Id == k) + 1 : 0;
	}

	private async Task<int?> LoadAsync(int id)
	{
		_id = id;
		_save.Text = "Save changes";

		var loaded = await _data.LoadAsync(ProjectsRoutes.CacheKeyOf(id), () => _api.GetAsync<ProjectDetailResponse>($"projects/{id}"));
		var p = loaded.Value?.Project
			?? (await _data.CachedAsync<List<ProjectResponse>>(ProjectsRoutes.ListKey))?.FirstOrDefault(x => x.Id == id);

		_notice.Show(loaded.Problem);

		if (p == null)
		{
			_save.IsEnabled = false;
			return null;
		}

		Title = "Edit " + p.Name;
		_name.Text = p.Name;
		_status.SelectedIndex = Array.IndexOf(Statuses, p.Status);
		_kind.SelectedIndex = Array.IndexOf(Kinds, p.Kind);
		_budget.Text = p.Budget > 0 ? Parts.AmountText(p.Budget) : null;
		_currency.SelectedIndex = Array.IndexOf(Currencies, p.Currency);
		_notes.Text = p.Notes;

		return p.HoldingId;
	}

	private async Task SaveAsync()
	{
		var name = _name.Text?.Trim() ?? string.Empty;
		var budget = 0m;

		_nameError.Show(name.Length == 0 ? "Give the project a name." : null);
		_budgetError.Show(!string.IsNullOrWhiteSpace(_budget.Text) && (!Parts.TryAmount(_budget.Text, out budget) || budget < 0)
			? "Enter a budget of zero or more."
			: null);

		if (_nameError.IsVisible || _budgetError.IsVisible)
			return;

		var request = new ProjectRequest
		{
			Name = name,
			Status = Statuses[Math.Max(0, _status.SelectedIndex)],
			Kind = Kinds[Math.Max(0, _kind.SelectedIndex)],
			Budget = budget,
			Currency = Currencies[Math.Max(0, _currency.SelectedIndex)],
			HoldingId = _holding.SelectedIndex > 0 ? _assets[_holding.SelectedIndex - 1].Id : null,
			Notes = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim()
		};

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			if (_id == null)
			{
				var result = await _changes.SendAsync<ProjectDetailResponse>(HttpMethod.Post, "projects", request, $"New project: {name}", ProjectsRoutes.Group);

				PlanParts.Saved(result.Queued, "Project saved");

				await Shell.Current.GoToAsync(result.Value is { } saved && !result.Queued
					? $"../{ProjectsRoutes.Project}?id={saved.Project.Id}"
					: "..");
			}
			else
			{
				var result = await _changes.SendAsync<ProjectDetailResponse>(HttpMethod.Put, $"projects/{_id}", request, $"Changes to {name}", $"project:{_id}");

				PlanParts.Saved(result.Queued, "Project saved");

				await Shell.Current.GoToAsync("..");
			}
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
