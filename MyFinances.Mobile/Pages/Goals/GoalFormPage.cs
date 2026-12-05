using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// A new savings goal or changes to one, with the website's fields.
/// Without a connection the change waits in the outbox and the goals
/// list shows it as waiting to send.
/// </summary>
public sealed class GoalFormPage : ContentPage, IQueryAttributable
{
	private static readonly GoalStatus[] Statuses = Enum.GetValues<GoalStatus>();
	private static readonly GoalKind[] Kinds = Enum.GetValues<GoalKind>();

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Changes _changes;
	private readonly Session _session;

	private readonly Notice _notice = new();
	private readonly Entry _name = new() { Placeholder = "e.g. Emergency Fund", MaxLength = 80 };
	private readonly Picker _icon = new() { Title = "Icon" };
	private readonly Picker _kind = new() { Title = "Kind" };
	private readonly Label _kindHint = new() { Style = Parts.Style("Muted") };
	private readonly DatePicker _due = new() { Format = "dd MMM yyyy" };
	private readonly VerticalStackLayout _dueField;
	private readonly Entry _cover = new() { Keyboard = Keyboard.Numeric, Text = Savings.DefaultCoverMonths.ToString(), MaxLength = 2 };
	private readonly VerticalStackLayout _coverField;
	private readonly Label _coverError = Parts.ErrorLabel();
	private readonly Entry _target = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly Picker _currency = PlanParts.CurrencyPicker();
	private readonly CheckBox _hasDate = new() { VerticalOptions = LayoutOptions.Center };
	private readonly DatePicker _date = new() { Format = "dd MMM yyyy" };
	private readonly Border _dateBox;
	private readonly Picker _account = new() { Title = "Kept in account" };
	private readonly Picker _status = new() { Title = "Status" };
	private readonly VerticalStackLayout _statusField;
	private readonly Editor _description = new() { Placeholder = "Optional", AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = 70, MaxLength = 500 };

	private readonly Label _nameError = Parts.ErrorLabel();
	private readonly Label _targetError = Parts.ErrorLabel();
	private readonly Button _save = new() { Text = "Create goal" };

	private List<GoalIdea> _ideas = [];
	private List<AccountResponse> _accounts = [];
	private IDictionary<string, object> _query = new Dictionary<string, object>();
	private bool _started;
	private int? _id;

