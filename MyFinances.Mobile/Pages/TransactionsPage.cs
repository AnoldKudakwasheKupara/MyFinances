using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Everything that came in, went out or moved, searched and filtered
/// as on the website, with what is still waiting to reach the server
/// at the top.
/// </summary>
public sealed class TransactionsPage : ContentPage, IQueryAttributable
{
	private const string CacheKey = "transactions";

	private static readonly (string Text, TransactionType? Type)[] TypeChoices =
	[
		("All types", null),
		("Income", TransactionType.Income),
		("Expense", TransactionType.Expense),
		("Transfer", TransactionType.Transfer),
		("Debt received", TransactionType.DebtIn),
		("Debt paid", TransactionType.DebtOut)
	];

	private static readonly string[] Periods = ["Any time", "This month", "Last month", "Last 3 months", "This year"];

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;
	private readonly SyncService _sync;

	private readonly Notice _notice = new();
	private readonly Entry _search = new() { Placeholder = "Description, notes or category", ReturnType = ReturnType.Search };
	private readonly Picker _type = new() { Title = "Type" };
	private readonly Picker _account = new() { Title = "Account" };
	private readonly Picker _category = new() { Title = "Category" };
	private readonly Picker _member = new() { Title = "Spent by" };
	private readonly VerticalStackLayout _memberField;
	private readonly Picker _projectFilter = new() { Title = "Project" };
	private readonly VerticalStackLayout _projectFilterField;
	private List<ProjectResponse> _projects = [];
	private readonly Picker _period = new() { Title = "Period" };
	private readonly VerticalStackLayout _filters = new() { IsVisible = false };
	private readonly Button _filterButton = new() { FontFamily = "FA", Text = Icons.Filter, WidthRequest = 52 };
	private readonly VerticalStackLayout _pending = new() { Spacing = 10 };
	private readonly Label _summary = new() { VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
	private readonly Grid _summaryRow = new() { IsVisible = false };
	private readonly VerticalStackLayout _rows = new();
	private readonly Border _list;
	private readonly Label _count = new();
	private readonly Button _more = new() { Text = "Load more", IsVisible = false };
	private readonly VerticalStackLayout _busy = Kit.Skeleton();
	private readonly RefreshView _refresher;

	private List<AccountResponse> _accounts = [];
	private List<CategoryResponse> _categories = [];
	private List<MemberResponse> _members = [];
	private TransactionQuery _query = new();
	private int _loaded;
	private bool _ready;

	public TransactionsPage(ApiClient api, DataStore data, Session session, SyncService sync)
	{
		_api = api;
		_data = data;
		_session = session;
		_sync = sync;

		Title = "Transactions";

		foreach (var (text, _) in TypeChoices)
			_type.Items.Add(text);

		foreach (var p in Periods)
			_period.Items.Add(p);

		_type.SelectedIndex = _period.SelectedIndex = 0;

		_search.Completed += async (_, _) => await ReloadAsync();
		_filterButton.Style = Parts.Style("LightButton");
		_filterButton.Clicked += (_, _) => _filters.IsVisible = !_filters.IsVisible;
		_more.Style = Parts.Style("LightButton");
		_more.Clicked += async (_, _) => await LoadPageAsync(_query.Page + 1);

		foreach (var picker in new[] { _type, _account, _category, _member, _projectFilter, _period })
			picker.SelectedIndexChanged += async (_, _) => { if (_ready) await ReloadAsync(); };

		var clear = Parts.SmallButton("Clear filters", async () =>
		{
			_ready = false;
			_search.Text = string.Empty;
			_type.SelectedIndex = _account.SelectedIndex = _category.SelectedIndex = _member.SelectedIndex = _projectFilter.SelectedIndex = _period.SelectedIndex = 0;
			_ready = true;
			await ReloadAsync();
		});

		_filters.Children.Add(Parts.Field("Type", _type));
		_filters.Children.Add(Parts.Field("Account", _account));
		_filters.Children.Add(Parts.Field("Category", _category));
		_memberField = Parts.Field("Spent by", _member);
		_filters.Children.Add(_memberField);
		_projectFilterField = Parts.Field("Project", _projectFilter);
		_filters.Children.Add(_projectFilterField);
		_filters.Children.Add(Parts.Field("Period", _period));
		_filters.Children.Add(clear);

		// While folded, the filters in use show as one line.
		_summary.Style = Parts.Style("Secondary");
		_summaryRow.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
		_summaryRow.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		_summaryRow.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
		_summaryRow.ColumnSpacing = 8;
		_summaryRow.Children.Add(new Label { Text = Icons.Filter, Style = Parts.Style("Icon"), FontSize = 12 });
		_summaryRow.Children.Add(_summary.Column(1));
		_summaryRow.Children.Add(Parts.SmallButton("Clear", async () =>
		{
			_ready = false;
			_search.Text = string.Empty;
			_type.SelectedIndex = _account.SelectedIndex = _category.SelectedIndex = _member.SelectedIndex = _period.SelectedIndex = 0;
			_ready = true;
			await ReloadAsync();
		}).Column(2));

		_count.Style = Parts.Style("Muted");

		_list = new Border
		{
			Style = Parts.Style("Card"),
			Padding = 0,
			Content = _rows
		};

		var content = new VerticalStackLayout
		{
			Padding = new Thickness(16, 16, 16, 96),
			Spacing = 14,
			Children =
			{
				_notice,
				new Grid
				{
					ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
					ColumnSpacing = 8,
					Children =
					{
						new Border
						{
							Style = Parts.Style("Field"),
							Content = new Grid
							{
								ColumnDefinitions = { new(new GridLength(24)), new(GridLength.Star) },
								Children =
								{
									new Label { Text = Icons.Search, Style = Parts.Style("Icon"), FontSize = 13, TextColor = ViewModels.Palette.Muted },
									_search.Column(1)
								}
							}
						},
						_filterButton.Column(1)
					}
				},
				_summaryRow,
				_filters,
				_pending,
				_busy,
				_count,
				_list,
				_more
			}
		};

		_refresher = new RefreshView { Content = new ScrollView { Content = content } };
		_refresher.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#FAF9F6"), Color.FromArgb("#111517"));
		_refresher.Refreshing += async (_, _) =>
		{
			_sync.Kick();
			await ReloadAsync();
			_refresher.IsRefreshing = false;
		};

		// The gold round button: quick add, the fast way to record money in and out.
		Content = Kit.WithFab(_refresher, Kit.OpenQuickAdd, "Add a transaction");

		Kit.AddSyncSign(this, _sync);
		Kit.AddInfo(this, "Everything that came in, went out or moved between your accounts. " +
			"Swipe a transaction left to edit or delete it; search and filters are at the top.");

		_sync.Changed += () => _ = ShowPendingAsync();
		_sync.Sent += () => _ = ReloadAsync();
		Amounts.Changed += () => MainThread.BeginInvokeOnMainThread(() => _ = LoadPageAsync(1));
	}

	/// <summary>Opened with a filter: from an account, or a dashboard tile.</summary>
	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		_query = new TransactionQuery();

		if (query.TryGetValue("accountId", out var account))
			_query.AccountId = int.Parse(account.ToString()!);

		if (query.TryGetValue("categoryId", out var category) && int.TryParse(category.ToString(), out var c))
			_query.CategoryId = c;

		if (query.TryGetValue("spenderId", out var spender) && int.TryParse(spender.ToString(), out var s))
			_query.SpenderId = s;

		if (query.TryGetValue("projectId", out var project) && int.TryParse(project.ToString(), out var pr))
			_query.ProjectId = pr;

		if (query.TryGetValue("type", out var type) && Enum.TryParse<TransactionType>(type.ToString(), out var t))
			_query.Type = t;

		if (query.TryGetValue("from", out var from) && DateOnly.TryParse(from.ToString(), out var f))
			_query.From = f;

		if (query.TryGetValue("to", out var to) && DateOnly.TryParse(to.ToString(), out var d))
			_query.To = d;

		_ready = false;
		query.Clear();
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		await LoadChoicesAsync();
		await ShowPendingAsync();
		await LoadPageAsync(1);
	}

