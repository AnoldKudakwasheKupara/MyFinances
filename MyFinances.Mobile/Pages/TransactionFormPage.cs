using Microsoft.Maui.Controls.Shapes;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Recording an income, expense or transfer, or changing one. Every
/// save goes into the queue first and is sent at once when there is a
/// connection, so it works the same with or without signal. When the
/// server turns it down, the form stays open with the reason.
/// </summary>
public sealed class TransactionFormPage : ContentPage, IQueryAttributable
{
	private static readonly TransactionType[] Kinds = [TransactionType.Expense, TransactionType.Income, TransactionType.Transfer];

	/// <summary>The largest amount the website accepts (LedgerService.MaxAmount).</summary>
	private const decimal MaxAmount = 9_999_999_999_999m;

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;
	private readonly SyncService _sync;

	private readonly Notice _notice = new();
	private readonly Grid _typeSwitch = new() { ColumnSpacing = 6, Padding = 4 };
	private readonly Button[] _typeButtons = new Button[3];
	private readonly Entry _amount = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00", FontSize = 20, FontFamily = "MontserratBold" };
	private readonly Label _amountCurrency = new() { FontFamily = "MontserratSemiBold", VerticalOptions = LayoutOptions.Center };
	private readonly DatePicker _date = new() { Format = "dd MMM yyyy" };
	private readonly Entry _description = new() { Placeholder = "e.g. Groceries at OK Mart" };
	private readonly Picker _account = new() { Title = "Choose an account" };
	private readonly Picker _category = new() { Title = "Choose a category" };
	private readonly Picker _toAccount = new() { Title = "Choose an account" };
	private readonly Entry _received = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly Entry _payer = new() { Placeholder = "Optional: a shop, employer or relative", MaxLength = Counterparties.MaxName };
	private readonly Label _payerLabel = new() { Text = "Paid to", Style = Parts.Style("FieldLabel") };
	private readonly VerticalStackLayout _payerField;
	private List<CounterpartyResponse> _payers = [];
	private readonly Picker _spender = new() { Title = "Who spent it" };
	private readonly VerticalStackLayout _spenderField;
	private readonly Picker _intent = new() { Title = "Was it planned?" };
	// "Outside the usual arrangement": shown for an expense to someone with a standing arrangement, as in quick add.
	private readonly Switch _outside = new() { VerticalOptions = LayoutOptions.Center };
	private readonly Label _outsideHint = new() { Style = Parts.Style("Muted") };
	private readonly VerticalStackLayout _outsideField = new() { Spacing = 2, IsVisible = false };
	// True once the person picks a tag themselves: the category's last tag no longer replaces it.
	private bool _intentChosen;
	private bool _fillingIntent;
	private readonly VerticalStackLayout _intentField;
	private List<MemberResponse> _members = [];
	private readonly Picker _project = new() { Title = "Project" };
	private readonly VerticalStackLayout _projectField;
	private List<ProjectResponse> _projects = [];
	private List<(int Id, string Name)> _projectChoices = [];

	/// <summary>The project the entry has (id and name), kept even when the list is not to hand.</summary>
	private (int Id, string Name)? _projectKeep;
	private readonly Editor _notes = new() { Placeholder = "Optional", AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = 70 };

	private readonly Label _amountError = Parts.ErrorLabel();
	private readonly Label _descriptionError = Parts.ErrorLabel();
	private readonly Label _accountError = Parts.ErrorLabel();
	private readonly Label _categoryError = Parts.ErrorLabel();
	private readonly Label _toAccountError = Parts.ErrorLabel();
	private readonly Label _receivedError = Parts.ErrorLabel();

	private readonly VerticalStackLayout _categoryField;
	private readonly VerticalStackLayout _toAccountField;
	private readonly VerticalStackLayout _receivedField;
	private readonly Label _accountLabel = new() { Text = "Paid from", Style = Parts.Style("FieldLabel") };

	private readonly Label _receiptName = new() { LineBreakMode = LineBreakMode.MiddleTruncation, VerticalOptions = LayoutOptions.Center };
	private readonly Button _removeReceipt = new() { Text = "Remove", IsVisible = false };
	private readonly Button _save = new() { Text = "Save" };
	private readonly Button _delete = new() { Text = "Delete this transaction", IsVisible = false };