	public GoalFormPage(ApiClient api, DataStore data, Changes changes, Session session)
	{
		_api = api;
		_data = data;
		_changes = changes;
		_session = session;

		Title = "New goal";

		foreach (var s in Statuses)
			_status.Items.Add(s.Text());

		foreach (var k in Kinds)
			_kind.Items.Add(Savings.Text(k));

		_kind.SelectedIndex = 0;
		_due.Date = DateTime.Today.AddMonths(6);
		_dueField = Parts.Field("Due date", new Border { Style = Parts.Style("Field"), Content = _due },
			"When the money is needed. Each cycle sets aside what remains ÷ the months left.");
		_coverField = Parts.Field("Months of cover", _cover,
			"The suggested target is these months × your plan's essentials (needs, household and debt repayment).", _coverError);
		_kind.SelectedIndexChanged += (_, _) => ShowKind();
		ShowKind();

		_date.Date = DateTime.Today.AddYears(1);
		_dateBox = new Border { Style = Parts.Style("Field"), Content = _date, IsVisible = false };
		_hasDate.CheckedChanged += (_, e) => _dateBox.IsVisible = e.Value;

		_statusField = Parts.Field("Status", _status);
		_statusField.IsVisible = false;

		_save.Clicked += async (_, _) => await SaveAsync();

		var cancel = new Button { Text = "Cancel", Style = Parts.Style("LightButton") };
		cancel.Clicked += async (_, _) => await Shell.Current.GoToAsync("..");

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Spacing = 12,
				Children =
				{
					_notice,
					new Label
					{
						Text = "If the money lives in its own savings account, pick it: contributions from other accounts are then recorded as transfers into it.",
						Style = Parts.Style("Secondary")
					},
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Children =
							{
								Parts.Field("Goal", _name, error: _nameError),
								Parts.Field("Kind", _kind),
								_kindHint,
								_dueField,
								_coverField,
								Parts.Field("Icon", _icon),
								Parts.Field("Target amount", _target, error: _targetError),
								Parts.Field("Currency", _currency),
								new HorizontalStackLayout
								{
									Margin = new Thickness(0, 10, 0, 0),
									Children =
									{
										_hasDate,
										new Label { Text = "Has a target date", Style = Parts.Style("Secondary"), VerticalOptions = LayoutOptions.Center }
									}
								},
								_dateBox,
								Parts.Field("Kept in account", _account, "Must be in the goal's currency."),
								_statusField,
								Parts.Field("Description", _description)
							}
						}
					},
					new Grid
					{
						Margin = new Thickness(0, 8, 0, 0),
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

		_ideas = (await _data.LoadAsync("goal-ideas", () => _api.GetAsync<List<GoalIdea>>("goals/ideas"))).Value ?? [];
		_accounts = (await _data.LoadAsync("accounts", () => _api.GetAsync<List<AccountResponse>>("accounts"))).Value ?? [];

		var icon = "piggy-bank";
		int? accountId = null;

		if (_query.TryGetValue("id", out var id))
		{
			_id = int.Parse(id.ToString()!);
			Title = "Edit goal";
			_save.Text = "Save changes";
			_statusField.IsVisible = true;

			var loaded = await _data.LoadAsync(GoalParts.CacheKey(_id.Value), () => _api.GetAsync<GoalDetailResponse>($"goals/{_id}"));

			if (loaded.Value is not { } detail)
			{
				_notice.Show(loaded.Problem ?? "This goal could not be loaded.", Icons.Warning);
				_save.IsEnabled = false;
				return;
			}

			var g = detail.Goal;
			icon = g.Icon;
			accountId = g.AccountId;
			_name.Text = g.Name;
			_target.Text = Parts.AmountText(g.TargetAmount);
			_currency.SelectedIndex = Array.IndexOf(PlanParts.Currencies, g.Currency);
			_hasDate.IsChecked = g.TargetDate != null;
			_date.Date = (g.TargetDate ?? PlanParts.Today.AddYears(1)).ToDateTime(TimeOnly.MinValue);
			_status.SelectedIndex = Array.IndexOf(Statuses, g.Status);
			_description.Text = g.Description;
			_kind.SelectedIndex = Array.IndexOf(Kinds, g.Kind);

			if (g.DueDate is { } due)
				_due.Date = due.ToDateTime(TimeOnly.MinValue);

			if (g.CoverMonths is { } cover)
				_cover.Text = cover.ToString();
		}
		else
		{
			if (_session.Me?.ReportingCurrency is { } currency)
				_currency.SelectedIndex = Array.IndexOf(PlanParts.Currencies, currency);

			// Started from one of the ideas: its name, unless it is "Something else".
			if (_query.TryGetValue("idea", out var idea))
			{
				var example = Uri.UnescapeDataString(idea.ToString()!);
				var pick = _ideas.FirstOrDefault(i => i.Example == example);

				if (pick != null)
				{
					icon = pick.Icon;
					_name.Text = pick.Example == "Something else" ? string.Empty : pick.Example;
				}
			}

			// Started from a sinking fund's template, or as the emergency fund.
			if (_query.TryGetValue("template", out var key) && Savings.Templates.FirstOrDefault(t => t.Key == key.ToString()) is { } template)
			{
				icon = template.Icon;
				_name.Text = template.Name;
				_kind.SelectedIndex = Array.IndexOf(Kinds, GoalKind.SinkingFund);
				_description.Text = template.Hint;
			}
			else if (_query.TryGetValue("kind", out var kind) && Enum.TryParse<GoalKind>(kind.ToString(), out var picked))
			{
				_kind.SelectedIndex = Array.IndexOf(Kinds, picked);

				if (picked == GoalKind.Emergency)
				{
					icon = "shield-check";
					_name.Text = "Emergency fund";

					if (_query.TryGetValue("target", out var suggested) && Parts.TryAmount(suggested.ToString(), out var amount) && amount > 0)
						_target.Text = Parts.AmountText(amount);
				}
			}
		}

		FillIcons(icon);
		FillAccounts(accountId);
	}