	/// <summary>The accounts and categories the filters offer, with the opening filter picked.</summary>
	private async Task LoadChoicesAsync()
	{
		_ready = false;

		_accounts = (await _data.LoadAsync("accounts", _api.AccountsAsync)).Value ?? _accounts;
		_categories = (await _data.LoadAsync("categories", _api.CategoriesAsync)).Value ?? _categories;
		_members = (await _data.LoadAsync(HouseholdParts.CacheKey, () => _api.GetAsync<List<MemberResponse>>("members"))).Value ?? _members;
		_projects = (await _data.LoadAsync(ProjectsRoutes.ListKey, () => _api.GetAsync<List<ProjectResponse>>("projects"))).Value ?? _projects;

		_projectFilter.Items.Clear();
		_projectFilter.Items.Add("Any project");
		foreach (var p in _projects)
			_projectFilter.Items.Add(p.Name);

		_projectFilterField.IsVisible = _projects.Count > 0 || _query.ProjectId != null;
		_projectFilter.SelectedIndex = _query.ProjectId is { } pid ? _projects.FindIndex(p => p.Id == pid) + 1 : 0;

		_account.Items.Clear();
		_account.Items.Add("All accounts");
		foreach (var a in _accounts)
			_account.Items.Add(a.Name);

		_category.Items.Clear();
		_category.Items.Add("All categories");
		foreach (var c in _categories)
			_category.Items.Add($"{c.Name} ({c.Kind.ToString().ToLowerInvariant()})");

		_member.Items.Clear();
		_member.Items.Add("Everyone");
		foreach (var m in _members)
			_member.Items.Add(m.Name);

		// Only worth a filter once there is more than one person.
		_memberField.IsVisible = _members.Count > 1 || _query.SpenderId != null;

		_member.SelectedIndex = _query.SpenderId is { } sid ? _members.FindIndex(m => m.Id == sid) + 1 : 0;
		_account.SelectedIndex = _query.AccountId is { } id ? _accounts.FindIndex(a => a.Id == id) + 1 : 0;
		_category.SelectedIndex = _query.CategoryId is { } cid ? _categories.FindIndex(c => c.Id == cid) + 1 : 0;
		_type.SelectedIndex = Array.FindIndex(TypeChoices, c => c.Type == _query.Type);
		_search.Text = _query.Q;

		if (_query.From != null || _query.To != null)
		{
			// A range from elsewhere (a dashboard period) shows as it came.
			if (!_period.Items.Contains("As chosen"))
				_period.Items.Add("As chosen");

			_period.SelectedIndex = _period.Items.Count - 1;
		}
		else
		{
			_period.SelectedIndex = 0;
		}

		_filters.IsVisible = false;
		_ready = true;
	}