	private List<AccountResponse> _accounts = [];
	private List<CategoryResponse> _categories = [];
	private List<AccountResponse> _choosable = [];
	private List<CategoryResponse> _categoryChoices = [];
	private TransactionType _kind = TransactionType.Expense;

	// What is being changed: nothing (new), a transaction on the server, or a queued change.
	private int? _id;
	private Guid? _clientId;
	private Guid? _pendingId;
	private string? _existingReceipt;
	private ReceiptPick? _newReceipt;
	private bool _receiptRemoved;
	private int? _startAccountId;

	public TransactionFormPage(ApiClient api, DataStore data, Session session, SyncService sync)
	{
		_api = api;
		_data = data;
		_session = session;
		_sync = sync;

		Title = "Add transaction";

		// Expense, Income or Transfer, picked like the website's tabs.
		for (var i = 0; i < Kinds.Length; i++)
		{
			var kind = Kinds[i];
			var button = new Button
			{
				Text = kind.ToString(),
				FontSize = 14,
				Padding = new Thickness(4, 8),
				MinimumHeightRequest = 42,
				CornerRadius = 6
			};

			button.Clicked += (_, _) => SetKind(kind);
			_typeButtons[i] = button;
			_typeSwitch.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
			_typeSwitch.Children.Add(button.Column(i));
		}

		var typeBox = new Border
		{
			StrokeShape = new RoundRectangle { CornerRadius = 8 },
			StrokeThickness = 1,
			Content = _typeSwitch
		}.Themed(("#E7E3DB", "#2C3337"), ("#F8FAFC", "#161A1D"));

		_account.SelectedIndexChanged += (_, _) => AccountChanged();
		_payer.TextChanged += (_, _) => ShowOutside();
		_category.SelectedIndexChanged += (_, _) => SuggestIntent();
		_intent.SelectedIndexChanged += (_, _) =>
		{
			if (!_fillingIntent)
				_intentChosen = true;
		};
		_toAccount.SelectedIndexChanged += (_, _) => AccountChanged();

		_removeReceipt.Style = Parts.Style("LinkButton");
		_removeReceipt.TextColor = Palette.Expense;
		_removeReceipt.Clicked += (_, _) =>
		{
			_newReceipt = null;
			_receiptRemoved = _existingReceipt != null;
			ShowReceipt();
		};

		var photo = new Button { Text = "Take photo", Style = Parts.Style("LightButton"), FontSize = 14 };
		photo.Clicked += async (_, _) => await UseReceiptAsync(Receipts.TakePhotoAsync);

		var file = new Button { Text = "Choose file", Style = Parts.Style("LightButton"), FontSize = 14 };
		file.Clicked += async (_, _) => await UseReceiptAsync(Receipts.PickFileAsync);

		_save.Clicked += async (_, _) => await SaveAsync();

		_delete.Style = Parts.Style("LightButton");
		_delete.TextColor = Palette.Expense;
		_delete.Clicked += async (_, _) => await DeleteAsync();

		var cancel = new Button { Text = "Cancel", Style = Parts.Style("LightButton") };
		cancel.Clicked += async (_, _) => await Shell.Current.GoToAsync("..");

		_categoryField = Parts.Field("Category", _category, hint: "Add, rename or delete categories in More, Categories. Only you see them.", error: _categoryError);

		// Typed, or picked from the list; a new name is added when the entry is saved.
		var pickPayer = new Button
		{
			Text = Icons.Users,
			FontFamily = "FA",
			FontSize = 15,
			WidthRequest = 48,
			Padding = 0,
			Style = Parts.Style("LinkButton")
		};

		SemanticProperties.SetDescription(pickPayer, "Choose from your payers and payees");
		pickPayer.Clicked += async (_, _) => await PickPayerAsync();

		_payerField = new VerticalStackLayout
		{
			Children =
			{
				_payerLabel,
				new Border
				{
					Style = Parts.Style("Field"),
					Content = new Grid
					{
						ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
						Children = { _payer, pickPayer.Column(1) }
					}
				}
			}
		};
		// Index matches the enum: 0 not tagged (clears), 1 planned, 2 unplanned, 3 impulse.
		foreach (var intent in new[] { TransactionIntent.None, TransactionIntent.Planned, TransactionIntent.Unplanned, TransactionIntent.Impulse })
			_intent.Items.Add(Reviews.Text(intent));
		_intent.SelectedIndex = 0;
		var outsideLabel = new Label { Text = Arrangements.OutsideLabel, Style = Parts.Style("FieldLabel"), VerticalOptions = LayoutOptions.Center };
		SemanticProperties.SetDescription(_outside, Arrangements.OutsideLabel);
		_outsideField.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
			Children = { outsideLabel, _outside.Column(1) }
		});
		_outsideField.Children.Add(_outsideHint);
		_intentField = Parts.Field("Was it planned? (optional)", _intent, "Planned, unplanned or impulse. The monthly review counts each.");
		_spenderField = Parts.Field("Spent by", _spender, "Who in the household spent it. Manage the list under More, Household.");
		_projectField = Parts.Field("Project (optional)", _project, "Spending can go to any project; money coming in only to a business one, as its sales.");
		_project.SelectedIndexChanged += (_, _) =>
		{
			if (_project.SelectedIndex >= 0)
				_projectKeep = _project.SelectedIndex == 0 ? null : _projectChoices[_project.SelectedIndex - 1];
		};
		_toAccountField = Parts.Field("To account", _toAccount, error: _toAccountError);
		_receivedField = Parts.Field("Amount received", _received,
			"The two accounts are in different currencies: enter what arrived.", _receivedError);

		var accountField = new VerticalStackLayout
		{
			Children =
			{
				_accountLabel,
				new Border { Style = Parts.Style("Field"), Content = _account },
				_accountError
			}
		};

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Spacing = 12,
				Children =
				{
					_notice,
					typeBox,
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Children =
							{
								Parts.Field("Amount", new Grid
								{
									ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
									Children = { _amount, _amountCurrency.Column(1) }
								}, error: _amountError),
								Parts.Field("Date", _date),
								Parts.Field("Description", _description, error: _descriptionError),
								accountField,
								_categoryField,
								_payerField,
								_outsideField,
								_spenderField,
								_intentField,
								_projectField,
								_toAccountField,
								_receivedField,
								Parts.Field("Notes", _notes),
								new Label { Text = "Receipt", Style = Parts.Style("FieldLabel") },
								new Grid
								{
									ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
									ColumnSpacing = 8,
									Children =
									{
										new Label { Text = Icons.Paperclip, Style = Parts.Style("Icon") },
										_receiptName.Column(1),
										_removeReceipt.Column(2)
									}
								},
								new Grid
								{
									Margin = new Thickness(0, 8, 0, 0),
									ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
									ColumnSpacing = 8,
									Children = { photo, file.Column(1) }
								},
								new Label
								{
									Text = "A PDF or photo up to 5 MB. Photos are made smaller before they're sent.",
									Style = Parts.Style("Muted"),
									Margin = new Thickness(0, 6, 0, 0)
								}
							}
						}
					},
					new Grid
					{
						Margin = new Thickness(0, 8, 0, 0),
						ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
						ColumnSpacing = 10,
						Children = { cancel, _save.Column(1) }
					},
					_delete
				}
			}
		};

		SetKind(TransactionType.Expense);
		_date.Date = DateTime.Today;
		ShowReceipt();
	}

	/// <summary>Kept for when the page opens: the choices have to be loaded first.</summary>
	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		_query = new Dictionary<string, object>(query);
		query.Clear();
	}

	private IDictionary<string, object> _query = new Dictionary<string, object>();
	private bool _started;

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		if (_started)
			return;

		_started = true;

		await LoadChoicesAsync();

		if (_query.TryGetValue("pending", out var pending))
		{
			await LoadPendingAsync(Guid.Parse(pending.ToString()!));
		}
		else if (_query.TryGetValue("id", out var id))
		{
			await LoadServerAsync(int.Parse(id.ToString()!));
		}
		else
		{
			if (_query.TryGetValue("accountId", out var account))
				_startAccountId = int.Parse(account.ToString()!);

			if (_query.TryGetValue("type", out var type) && Enum.TryParse<TransactionType>(type.ToString(), out var kind) && Kinds.Contains(kind))
				_kind = kind;

			int? Number(string key) =>
				_query.TryGetValue(key, out var v) && int.TryParse(v?.ToString(), out var n) ? n : null;

			// "More details" from quick add brings what was entered there.
			var toAccountId = Number("toAccountId");
			var categoryId = Number("categoryId");

			FillAccounts(_startAccountId ?? _session.Me?.DefaultAccountId, toAccountId);
			SetKind(_kind);

			if (categoryId != null)
				FillCategories(categoryId);

			if (_query.TryGetValue("amount", out var amount))
				_amount.Text = amount?.ToString();

			if (_query.TryGetValue("toAmount", out var toAmount))
				_received.Text = toAmount?.ToString();

			if (_query.TryGetValue("description", out var description))
				_description.Text = description?.ToString();

			if (_query.TryGetValue("counterparty", out var counterparty))
				_payer.Text = counterparty?.ToString();

			// A new expense is the account holder's, unless quick add said otherwise (empty: not recorded).
			FillSpenders(_query.TryGetValue("spender", out var spender)
				? Counterparties.Clean(spender?.ToString()) is { Length: > 0 } name ? name : null
				: _members.FirstOrDefault(m => m.IsAccountHolder)?.Name);

			if (_query.TryGetValue("intent", out var intentText) && Enum.TryParse<TransactionIntent>(intentText?.ToString(), out var intentValue))
			{
				SetIntent((int)intentValue);
				_intentChosen = true;
			}

			if (_query.TryGetValue("date", out var date) && DateOnly.TryParse(date?.ToString(), System.Globalization.CultureInfo.InvariantCulture, out var d))
				_date.Date = d.ToDateTime(TimeOnly.MinValue);

			// The project quick add had picked.
			_projectKeep = Number("projectId") is { } projectId && _projects.FirstOrDefault(p => p.Id == projectId) is { } picked
				? (picked.Id, picked.Name)
				: null;
			FillProjects();
		}
	}

	// ---------- Loading ----------

	private async Task LoadChoicesAsync()
	{
		_accounts = (await _data.LoadAsync("accounts", _api.AccountsAsync)).Value ?? _accounts;
		_categories = (await _data.LoadAsync("categories", _api.CategoriesAsync)).Value ?? _categories;
		_payers = (await _data.LoadAsync(PayerParts.CacheKey, () => _api.GetAsync<List<CounterpartyResponse>>("counterparties"))).Value ?? _payers;
		_members = (await _data.LoadAsync(HouseholdParts.CacheKey, () => _api.GetAsync<List<MemberResponse>>("members"))).Value ?? _members;
		_projects = (await _data.LoadAsync(ProjectsRoutes.ListKey, () => _api.GetAsync<List<ProjectResponse>>("projects"))).Value ?? _projects;

	}

	private async Task LoadServerAsync(int id)
	{
		Title = "Edit transaction";

		TransactionResponse? t;

		try
		{
			t = await _api.TransactionAsync(id);
		}
		catch (OfflineException)
		{
			// Without signal, the copy from the list will do.
			t = (await _data.CachedAsync<PageResponse<TransactionResponse>>("transactions"))?.Items.FirstOrDefault(x => x.Id == id);
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
			_save.IsEnabled = false;
			return;
		}

		if (t == null)
		{
			_notice.Show("This transaction can be changed once there's a connection.");
			_save.IsEnabled = false;
			return;
		}

		if (t.IsLinked)
		{
			_notice.Show("This entry was made by a bill, debt or savings goal. Change it there, on the website for now.", Icons.Warning);
			_save.IsEnabled = false;
		}

		_id = t.Id;
		_clientId = t.ClientId;
		_existingReceipt = t.ReceiptFileName;
		_delete.IsVisible = !t.IsLinked;

		Fill(new TransactionRequest
		{
			Type = t.Type,
			Date = t.Date,
			Description = t.Description,
			Amount = t.Amount,
			AccountId = t.AccountId,
			ToAccountId = t.ToAccountId,
			ToAmount = t.ToAmount,
			CategoryId = t.CategoryId,
			Counterparty = t.CounterpartyName,
			Spender = t.SpenderName,
			Intent = t.Intent,
			OutsideArrangement = t.OutsideArrangement,
			ProjectId = t.ProjectId,
			Project = t.ProjectName,
			Notes = t.Notes
		});
	}

	private async Task LoadPendingAsync(Guid operationId)
	{
		var op = (await _sync.Outbox.AllAsync()).FirstOrDefault(o => o.Id == operationId);

		if (op?.Request == null)
		{
			await Shell.Current.GoToAsync("..");
			return;
		}

		_pendingId = op.Id;
		_id = op.TransactionId;
		_clientId = op.ClientId;
		_delete.IsVisible = true;
		Title = op.Kind == OperationKind.CreateTransaction ? "Fix transaction" : "Fix changes";

		if (op.Error != null)
			_notice.Show($"Not accepted: {op.Error}", Icons.Warning);

		if (op.ReceiptName != null)
			_existingReceipt = op.ReceiptName;

		Fill(op.Request);
	}

	private void Fill(TransactionRequest r)
	{
		SetKind(Kinds.Contains(r.Type) ? r.Type : TransactionType.Expense);
		_amount.Text = Parts.AmountText(r.Amount);
		_date.Date = r.Date.ToDateTime(TimeOnly.MinValue);
		_description.Text = r.Description;
		_notes.Text = r.Notes;
		_payer.Text = r.Counterparty ?? _payers.FirstOrDefault(p => p.Id == r.CounterpartyId)?.Name;
		_received.Text = r.ToAmount == null ? null : Parts.AmountText(r.ToAmount.Value);
		FillSpenders(r.Spender ?? _members.FirstOrDefault(m => m.Id == r.SpenderId)?.Name);
		SetIntent(r.Intent is { } tag && Enum.IsDefined(tag) ? (int)tag : 0);
		_intentChosen = r.Intent != null;
		ShowOutside();
		_outside.IsToggled = r.OutsideArrangement == true;
		_projectKeep = r.ProjectId is { } projectId and > 0
			? (projectId, r.Project ?? _projects.FirstOrDefault(p => p.Id == projectId)?.Name ?? "This entry's project")
			: null;
		FillProjects();

		FillAccounts(r.AccountId, r.ToAccountId);
		FillCategories(r.CategoryId);
		ShowReceipt();
	}

	/// <summary>Active accounts, and the ones this entry already uses even if archived since.</summary>
	private void FillAccounts(int? accountId, int? toAccountId)
	{
		_choosable = _accounts
			.Where(a => !a.IsArchived || a.Id == accountId || a.Id == toAccountId)
			.ToList();

		_account.Items.Clear();
		_toAccount.Items.Clear();

		// An account is optional, as on the website: with none, the server
		// files the entry in a hidden automatic account. Transfers need one.
		_account.Items.Add("No account");

		foreach (var a in _choosable)
		{
			var text = $"{a.Name} · {a.Currency}";
			_account.Items.Add(text);
			_toAccount.Items.Add(text);
		}

		// An entry in the hidden automatic account is not in the list, so it shows as "No account".
		_account.SelectedIndex = accountId is { } id ? _choosable.FindIndex(a => a.Id == id) + 1 : (_choosable.Count == 1 ? 1 : 0);
		_toAccount.SelectedIndex = toAccountId is { } to ? _choosable.FindIndex(a => a.Id == to) : -1;

		AccountChanged();
	}

	/// <summary>Categories of the entry's kind that are in use, and its own even if switched off since.</summary>
	private void FillCategories(int? categoryId)
	{
		var kind = _kind == TransactionType.Income ? CategoryKind.Income : CategoryKind.Expense;
		_categoryChoices = Choosable(kind, categoryId);

		_category.Items.Clear();
		foreach (var c in _categoryChoices)
			_category.Items.Add(c.Name);

		_category.SelectedIndex = categoryId is { } id ? _categoryChoices.FindIndex(c => c.Id == id) : -1;
	}

	private List<CategoryResponse> Choosable(CategoryKind kind, int? keep) =>
		_categories.Where(c => c.Kind == kind && (c.IsActive || c.Id == keep)).ToList();

	// ---------- Reacting ----------

	private void SetKind(TransactionType kind)
	{
		var keep = _category.SelectedIndex >= 0 && _kind == kind ? CategoryId() : null;
		_kind = kind;

		for (var i = 0; i < Kinds.Length; i++)
		{
			var on = Kinds[i] == kind;
			var color = Kinds[i] switch
			{
				TransactionType.Income => Palette.Income,
				TransactionType.Transfer => Palette.Transfer,
				_ => Palette.Expense
			};

			_typeButtons[i].BackgroundColor = on
				? (Application.Current?.RequestedTheme == AppTheme.Dark ? Color.FromArgb("#1A1F22") : Colors.White)
				: Colors.Transparent;
			_typeButtons[i].TextColor = on ? color : Palette.Muted;
			_typeButtons[i].Shadow = on ? new Shadow { Opacity = 0.08f, Radius = 3, Offset = new Point(0, 1) } : null!;
		}

		_accountLabel.Text = kind switch
		{
			TransactionType.Income => "Paid into",
			TransactionType.Transfer => "From account",
			_ => "Paid from"
		};

		_categoryField.IsVisible = kind != TransactionType.Transfer;
		_payerField.IsVisible = kind != TransactionType.Transfer;
		_payerLabel.Text = kind == TransactionType.Income ? "Received from" : "Paid to";
		_spenderField.IsVisible = kind == TransactionType.Expense;
		_intentField.IsVisible = kind == TransactionType.Expense;
		_toAccountField.IsVisible = kind == TransactionType.Transfer;

		ShowOutside();
		FillProjects();
		FillCategories(keep);
		AccountChanged();
	}

	private void SetIntent(int index)
	{
		_fillingIntent = true;
		_intent.SelectedIndex = index;
		_fillingIntent = false;
	}

	/// <summary>The tag last used with this category, as quick add does, until the person picks one.</summary>
	private void SuggestIntent()
	{
		if (_intentChosen || _id != null || _kind != TransactionType.Expense || CategoryId() is not { } categoryId)
			return;

		SetIntent(QuickAddMemory.IntentFor(_session.Me?.Id, categoryId) is { } tag && Enum.IsDefined(tag) ? (int)tag : 0);
	}

	/// <summary>
	/// The "outside the usual arrangement" switch, for an expense to someone
	/// with a standing arrangement, with what is left of it (as quick add).
	/// </summary>
	private void ShowOutside()
	{
		var name = Counterparties.Clean(_payer.Text);
		var arrangement = _kind == TransactionType.Expense && name.Length > 0
			? _payers.FirstOrDefault(p => Counterparties.Normalize(p.Name) == Counterparties.Normalize(name))?.Arrangement
			: null;

		if (arrangement == null)
		{
			_outsideField.IsVisible = false;
			_outside.IsToggled = false;
			return;
		}

		var p = arrangement.ThisPeriod;
		_outsideField.IsVisible = true;
		_outsideHint.Text = arrangement.Frequency == ArrangementFrequency.CaseByCase
			? $"{arrangement.Summary}. Turn on if this request is not the usual one."
			: $"{arrangement.Summary}; {Amounts.Format(p.Left, arrangement.Currency)} left for {p.Label}. Anything beyond it counts as outside anyway.";
	}

	private void AccountChanged()
	{
		var from = From();
		var to = Selected(_toAccount);

		_amountCurrency.Text = EntryCurrency().ToString();
		_receivedField.IsVisible = _kind == TransactionType.Transfer && from != null && to != null && from.Currency != to.Currency;

		if (_receivedField.IsVisible)
			_received.Placeholder = $"0.00 {to!.Currency}";
	}

	/// <summary>The account the money comes from or goes to; null for "No account".</summary>
	private AccountResponse? From() =>
		_account.SelectedIndex >= 1 && _account.SelectedIndex <= _choosable.Count ? _choosable[_account.SelectedIndex - 1] : null;

	/// <summary>With no account, the entry is in the reporting currency.</summary>
	private Currency EntryCurrency() => From()?.Currency ?? _session.Me?.ReportingCurrency ?? Currency.USD;

	private AccountResponse? Selected(Picker picker) =>
		picker.SelectedIndex >= 0 && picker.SelectedIndex < _choosable.Count ? _choosable[picker.SelectedIndex] : null;

	private int? CategoryId() =>
		_category.SelectedIndex >= 0 && _category.SelectedIndex < _categoryChoices.Count
			? _categoryChoices[_category.SelectedIndex].Id
			: null;

	private async Task UseReceiptAsync(Func<Task<(ReceiptPick? Pick, string? Problem)>> get)
	{
		try
		{
			var (pick, problem) = await get();

			if (problem != null)
				await DisplayAlertAsync("Receipt", problem, "OK");

			if (pick != null)
			{
				_newReceipt = pick;
				_receiptRemoved = false;
				ShowReceipt();
			}
		}
		catch (Exception ex) when (ex is PermissionException or FeatureNotSupportedException)
		{
			await DisplayAlertAsync("Receipt", "The phone didn't allow that. Try choosing a file instead.", "OK");
		}
	}

	private void ShowReceipt()
	{
		var name = _newReceipt?.FileName ?? (_receiptRemoved ? null : _existingReceipt);

		_receiptName.Text = name ?? "No receipt attached";
		_receiptName.Style = Parts.Style(name == null ? "Muted" : "Secondary");
		_removeReceipt.IsVisible = name != null;
	}

	// ---------- Saving ----------

	private TransactionRequest? Read()
	{
		var amount = 0m;
		var received = 0m;
		var from = From();
		var to = Selected(_toAccount);
		var categoryId = CategoryId();
		var description = _description.Text?.Trim() ?? string.Empty;

		_amountError.Show(!Parts.TryAmount(_amount.Text, out amount) || amount <= 0 ? "Enter an amount above zero."
			: amount > MaxAmount ? "That amount is too large." : null);
		_descriptionError.Show(description.Length == 0 ? "Say what it was." : description.Length > 200 ? "Keep it under 200 characters." : null);
		_accountError.Show(_kind == TransactionType.Transfer && from == null ? "A transfer needs two accounts. Choose where the money comes from." : null);
		_categoryError.Show(_kind != TransactionType.Transfer && categoryId == null ? "Choose a category." : null);
		_toAccountError.Show(_kind == TransactionType.Transfer
			? to == null ? "Choose where the money went." : to.Id == from?.Id ? "Choose a different account." : null
			: null);
		_receivedError.Show(_receivedField.IsVisible && (!Parts.TryAmount(_received.Text, out received) || received <= 0)
			? "Enter the amount that arrived."
			: null);

		if (new[] { _amountError, _descriptionError, _accountError, _categoryError, _toAccountError, _receivedError }.Any(e => e.IsVisible))
			return null;

		return new TransactionRequest
		{
			ClientId = _clientId,
			Type = _kind,
			Date = DateOnly.FromDateTime(_date.Date ?? DateTime.Today),
			Description = description,
			Amount = amount,
			// 0 is "no account": the server files it in the hidden automatic one.
			AccountId = from?.Id ?? 0,
			ToAccountId = _kind == TransactionType.Transfer ? to!.Id : null,
			ToAmount = _receivedField.IsVisible ? received : null,
			CategoryId = _kind == TransactionType.Transfer ? null : categoryId,
			Counterparty = _kind == TransactionType.Transfer || Counterparties.Clean(_payer.Text).Length == 0 ? null : Counterparties.Clean(_payer.Text),
			Spender = _kind == TransactionType.Expense && _spender.SelectedIndex > 0 ? _spender.Items[_spender.SelectedIndex] : null,
			// What the picker shows is what is stored; "Not tagged" clears it.
			Intent = _kind == TransactionType.Expense ? (TransactionIntent)Math.Max(0, _intent.SelectedIndex) : null,
			OutsideArrangement = _outsideField.IsVisible ? _outside.IsToggled : null,
			// None picked says so (0); a hidden picker leaves it as it was.
			ProjectId = !_projectField.IsVisible ? null : _projectKeep?.Id ?? 0,
			Project = _projectField.IsVisible ? _projectKeep?.Name : null,
			Notes = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim()
		};
	}

	/// <summary>
	/// "None", then the projects that fit the kind of entry (any for
	/// spending, business ones for money coming in) and are not done,
	/// and the one the entry already has. Hidden for transfers and when
	/// there is nothing to pick.
	/// </summary>
	private void FillProjects()
	{
		if (_kind == TransactionType.Transfer)
		{
			_projectField.IsVisible = false;
			return;
		}

		var keep = _projectKeep;
		var known = _projects.FirstOrDefault(p => p.Id == keep?.Id);

		// A personal project does not take money in.
		if (known != null && !Projects.Takes(known.Kind, _kind))
			keep = null;

		_projectChoices = _projects
			.Where(p => Projects.Takes(p.Kind, _kind) && (p.Status != ProjectStatus.Done || p.Id == keep?.Id))
			.Select(p => (p.Id, p.Name))
			.ToList();

		if (keep is { } k && !_projectChoices.Any(c => c.Id == k.Id))
			_projectChoices.Add(k);

		_project.Items.Clear();
		_project.Items.Add("None");

		foreach (var (_, name) in _projectChoices)
			_project.Items.Add(name);

		_projectKeep = keep;
		_project.SelectedIndex = keep is { } chosen ? _projectChoices.FindIndex(c => c.Id == chosen.Id) + 1 : 0;
		_projectField.IsVisible = _projectChoices.Count > 0;
	}

	/// <summary>
	/// "Not recorded" first, then the household (the account holder
	/// first) and whoever this entry already names, even if hidden or new.
	/// </summary>
	private void FillSpenders(string? keep)
	{
		var names = _members.Where(m => m.IsActive).Select(m => m.Name).ToList();

		if (keep != null && !names.Any(n => Counterparties.Normalize(n) == Counterparties.Normalize(keep)))
			names.Add(keep);

		_spender.Items.Clear();
		_spender.Items.Add(Household.NotRecorded);

		foreach (var name in names)
			_spender.Items.Add(name);

		_spender.SelectedIndex = keep == null
			? 0
			: names.FindIndex(n => Counterparties.Normalize(n) == Counterparties.Normalize(keep)) + 1;
	}

	/// <summary>The names in use, most used for this kind of entry first.</summary>
	private async Task PickPayerAsync()
	{
		var income = _kind == TransactionType.Income;
		var names = _payers
			.Where(p => p.IsActive)
			.OrderByDescending(p => income ? p.IncomeCount : p.ExpenseCount)
			.ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
			.Select(p => p.Name)
			.ToArray();

		if (names.Length == 0)
		{
			await DisplayAlertAsync("Nobody yet", "Type a name: it's added when you save.", "OK");
			return;
		}

		const string none = "Nobody";
		var pick = await DisplayActionSheetAsync(income ? "Received from" : "Paid to", "Cancel", null, [none, .. names]);

		if (pick == none)
			_payer.Text = null;
		else if (pick != null && pick != "Cancel")
			_payer.Text = pick;
	}

	private async Task SaveAsync()
	{
		if (Read() is not { } request)
			return;

		var currency = EntryCurrency();
		var summary = $"{request.Description} · {Amounts.Format(request.Amount, currency)}";
		var outbox = _sync.Outbox;

		_save.IsEnabled = false;

		try
		{
			// A change that was turned down is replaced by this one.
			var pending = _pendingId == null ? null : (await outbox.AllAsync()).FirstOrDefault(o => o.Id == _pendingId);

			if (pending is { Kind: OperationKind.UpdateTransaction })
				await outbox.DiscardAsync(pending.Id);

			if (pending is { Kind: OperationKind.CreateTransaction })
			{
				await outbox.QueueUpdateAsync(null, _clientId, request, summary);
			}
			else if (_id != null)
			{
				await outbox.QueueUpdateAsync(_id, _clientId, request, summary);
			}
			else
			{
				var created = await outbox.QueueCreateAsync(request, summary);
				_clientId = created.ClientId;
			}

			if (_newReceipt != null)
				await outbox.QueueReceiptAsync(_id, _clientId, _newReceipt.Bytes, _newReceipt.FileName, request.Description);
			else if (_receiptRemoved)
				await outbox.QueueRemoveReceiptAsync(_id, _clientId, request.Description);

			var outcome = await _sync.SendAsync();

			// Turned down: stay here with the reason, editing what was queued.
			var refused = (await outbox.AllAsync()).FirstOrDefault(o =>
				o.Failed && ((o.ClientId != null && o.ClientId == _clientId) || (o.TransactionId != null && o.TransactionId == _id)));

			if (refused != null)
			{
				_pendingId = refused.Id;
				_notice.Show($"Not accepted: {refused.Error}", Icons.Warning);
				return;
			}

			if (outcome is SyncOutcome.Offline or SyncOutcome.TryLater)
				await DisplayAlertAsync("Saved on your phone", "It will be sent as soon as there's a connection.", "OK");
			else
				Undo.Offer(_id == null ? $"{_kind} saved" : "Changes saved", _id, _clientId, request.Description, isNew: _id == null);

			await Shell.Current.GoToAsync("..");
		}
		finally
		{
			_save.IsEnabled = true;
		}
	}

	private async Task DeleteAsync()
	{
		var description = _description.Text?.Trim() ?? "this transaction";

		if (!await DisplayAlertAsync("Delete this transaction?", "Balances and reports will be updated.", "Delete", "Cancel"))
			return;

		if (_pendingId != null && _id == null)
			await _sync.Outbox.DiscardAsync(_pendingId.Value);
		else
			await _sync.Outbox.QueueDeleteAsync(_id, _clientId, description);

		_sync.Kick();
		await Shell.Current.GoToAsync(_pendingId == null && _id != null ? "../.." : "..");
	}
}