	/// <summary>Only the fields the kind needs: a due date for a sinking fund, months of cover for an emergency fund.</summary>
	private void ShowKind()
	{
		var kind = Kinds[Math.Max(0, _kind.SelectedIndex)];

		_dueField.IsVisible = kind == GoalKind.SinkingFund;
		_coverField.IsVisible = kind == GoalKind.Emergency;
		_kindHint.Text = kind switch
		{
			GoalKind.Emergency => "Sits first, so planned saving fills it before other goals. Goals never draw on an account balance by themselves.",
			GoalKind.SinkingFund => "For a cost that comes round, such as school fees or insurance. Its share is set aside each cycle before other goals.",
			_ => "Planned saving reaches goals in their order. Goals never draw on an account balance by themselves."
		};
	}

	/// <summary>The ideas' and the sinking fund templates' icons, shown by their names, as the website's select.</summary>
	private void FillIcons(string icon)
	{
		_ideas = _ideas
			.Concat(Savings.Templates.Select(t => new GoalIdea(t.Icon, t.Name)))
			.DistinctBy(i => i.Icon)
			.ToList();

		if (_ideas.All(i => i.Icon != icon))
			_ideas.Add(new GoalIdea(icon, icon == "piggy-bank" ? "Something else" : icon));

		_icon.Items.Clear();
		foreach (var i in _ideas)
			_icon.Items.Add(i.Example);

		var index = _ideas.FindIndex(i => i.Icon == icon);
		_icon.SelectedIndex = index >= 0 ? index : _ideas.FindIndex(i => i.Icon == "piggy-bank");
	}

	/// <summary>Active accounts, and the goal's own even if archived since.</summary>
	private void FillAccounts(int? accountId)
	{
		_accounts = _accounts.Where(a => !a.IsArchived || a.Id == accountId).OrderBy(a => a.Name).ToList();

		_account.Items.Clear();
		_account.Items.Add("Not in an account of its own");

		foreach (var a in _accounts)
			_account.Items.Add($"{a.Name} ({a.Currency})");

		_account.SelectedIndex = accountId is { } picked ? _accounts.FindIndex(a => a.Id == picked) + 1 : 0;
	}

	private async Task SaveAsync()
	{
		var name = _name.Text?.Trim() ?? string.Empty;
		var target = 0m;

		_nameError.Show(name.Length == 0 ? "The Goal field is required." : null);
		_targetError.Show(!Parts.TryAmount(_target.Text, out target) || target < 0.01m || target > 9_999_999_999_999m
			? "Enter a target above zero."
			: null);

		var kind = Kinds[Math.Max(0, _kind.SelectedIndex)];
		var cover = Savings.DefaultCoverMonths;

		_coverError.Show(kind == GoalKind.Emergency && (!int.TryParse(_cover.Text, out cover) || cover < 1 || cover > Savings.MaxCoverMonths)
			? $"Enter 1 to {Savings.MaxCoverMonths} months."
			: null);

		if (_nameError.IsVisible || _targetError.IsVisible || _coverError.IsVisible)
			return;

		var request = new GoalRequest
		{
			Name = name,
			Description = string.IsNullOrWhiteSpace(_description.Text) ? null : _description.Text.Trim(),
			TargetAmount = target,
			Currency = PlanParts.PickedCurrency(_currency),
			TargetDate = _hasDate.IsChecked ? DateOnly.FromDateTime(_date.Date ?? DateTime.Today) : null,
			AccountId = _account.SelectedIndex > 0 ? _accounts[_account.SelectedIndex - 1].Id : null,
			Status = _id == null ? GoalStatus.Active : Statuses[Math.Max(0, _status.SelectedIndex)],
			Icon = _icon.SelectedIndex >= 0 ? _ideas[_icon.SelectedIndex].Icon : "piggy-bank",
			Kind = kind,
			DueDate = kind == GoalKind.SinkingFund ? DateOnly.FromDateTime(_due.Date ?? DateTime.Today) : null,
			CoverMonths = kind == GoalKind.Emergency ? cover : null
		};

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			var result = _id == null
				? await _changes.SendAsync<GoalDetailResponse>(HttpMethod.Post, "goals", request, $"New goal: {name}", GoalParts.Group)
				: await _changes.SendAsync<GoalDetailResponse>(HttpMethod.Put, $"goals/{_id}", request, $"Changes to {name}", GoalParts.Group);

			PlanParts.Saved(result.Queued, "Goal saved");

			if (_id == null && result.Value is { } created)
				await Shell.Current.GoToAsync($"../{PlanRoutes.Goal}?id={created.Goal.Id}");
			else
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