	private Task ReloadAsync()
	{
		var today = DateOnly.FromDateTime(DateTime.Today);
		var month = new DateOnly(today.Year, today.Month, 1);

		var (from, to) = (_period.SelectedItem as string) switch
		{
			"This month" => (month, month.AddMonths(1).AddDays(-1)),
			"Last month" => (month.AddMonths(-1), month.AddDays(-1)),
			"Last 3 months" => (month.AddMonths(-2), month.AddMonths(1).AddDays(-1)),
			"This year" => (new DateOnly(today.Year, 1, 1), new DateOnly(today.Year, 12, 31)),
			"As chosen" => (_query.From, _query.To),
			_ => ((DateOnly?)null, (DateOnly?)null)
		};

		_query = new TransactionQuery
		{
			Q = string.IsNullOrWhiteSpace(_search.Text) ? null : _search.Text.Trim(),
			Type = TypeChoices[Math.Max(0, _type.SelectedIndex)].Type,
			AccountId = _account.SelectedIndex > 0 ? _accounts[_account.SelectedIndex - 1].Id : null,
			CategoryId = _category.SelectedIndex > 0 ? _categories[_category.SelectedIndex - 1].Id : null,
			SpenderId = _member.SelectedIndex > 0 ? _members[_member.SelectedIndex - 1].Id : null,
			ProjectId = _projectFilter.SelectedIndex > 0 ? _projects[_projectFilter.SelectedIndex - 1].Id : null,
			From = from,
			To = to
		};

		return LoadPageAsync(1);
	}

	private bool Filtered =>
		_query.Q != null || _query.Type != null || _query.AccountId != null ||
		_query.CategoryId != null || _query.SpenderId != null || _query.ProjectId != null || _query.From != null || _query.To != null;

	/// <summary>"Expense · 01 Dec 2026 – 31 Dec 2026 · CABS current".</summary>
	private void ShowSummary()
	{
		var parts = new List<string>();
		var format = _session.Me?.DateFormat;

		if (_query.Q != null)
			parts.Add($"“{_query.Q}”");

		if (_query.Type is { } type)
			parts.Add(type.Text());

		if (_query.From != null || _query.To != null)
			parts.Add($"{(_query.From is { } f ? Display.Date(f, format) : "…")} – {(_query.To is { } t ? Display.Date(t, format) : "…")}");

		if (_query.AccountId is { } a)
			parts.Add(_accounts.FirstOrDefault(x => x.Id == a)?.Name ?? "one account");

		if (_query.CategoryId is { } c)
			parts.Add(_categories.FirstOrDefault(x => x.Id == c)?.Name ?? "one category");

		if (_query.SpenderId is { } m)
			parts.Add("spent by " + (_members.FirstOrDefault(x => x.Id == m)?.Name ?? "one person"));

		if (_query.ProjectId is { } pj)
			parts.Add(_projects.FirstOrDefault(x => x.Id == pj)?.Name ?? "one project");

		_summary.Text = string.Join(" · ", parts);
		_summaryRow.IsVisible = parts.Count > 0;
	}

	private async Task LoadPageAsync(int page)
	{
		_query.Page = page;
		ShowSummary();

		_busy.IsVisible = page == 1 && _rows.Children.Count == 0;
		_more.IsEnabled = false;

		// Only the unfiltered list is kept for offline use.
		var result = Filtered || page > 1
			? await _data.LoadAsync($"transactions-filtered", () => _api.TransactionsAsync(_query))
			: await _data.LoadAsync(CacheKey, () => _api.TransactionsAsync(_query));

		_busy.IsVisible = false;
		_more.IsEnabled = true;

		var shown = result.Value;

		if (result.FromCache && Filtered)
		{
			_notice.Show("You're offline, so searching and filters wait for a connection.");
			shown = null;
		}
		else
		{
			_notice.Show(result.Problem);
		}

		if (shown == null)
		{
			_list.IsVisible = _rows.Children.Count > 0;
			_more.IsVisible = false;
			return;
		}

		if (page == 1)
		{
			_rows.Children.Clear();
			_loaded = 0;
		}

		foreach (var t in shown.Items)
		{
			if (_rows.Children.Count > 0)
				_rows.Children.Add(new BoxView { Style = Parts.Style("Rule") });

			_rows.Children.Add(Row(t));
		}

		_loaded += shown.Items.Count;
		_more.IsVisible = shown.Page < shown.TotalPages;
		_list.IsVisible = _loaded > 0;

		_count.Text = shown.TotalCount == 0
			? Filtered ? "Nothing matches these filters." : "No transactions yet. Record your first with the + button."
			: shown.TotalCount == 1 ? "1 transaction" : $"{shown.TotalCount:N0} transactions";
	}

	/// <summary>
	/// A transaction row that swipes left to show Edit and Delete. Entries
	/// made by a bill, debt or goal are changed there, so they don't swipe.
	/// </summary>
	private View Row(TransactionResponse t)
	{
		var row = Parts.TransactionRow(t, _session.Me?.DateFormat,
			() => Shell.Current.GoToAsync($"{AppShell.Routes.Transaction}?id={t.Id}"), _query.AccountId);

		row.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#FFFFFF"), Color.FromArgb("#1A1F22"));

		if (!TransactionActions.Editable(t))
			return row;

		var swipe = new SwipeView { Content = row };

		var edit = new SwipeItem
		{
			Text = "Edit",
			BackgroundColor = Color.FromArgb("#10675D"),
			IconImageSource = new FontImageSource { FontFamily = "FA", Glyph = Icons.Pen, Color = Colors.White, Size = 16 }
		};
		edit.Invoked += async (_, _) => await TransactionActions.EditAsync(t);

		var delete = new SwipeItem
		{
			Text = "Delete",
			BackgroundColor = Color.FromArgb("#C02B2B"),
			IconImageSource = new FontImageSource { FontFamily = "FA", Glyph = Icons.Trash, Color = Colors.White, Size = 16 }
		};
		delete.Invoked += (_, _) =>
		{
			// Gone from the list at once; Undo brings it back.
			swipe.IsVisible = false;
			TransactionActions.DeleteWithUndo(_sync, t, restore: () => swipe.IsVisible = true);
		};

		swipe.RightItems = new SwipeItems { edit, delete };
		SemanticProperties.SetHint(row, "Swipe left to edit or delete");

		return swipe;
	}

	/// <summary>What is waiting to be sent, and anything the server turned down.</summary>
	private async Task ShowPendingAsync()
	{
		var ops = await _sync.Outbox.AllAsync();

		_pending.Children.Clear();

		if (ops.Count == 0)
			return;

		_pending.Children.Add(new Label
		{
			Text = ops.Any(o => o.Failed) ? "NEEDS YOUR ATTENTION" : "WAITING TO SEND",
			Style = Parts.Style("Eyebrow")
		});

		foreach (var op in ops)
		{
			Func<Task>? edit = op.Kind is OperationKind.CreateTransaction or OperationKind.UpdateTransaction
				? () => Shell.Current.GoToAsync($"{AppShell.Routes.TransactionForm}?pending={op.Id}")
				: null;

			_pending.Children.Add(Parts.PendingRow(op, edit,
				async () =>
				{
					await _sync.Outbox.RetryAsync(op.Id);
					_sync.Kick();
				},
				async () =>
				{
					if (await DisplayAlertAsync("Discard this change?", "It will not reach the server.", "Discard", "Keep"))
						await _sync.Outbox.DiscardAsync(op.Id);
				}));
		}
	}
}
