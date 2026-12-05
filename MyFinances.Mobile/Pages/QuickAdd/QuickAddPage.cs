using Microsoft.Maui.Controls.Shapes;
using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;
using static MyFinances.Mobile.Pages.QuickAddParts;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Recording money in or out in a few seconds: the amount on the app's
/// own number pad, a category tile, an account chip, save. It saves the
/// way the full form does: into the queue first with an id made on the
/// phone, then sent at once when there is a connection, so it works
/// offline and an entry is never recorded twice. Opened from the "+"
/// button, and from the home-screen shortcut (?shortcut=true).
/// </summary>
public sealed class QuickAddPage : ContentPage, IQueryAttributable
{
	/// <summary>DebtOut is Lend and DebtIn is Borrow: they become a debt to or from a person (People), not an entry of their own.</summary>
	private static readonly TransactionType[] Kinds = [TransactionType.Expense, TransactionType.Income, TransactionType.Transfer, TransactionType.DebtOut, TransactionType.DebtIn];

	private static string KindText(TransactionType kind) => kind switch
	{
		TransactionType.DebtOut => "Lend",
		TransactionType.DebtIn => "Borrow",
		_ => kind.ToString()
	};

	private bool Lending => _kind is TransactionType.DebtOut or TransactionType.DebtIn;

	/// <summary>The largest amount the website accepts (LedgerService.MaxAmount).</summary>
	private const decimal MaxAmount = 9_999_999_999_999m;

	/// <summary>The website's longest description.</summary>
	private const int MaxDescription = 200;

	/// <summary>Category tiles shown before "More…" (two rows of four, "More…" included).</summary>
	private const int FirstTiles = 8;

	private const int TileColumns = 4;

	private enum Day { Today, Yesterday, Picked }

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;
	private readonly SyncService _sync;
	private readonly Changes _changes;

	// ---------- What is shown ----------

	private readonly Notice _notice = new();
	private readonly Button[] _typeButtons = new Button[5];
	private readonly Label _amountText = new() { FontFamily = "MontserratBold", FontSize = 40, HorizontalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.HeadTruncation };
	private readonly Border _amountBox;
	private readonly ContentView _currency = new() { HorizontalOptions = LayoutOptions.Center };
	private readonly Label _amountError = Parts.ErrorLabel();

	private readonly ScrollView _scroll = new();
	private readonly VerticalStackLayout _body = new() { Padding = new Thickness(16, 4, 16, 16), Spacing = 18, IsVisible = false };
	private readonly VerticalStackLayout _skeleton = Kit.Skeleton(4, 56);

	private readonly HorizontalStackLayout _repeatRow = new() { Spacing = 8 };
	private readonly Label _accountCaption = Caption("Paid from");
	private readonly HorizontalStackLayout _accountRow = new() { Spacing = 8 };
	private readonly Label _accountError = Parts.ErrorLabel();

	private readonly VerticalStackLayout _payerSection = new() { Spacing = 8 };

	// "Outside the usual arrangement": shown for an expense to someone with a standing arrangement.
	private readonly Switch _outside = new() { VerticalOptions = LayoutOptions.Center };
	private readonly Label _outsideHint = new() { Style = Parts.Style("Secondary") };
	private readonly VerticalStackLayout _outsideSection = new() { Spacing = 2, IsVisible = false };
	private readonly Label _payerCaption = Caption("Paid to (optional)");
	private readonly Label _payerError = Parts.ErrorLabel();

	// Lend and Borrow: the currency when no account is picked, a due date, and the gentle note.
	private readonly VerticalStackLayout _lendSection = new() { Spacing = 8, IsVisible = false };
	private readonly VerticalStackLayout _lendCurrencySection = new() { Spacing = 8 };
	private readonly HorizontalStackLayout _lendCurrencyRow = new() { Spacing = 8 };
	private readonly HorizontalStackLayout _dueRow = new() { Spacing = 8 };
	private readonly Label _stillOwes = new() { IsVisible = false };
	private VerticalStackLayout _receiptSection = new();
	private VerticalStackLayout _descriptionSection = new();
	private readonly Label _descriptionCaption = Caption("Description (optional)");
	private Button _more = new();
	private bool _noAccount;
	private Currency? _lendCurrency;
	private DateOnly? _due;
	private string _dueLabel = "No date";
	private PeopleResponse? _people;
	private readonly HorizontalStackLayout _payerRow = new() { Spacing = 8 };

	private readonly VerticalStackLayout _spenderSection = new() { Spacing = 8 };
	private readonly HorizontalStackLayout _spenderRow = new() { Spacing = 8 };

	private readonly VerticalStackLayout _projectSection = new() { Spacing = 8, IsVisible = false };
	private readonly HorizontalStackLayout _projectRow = new() { Spacing = 8 };

	private readonly VerticalStackLayout _intentSection = new() { Spacing = 8, IsVisible = false };
	private readonly HorizontalStackLayout _intentRow = new() { Spacing = 8 };

	private readonly VerticalStackLayout _categorySection = new() { Spacing = 8 };
	private readonly Grid _categoryGrid = new() { ColumnSpacing = 8, RowSpacing = 8 };
	private readonly Label _noCategories = new() { Style = Parts.Style("Muted"), IsVisible = false };
	private readonly Label _categoryError = Parts.ErrorLabel();

	private readonly VerticalStackLayout _toSection = new() { Spacing = 8, IsVisible = false };
	private readonly HorizontalStackLayout _toRow = new() { Spacing = 8 };
	private readonly Label _toError = Parts.ErrorLabel();
	private readonly VerticalStackLayout _receivedSection = new() { Spacing = 6, IsVisible = false };
	private readonly Border _receivedBox;
	private readonly Label _receivedText = new() { FontFamily = "MontserratBold", FontSize = 22, VerticalOptions = LayoutOptions.Center };
	private readonly Label _receivedHint = new() { Style = Parts.Style("Muted") };
	private readonly Label _receivedError = Parts.ErrorLabel();

	private readonly HorizontalStackLayout _dateRow = new() { Spacing = 8 };
	private readonly DatePicker _datePicker = new() { Opacity = 0, InputTransparent = true, WidthRequest = 1, HeightRequest = 1, HorizontalOptions = LayoutOptions.Start };
	private readonly Label _dateError = Parts.ErrorLabel();

	private readonly Entry _description = new() { MaxLength = MaxDescription, ReturnType = ReturnType.Done, ClearButtonVisibility = ClearButtonVisibility.WhileEditing };
	private readonly Label _descriptionError = Parts.ErrorLabel();

	private readonly Label _receiptName = new() { LineBreakMode = LineBreakMode.MiddleTruncation, VerticalOptions = LayoutOptions.Center, Style = Parts.Style("Secondary") };
	private readonly Grid _receiptRow;

	private readonly Border _padArea;
	private readonly NumberPad _pad = new();
	private readonly Button _save = new() { HeightRequest = 54, FontSize = 16 };

	// ---------- What is entered ----------

	private List<AccountResponse> _accounts = [];
	private List<CategoryResponse> _categories = [];
	private List<CounterpartyResponse> _payers = [];

	/// <summary>Who paid or was paid, by name: one of the list, or new (added when the entry is saved).</summary>
	private string? _payer;

	private const int FirstPayers = 6;

	private List<MemberResponse> _members = [];

	/// <summary>Who in the household spent it, by name; null is not recorded. Expenses only.</summary>
	private string? _spender;

	/// <summary>Set once someone is picked or cleared, so the account holder is not put back.</summary>
	private bool _spenderChosen;

	/// <summary>Active projects, for the optional chip row.</summary>
	private List<ProjectResponse> _projects = [];

	/// <summary>The project picked: spending, or a business project's sales. Null is none.</summary>
	private ProjectResponse? _project;
	/// <summary>Planned, unplanned or impulse: optional, expenses only; null is not tagged.</summary>
	private TransactionIntent? _intent;

	/// <summary>Set once a tag is tapped, so picking another category does not change it.</summary>
	private bool _intentChosen;

	private TransactionType _kind = TransactionType.Expense;
	private int? _accountId;
	private int? _toAccountId;
	private int? _categoryId;
	private DateOnly _date = DateOnly.FromDateTime(DateTime.Today);
	private Day _day = Day.Today;
	private readonly TypedAmount _amount = new();
	private readonly TypedAmount _received = new();
	private bool _typingReceived;
	private bool _allCategories;
	private ReceiptPick? _receipt;
	private bool _receiptQueued;
	private bool _picking;

	/// <summary>Made once, so saving again after a refusal changes the same entry rather than adding one.</summary>
	private readonly Guid _clientId = Guid.NewGuid();

	private bool _saving;
	private bool _closing;

	private IDictionary<string, object> _query = new Dictionary<string, object>();
	private bool _started;

	public QuickAddPage(ApiClient api, DataStore data, Session session, SyncService sync, Changes changes)
	{
		_changes = changes;
		_api = api;
		_data = data;
		_session = session;
		_sync = sync;

		Title = "Add";
		Kit.AddInfo(this,
			"Type the amount on the number pad, tap a category and save. " +
			"The categories you use most come first, and \"Repeat last\" fills in your last entry. " +
			"Without a connection it's kept on your phone and sent when you're back online. " +
			"Lend and Borrow record money lent to or borrowed from someone; it shows under People. " +
			"\"More details\" opens the full form, for notes and the rest.");

		// ----- Expense / Income / Transfer -----

		var typeSwitch = new Grid { ColumnSpacing = 6, Padding = 4 };

		for (var i = 0; i < Kinds.Length; i++)
		{
			var kind = Kinds[i];
			var button = new Button
			{
				Text = KindText(kind),
				FontSize = 13,
				Padding = new Thickness(2, 8),
				HeightRequest = 48,
				MinimumHeightRequest = 48,
				CornerRadius = 6
			};

			button.Clicked += (_, _) => SetKind(kind);
			_typeButtons[i] = button;
			typeSwitch.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
			typeSwitch.Children.Add(button.Column(i));
		}

		var typeBox = new Border
		{
			StrokeShape = new RoundRectangle { CornerRadius = 8 },
			StrokeThickness = 1,
			Content = typeSwitch
		}.Themed(Edge, Soft);

		// ----- The amount, large and first -----

		_amountBox = new Border
		{
			Padding = new Thickness(12, 6, 12, 8),
			StrokeThickness = 0,
			BackgroundColor = Colors.Transparent,
			StrokeShape = new RoundRectangle { CornerRadius = 12 },
			Content = new VerticalStackLayout
			{
				Spacing = 4,
				Children = { _amountText, _currency, _amountError }
			}
		}.Described("Amount").WhenTapped(() => TypeInto(received: false));

		_amountError.HorizontalTextAlignment = TextAlignment.Center;

		// ----- Repeat last -----

		var repeatScroll = new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = _repeatRow };

		// ----- Account -----

		var accountSection = new VerticalStackLayout
		{
			Spacing = 8,
			Children =
			{
				_accountCaption,
				new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = _accountRow },
				_accountError
			}
		};

		// ----- Who: paid to, or received from -----

		_payerSection.Children.Add(_payerCaption);
		_payerSection.Children.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = _payerRow });
		_payerSection.Children.Add(_payerError);
		_stillOwes.Style = Parts.Style("Secondary");
		_payerSection.Children.Add(_stillOwes);

		var outsideLabel = new Label { Text = Arrangements.OutsideLabel, Style = Parts.Style("FieldLabel"), VerticalOptions = LayoutOptions.Center };
		SemanticProperties.SetDescription(_outside, Arrangements.OutsideLabel);
		_outsideSection.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
			Children = { outsideLabel, _outside.Column(1) }
		});
		_outsideSection.Children.Add(_outsideHint);
		_payerSection.Children.Add(_outsideSection);

		// ----- Who spent it: expenses only -----

		_spenderSection.Children.Add(Caption("Spent by"));
		_spenderSection.Children.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = _spenderRow });

		// ----- Project: optional, active projects only -----

		_projectSection.Children.Add(Caption("Project (optional)"));
		_projectSection.Children.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = _projectRow });

		// ----- Category, or where a transfer goes -----

		for (var c = 0; c < TileColumns; c++)
			_categoryGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

		_categorySection.Children.Add(Caption("Category"));
		_categorySection.Children.Add(_categoryGrid);
		_categorySection.Children.Add(_noCategories);
		_categorySection.Children.Add(_categoryError);

		// ----- Was it planned? Optional, one tap, expenses only -----

		_intentSection.Children.Add(Caption("Was it planned? (optional)"));
		_intentSection.Children.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = _intentRow });

		_receivedBox = new Border
		{
			Padding = new Thickness(14, 0),
			HeightRequest = 56,
			StrokeShape = new RoundRectangle { CornerRadius = 8 },
			Content = _receivedText
		}.Described("Amount received").WhenTapped(() => TypeInto(received: true));

		_receivedSection.Children.Add(Caption("Amount received"));
		_receivedSection.Children.Add(_receivedBox);
		_receivedSection.Children.Add(_receivedHint);
		_receivedSection.Children.Add(_receivedError);

		_toSection.Children.Add(Caption("To account"));
		_toSection.Children.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = _toRow });
		_toSection.Children.Add(_toError);
		_toSection.Children.Add(_receivedSection);

		// ----- Date -----

		_datePicker.DateSelected += (_, _) => PickedDate();
		_datePicker.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(DatePicker.IsOpen) && !_datePicker.IsOpen)
				PickedDate();
		};

		var dateSection = new VerticalStackLayout
		{
			Spacing = 8,
			Children =
			{
				Caption("Date"),
				new Grid { Children = { _datePicker, _dateRow } },
				_dateError
			}
		};

		// ----- Description -----

		_description.Focused += (_, _) => _padArea!.IsVisible = false;
		_description.Unfocused += (_, _) => _padArea!.IsVisible = true;
		_description.Completed += (_, _) => _description.Unfocus();

		// ----- Lend and Borrow: currency without an account, and when it is due -----

		_lendCurrencySection.Children.Add(Caption("Currency"));
		_lendCurrencySection.Children.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = _lendCurrencyRow });
		_lendSection.Children.Add(_lendCurrencySection);
		_lendSection.Children.Add(Caption("Due back (optional)"));
		_lendSection.Children.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = _dueRow });

		var descriptionSection = _descriptionSection = new VerticalStackLayout
		{
			Children =
			{
				_descriptionCaption,
				new Border { Style = Parts.Style("Field"), Content = _description },
				_descriptionError
			}
		};

		// ----- Receipt -----

		var photo = ReceiptButton("Photo", Icons.Camera, "Take a photo of the receipt");
		photo.Clicked += async (_, _) => await UseReceiptAsync(Receipts.TakePhotoAsync);

		var file = ReceiptButton("Choose file", Icons.Paperclip, "Choose a receipt file");
		file.Clicked += async (_, _) => await UseReceiptAsync(Receipts.PickFileAsync);

		var removeReceipt = new Button
		{
			Text = Icons.Close,
			FontFamily = "FA",
			FontSize = 16,
			WidthRequest = 48,
			HeightRequest = 48,
			Padding = 0,
			Style = Parts.Style("LinkButton"),
			TextColor = Palette.Expense
		};

		SemanticProperties.SetDescription(removeReceipt, "Remove the receipt");
		removeReceipt.Clicked += (_, _) =>
		{
			_receipt = null;
			ShowReceipt();
		};

		_receiptRow = new Grid
		{
			IsVisible = false,
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 8,
			Children =
			{
				new Label { Text = Icons.Paperclip, Style = Parts.Style("Icon"), VerticalOptions = LayoutOptions.Center },
				_receiptName.Column(1),
				removeReceipt.Column(2)
			}
		};

		var receiptSection = _receiptSection = new VerticalStackLayout
		{
			Spacing = 8,
			Children =
			{
				Caption("Receipt (optional)"),
				new Grid
				{
					ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
					ColumnSpacing = 8,
					Children = { photo, file.Column(1) }
				},
				_receiptRow
			}
		};

		// ----- More details -----

		var more = new Button
		{
			Text = "More details: notes and the full form",
			Style = Parts.Style("LinkButton"),
			FontSize = 14,
			MinimumHeightRequest = 48,
			HorizontalOptions = LayoutOptions.Center
		};

		more.Clicked += async (_, _) => await OpenFullFormAsync();
		_more = more;

		_body.Children.Add(repeatScroll);
		_body.Children.Add(accountSection);
		_body.Children.Add(_payerSection);
		_body.Children.Add(_spenderSection);
		_body.Children.Add(_projectSection);
		_body.Children.Add(_categorySection);
		_body.Children.Add(_intentSection);
		_body.Children.Add(_toSection);
		_body.Children.Add(_lendSection);
		_body.Children.Add(dateSection);
		_body.Children.Add(descriptionSection);
		_body.Children.Add(receiptSection);
		_body.Children.Add(more);

		_scroll.Content = new VerticalStackLayout
		{
			Children =
			{
				new ContentView { Padding = new Thickness(16, 8), Content = _skeleton },
				_body
			}
		};

		// ----- Number pad and Save, always in reach -----

		_pad.Pressed += Press;

		_save.Clicked += async (_, _) => await SaveAsync();

		_padArea = new Border
		{
			Padding = new Thickness(16, 10, 16, 0),
			StrokeThickness = 0,
			Content = _pad
		}.Themed(Edge, Soft);

		var saveArea = new ContentView
		{
			Padding = new Thickness(16, 10, 16, 14),
			Content = _save
		}.Let(v => v.SetAppThemeColor(BackgroundColorProperty, Color.FromArgb(Soft.Light), Color.FromArgb(Soft.Dark)));

		Content = new Grid
		{
			RowDefinitions =
			{
				new(GridLength.Auto),
				new(GridLength.Star),
				new(GridLength.Auto),
				new(GridLength.Auto)
			},
			Children =
			{
				new VerticalStackLayout
				{
					Padding = new Thickness(16, 12, 16, 4),
					Spacing = 8,
					Children = { _notice, typeBox, _amountBox }
				},
				_scroll.Row(1),
				_padArea.Row(2),
				saveArea.Row(3)
			}
		};

		SetKind(TransactionType.Expense);
		ShowAmounts();
		ShowDates();
	}

	/// <summary>?type=Income, ?accountId=…, ?shortcut=true: kept for when the choices have loaded.</summary>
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

		// From the home-screen shortcut (?shortcut=true) it behaves just the same.
		if (_query.TryGetValue("type", out var type) && Enum.TryParse<TransactionType>(type?.ToString(), true, out var kind) && Kinds.Contains(kind))
			_kind = kind;

		if (_query.TryGetValue("counterparty", out var who) && who?.ToString() is { Length: > 0 } name)
			_payer = Counterparties.Clean(name);

		int? startAccount = _query.TryGetValue("accountId", out var account) && int.TryParse(account?.ToString(), out var id) ? id : null;

		// What is on the phone first, so the screen is ready at once; then the fresh lists.
		var cachedAccounts = await _data.CachedAsync<List<AccountResponse>>("accounts");
		var cachedCategories = await _data.CachedAsync<List<CategoryResponse>>("categories");

		if (cachedAccounts != null)
			Ready(cachedAccounts, cachedCategories ?? [], startAccount);

		if (await _data.CachedAsync<List<CounterpartyResponse>>(PayerParts.CacheKey) is { } cachedPayers)
		{
			_payers = cachedPayers;
			ShowPayers();
		}

		var accounts = await _data.LoadAsync("accounts", _api.AccountsAsync);
		var categories = await _data.LoadAsync("categories", _api.CategoriesAsync);

		if (accounts.Value != null || cachedAccounts == null)
			Ready(accounts.Value ?? cachedAccounts ?? [], categories.Value ?? cachedCategories ?? [], startAccount);

		if ((await _data.LoadAsync(PayerParts.CacheKey, () => _api.GetAsync<List<CounterpartyResponse>>("counterparties"))).Value is { } payers)
		{
			_payers = payers;
			ShowPayers();
		}

		// Who still owes you, for the note when lending again.
		_people = await _data.CachedAsync<PeopleResponse>(PeopleRoutes.CacheKey);
		ShowLend();

		if ((await _data.LoadAsync(PeopleRoutes.CacheKey, () => _api.GetAsync<PeopleResponse>("people"))).Value is { } people)
		{
			_people = people;
			ShowLend();
		}

		if (await _data.CachedAsync<List<MemberResponse>>(HouseholdParts.CacheKey) is { } cachedMembers)
		{
			_members = cachedMembers;
			ShowSpenders();
		}

		if ((await _data.LoadAsync(HouseholdParts.CacheKey, () => _api.GetAsync<List<MemberResponse>>("members"))).Value is { } members)
		{
			_members = members;
			ShowSpenders();
		}

		if (await _data.CachedAsync<List<ProjectResponse>>(ProjectsRoutes.ActiveKey) is { } cachedProjects)
		{
			_projects = cachedProjects;
			ShowProjects();
		}

		if ((await _data.LoadAsync(ProjectsRoutes.ActiveKey, () => _api.GetAsync<List<ProjectResponse>>("projects?active=true"))).Value is { } projects)
		{
			_projects = projects;
			ShowProjects();
		}
	}

	// ---------- Loading ----------

	private bool _filled;

	private void Ready(List<AccountResponse> accounts, List<CategoryResponse> categories, int? startAccount)
	{
		_accounts = accounts;
		_categories = categories;

		// The placeholder leaves the layout altogether: hidden in place, it
		// kept its height and pushed the form below the screen.
		_skeleton.IsVisible = false;
		_body.IsVisible = true;

		if (_scroll.Content != _body)
		{
			(_body.Parent as Layout)?.Children.Remove(_body);
			_scroll.Content = _body;
		}

		// An account is optional, as on the website; only a transfer needs one.
		_notice.Hide();
		_save.IsEnabled = true;

		// The first time: the default account, else the last one used, else the first.
		if (!_filled)
		{
			_filled = true;
			_accountId = FirstAccount(startAccount);
		}

		// Choices that went away since (archived, switched off) are let go.
		if (Account(_accountId) is not { IsArchived: false })
			_accountId = FirstAccount(null);

		if (Account(_toAccountId) is not { IsArchived: false })
			_toAccountId = null;

		// With no accounts at all, entries start on "None".
		if (_accountId == null)
			_noAccount = true;

		if (_categoryId != null && !Choosable().Any(c => c.Id == _categoryId))
			_categoryId = null;

		SetKind(_kind);
	}

	private int? FirstAccount(int? start)
	{
		var active = Active();
		var me = _session.Me;

		foreach (var id in new[] { start, me?.DefaultAccountId, QuickAddMemory.LastAccountId(me?.Id) })
		{
			if (id != null && active.Any(a => a.Id == id))
				return id;
		}

		return active.FirstOrDefault()?.Id;
	}

	private List<AccountResponse> Active() => _accounts.Where(a => !a.IsArchived).ToList();

	private AccountResponse? Account(int? id) => id == null ? null : _accounts.FirstOrDefault(a => a.Id == id);

	/// <summary>Categories of this kind that are in use, the most used and latest first.</summary>
	private List<CategoryResponse> Choosable()
	{
		var kind = _kind == TransactionType.Income ? CategoryKind.Income : CategoryKind.Expense;
		var score = QuickAddMemory.Scores(_session.Me?.Id);

		return _categories
			.Where(c => c.Kind == kind && c.IsActive)
			.OrderByDescending(c => score(c.Id))
			.ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
			.ToList();
	}

	// ---------- Drawing ----------

	private void SetKind(TransactionType kind)
	{
		if (kind != _kind)
		{
			_categoryId = null;
			_allCategories = false;
		}

		_kind = kind;

		for (var i = 0; i < Kinds.Length; i++)
		{
			var on = Kinds[i] == kind;
			var button = _typeButtons[i];

			if (on)
				button.Tinted(BackgroundColorProperty, Card);
			else
				button.BackgroundColor = Colors.Transparent;

			button.Tinted(Button.TextColorProperty, on ? KindInk(Kinds[i]) : Muted);
			button.FontFamily = on ? "MontserratBold" : "MontserratSemiBold";
			button.Shadow = on ? new Shadow { Opacity = 0.08f, Radius = 3, Offset = new Point(0, 1) } : null!;
			SemanticProperties.SetDescription(button, on ? $"{KindText(Kinds[i])}, selected" : KindText(Kinds[i]));
		}

		_amountText.Tinted(Label.TextColorProperty, KindInk(kind));

		_accountCaption.Text = kind switch
		{
			TransactionType.Income => "Paid into",
			TransactionType.Transfer => "From account",
			TransactionType.DebtOut => "Lent from",
			TransactionType.DebtIn => "Paid into",
			_ => "Paid from"
		};

		_save.Text = $"Save {KindText(kind).ToLowerInvariant()}";

		_categorySection.IsVisible = kind is TransactionType.Expense or TransactionType.Income;
		_payerSection.IsVisible = kind != TransactionType.Transfer;
		_payerCaption.Text = kind switch
		{
			TransactionType.Income => "Received from (optional)",
			TransactionType.DebtOut => "Lent to",
			TransactionType.DebtIn => "Borrowed from",
			_ => "Paid to (optional)"
		};
		_lendSection.IsVisible = Lending;
		_receiptSection.IsVisible = !Lending;
		_more.IsVisible = !Lending;
		_descriptionCaption.Text = Lending ? "Note (optional)" : "Description (optional)";

		if (!Lending)
			_payerError.Show(null);
		_spenderSection.IsVisible = kind == TransactionType.Expense;
		_toSection.IsVisible = kind == TransactionType.Transfer;

		if (kind == TransactionType.Transfer && _toAccountId == null)
		{
			// With two accounts, the other one is the only place it can go.
			var others = Active().Where(a => a.Id != _accountId).ToList();

			if (others.Count == 1)
				_toAccountId = others[0].Id;
		}

		ShowAccounts();
		ShowPayers();
		ShowSpenders();
		ShowProjects();
		ShowCategories();
		ShowIntents();
		ShowRepeat();
		ShowLend();
		ShowAmounts();
		ShowDescriptionHint();
	}

	/// <summary>
	/// Lend and Borrow: the currency row (only with no account), the due
	/// date chips, and the gentle note when lending again to someone who
	/// still owes you (from the server's People list).
	/// </summary>
	private void ShowLend()
	{
		_lendCurrencyRow.Children.Clear();
		_dueRow.Children.Clear();
		_stillOwes.IsVisible = false;

		if (!Lending)
			return;

		_lendCurrencySection.IsVisible = _noAccount;

		if (_noAccount)
		{
			var currencies = Active().Select(a => a.Currency)
				.Prepend(_session.Me?.ReportingCurrency ?? Currency.USD)
				.Distinct()
				.ToList();

			_lendCurrency ??= currencies[0];

			foreach (var c in currencies)
			{
				var it = c;
				_lendCurrencyRow.Children.Add(Chip(c.ToString(), c == _lendCurrency, () =>
				{
					_lendCurrency = it;
					ShowLend();
					ShowAmounts();
				}));
			}
		}

		var today = DateOnly.FromDateTime(DateTime.Today);

		foreach (var (label, due) in new (string, DateOnly?)[]
		{
			("No date", null), ("In a week", today.AddDays(7)), ("In 2 weeks", today.AddDays(14)), ("In a month", today.AddMonths(1)), ("In 3 months", today.AddMonths(3))
		})
		{
			var (l, d) = (label, due);
			_dueRow.Children.Add(Chip(label, _dueLabel == label, () =>
			{
				_due = d;
				_dueLabel = l;
				ShowLend();
			}, description: due == null ? "No due date" : $"Due {due:d MMMM yyyy}"));
		}

		if (_kind == TransactionType.DebtOut && _payer != null &&
			_people?.People.FirstOrDefault(p => SameName(p.Name, _payer)) is { } person)
		{
			var currency = LendCurrency();
			var owed = person.Amounts.FirstOrDefault(a => a.Currency == currency && a.OwedToMe > 0);

			if (owed != null)
			{
				_stillOwes.Text = Contracts.People.StillOwes(person.Name, Amounts.Format(owed.OwedToMe, owed.Currency));
				_stillOwes.IsVisible = true;
			}
		}
	}

	/// <summary>The account's currency, else the one picked for a loan with no account.</summary>
	private Currency? LendCurrency() =>
		_noAccount ? _lendCurrency ?? _session.Me?.ReportingCurrency : Account(_accountId)?.Currency;

	/// <summary>
	/// Spending or income with no account is kept in the reporting currency
	/// (the server files it in a hidden automatic account); a transfer always has one.
	/// </summary>
	private bool NoAccount => _noAccount && _kind != TransactionType.Transfer;

	private Currency? EntryCurrency() =>
		Lending ? LendCurrency()
		: NoAccount ? _session.Me?.ReportingCurrency ?? Currency.USD
		: Account(_accountId)?.Currency;

	private void ShowAccounts()
	{
		_accountRow.Children.Clear();
		_toRow.Children.Clear();

		foreach (var a in Active())
		{
			var account = a;

			_accountRow.Children.Add(Chip(a.Name, a.Id == _accountId && !NoAccount, () =>
			{
				_accountId = account.Id;
				_noAccount = false;
				_accountError.Show(null);
				ShowAccounts();
				ShowLend();
				ShowAmounts();
			}, sub: a.Currency.ToString()));

			if (_kind == TransactionType.Transfer)
			{
				_toRow.Children.Add(Chip(a.Name, a.Id == _toAccountId, () =>
				{
					_toAccountId = account.Id;
					_toError.Show(null);
					ShowAccounts();
					ShowAmounts();
					ShowDescriptionHint();
				}, sub: a.Currency.ToString()));
			}
		}

		// An account is optional for everything but a transfer. A loan with
		// none is already in my records; spending or income with none is kept
		// without one.
		if (_kind != TransactionType.Transfer)
		{
			_accountRow.Children.Add(Chip("None", _noAccount, () =>
			{
				_noAccount = true;
				_accountError.Show(null);
				ShowAccounts();
				ShowLend();
				ShowAmounts();
			}, sub: Lending ? "in my records" : "no account",
				description: Lending ? "No account: the money is already in my records" : "No account"));
		}
	}

	/// <summary>
	/// The names used most for this kind of entry, as chips; tap the
	/// chosen one again to clear it. "New…" types a name, "More…" lists everyone.
	/// </summary>
	private void ShowPayers()
	{
		_payerRow.Children.Clear();
		ShowOutside();

		if (_kind == TransactionType.Transfer)
			return;

		var income = _kind == TransactionType.Income;
		var ranked = _payers
			.Where(p => p.IsActive && (!Lending || p.Kind == CounterpartyKind.Person))
			.OrderByDescending(p => Lending ? p.DebtCount : 0)
			.OrderByDescending(p => income ? p.IncomeCount : p.ExpenseCount)
			.ThenByDescending(p => p.LastUsed)
			.ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
			.Select(p => p.Name)
			.ToList();

		var shown = ranked.Take(FirstPayers).ToList();

		// The chosen one stays in view, new or not among the first.
		if (_payer != null && !shown.Any(n => SameName(n, _payer)))
			shown.Insert(0, _payer);

		foreach (var name in shown)
		{
			var chosen = _payer != null && SameName(name, _payer);
			var it = name;

			_payerRow.Children.Add(Chip(name, chosen, () =>
			{
				_payer = chosen ? null : it;
				_payerError.Show(null);
				ShowPayers();
				ShowLend();
			}, description: chosen ? $"{name}, chosen. Tap to clear." : name));
		}

		_payerRow.Children.Add(Chip("New…", false, () => _ = NewPayerAsync(), Icons.Plus, description: "Type a new name"));

		if (ranked.Count > FirstPayers)
			_payerRow.Children.Add(Chip("More…", false, () => _ = MorePayersAsync(ranked), description: "Choose from everyone"));
	}

	/// <summary>
	/// The household as chips, the account holder first and chosen until
	/// someone else is picked; tap the chosen one again to leave it not
	/// recorded. "New…" types a name, added when the entry is saved.
	/// </summary>
	private void ShowIntents()
	{
		_intentRow.Children.Clear();
		_intentSection.IsVisible = _kind == TransactionType.Expense;

		if (_kind != TransactionType.Expense)
			return;

		foreach (var intent in new[] { TransactionIntent.Planned, TransactionIntent.Unplanned, TransactionIntent.Impulse })
		{
			var chosen = _intent == intent;
			var it = intent;
			var name = Reviews.Text(intent);

			_intentRow.Children.Add(Chip(name, chosen, () =>
			{
				_intent = chosen ? null : it;
				_intentChosen = true;
				ShowIntents();
			}, description: chosen ? $"{name}, chosen. Tap to leave it untagged." : name));
		}
	}

	private void ShowSpenders()
	{
		_spenderRow.Children.Clear();

		if (_kind != TransactionType.Expense)
			return;

		if (!_spenderChosen && _spender == null && _members.FirstOrDefault(m => m.IsAccountHolder) is { } holder)
			_spender = holder.Name;

		var shown = _members.Where(m => m.IsActive).Select(m => m.Name).ToList();

		if (_spender != null && !shown.Any(n => SameName(n, _spender)))
			shown.Add(_spender);

		foreach (var name in shown)
		{
			var chosen = _spender != null && SameName(name, _spender);
			var it = name;

			_spenderRow.Children.Add(Chip(name, chosen, () =>
			{
				_spender = chosen ? null : it;
				_spenderChosen = true;
				ShowSpenders();
			}, description: chosen ? $"Spent by {name}, chosen. Tap to leave it not recorded." : $"Spent by {name}"));
		}

		_spenderRow.Children.Add(Chip("New…", false, () => _ = NewSpenderAsync(), Icons.Plus, description: "Add someone to the household"));
	}

	/// <summary>
	/// Active projects as chips: any for spending, business ones for money
	/// coming in (their sales). Tap the chosen one again to leave it out.
	/// Hidden when none fit, and for transfers, which never take one.
	/// </summary>
	private void ShowProjects()
	{
		_projectRow.Children.Clear();

		var fits = _projects.Where(p => Projects.Takes(p.Kind, _kind)).ToList();

		if (_project != null && !fits.Any(p => p.Id == _project.Id))
			_project = null;

		_projectSection.IsVisible = fits.Count > 0;

		foreach (var p in fits)
		{
			var chosen = _project?.Id == p.Id;
			var it = p;

			_projectRow.Children.Add(Chip(p.Name, chosen, () =>
			{
				_project = chosen ? null : it;
				ShowProjects();
			}, description: chosen ? $"Project {p.Name}, chosen. Tap to leave it out." : $"Project {p.Name}"));
		}
	}

	private async Task NewSpenderAsync()
	{
		var typed = await DisplayPromptAsync("Spent by", "Someone in your household: a partner, a child…", "OK", "Cancel", maxLength: Household.MaxName);
		var name = Counterparties.Clean(typed);

		if (name.Length == 0)
			return;

		_spender = _members.FirstOrDefault(m => SameName(m.Name, name))?.Name ?? name;
		_spenderChosen = true;
		ShowSpenders();
	}

	private static bool SameName(string a, string b) => Counterparties.Normalize(a) == Counterparties.Normalize(b);

	private async Task NewPayerAsync()
	{
		var title = KindPayerTitle();
		var typed = await DisplayPromptAsync(title, "A shop, your employer, a relative…", "OK", "Cancel", maxLength: Counterparties.MaxName);
		var name = Counterparties.Clean(typed);

		if (name.Length == 0)
			return;

		// A name already on the list is that one, whatever its spacing or case.
		_payer = _payers.FirstOrDefault(p => SameName(p.Name, name))?.Name ?? name;
		_payerError.Show(null);
		ShowPayers();
		ShowLend();
	}

	private string KindPayerTitle() => _kind switch
	{
		TransactionType.Income => "Received from",
		TransactionType.DebtOut => "Lent to",
		TransactionType.DebtIn => "Borrowed from",
		_ => "Paid to"
	};

	/// <summary>
	/// The "outside the usual arrangement" tap, for an expense to someone
	/// with a standing arrangement, with what is left of it. Off by
	/// default: the server counts anything beyond the agreed amount anyway.
	/// </summary>
	private void ShowOutside()
	{
		var arrangement = _kind == TransactionType.Expense && _payer != null
			? _payers.FirstOrDefault(p => SameName(p.Name, _payer))?.Arrangement
			: null;

		if (arrangement == null)
		{
			_outsideSection.IsVisible = false;
			_outside.IsToggled = false;
			return;
		}

		var p = arrangement.ThisPeriod;
		var left = Amounts.Format(p.Left, arrangement.Currency);

		_outsideSection.IsVisible = true;
		_outsideHint.Text = arrangement.Frequency == ArrangementFrequency.CaseByCase
			? $"{arrangement.Summary}. Tap if this request is not the usual one."
			: $"{arrangement.Summary}; {left} left for {p.Label}. Anything beyond it counts as outside anyway.";
	}

	private async Task MorePayersAsync(List<string> names)
	{
		var pick = await DisplayActionSheetAsync(KindPayerTitle(), "Cancel", null, names.ToArray());

		if (pick != null && names.Contains(pick))
		{
			_payer = pick;
			_payerError.Show(null);
			ShowPayers();
			ShowLend();
		}
	}

	private void ShowCategories()
	{
		_categoryGrid.Children.Clear();
		_categoryGrid.RowDefinitions.Clear();

		if (_kind is not (TransactionType.Expense or TransactionType.Income))
			return;

		var all = Choosable();
		var tiles = new List<View>();
		// CategoryIcons.Ink's colours, as a light and dark pair so a theme change repaints them.
		var inkPair = _kind == TransactionType.Income ? KindInk(TransactionType.Income) : ("#2A8F82", "#2A8F82");

		_noCategories.Text = $"There are no {_kind.ToString().ToLowerInvariant()} categories in use. Add them under More › Categories.";
		_noCategories.IsVisible = all.Count == 0;

		var shown = all;

		if (!_allCategories && all.Count > FirstTiles)
		{
			shown = all.Take(FirstTiles - 1).ToList();

			// The chosen one stays in view even when it isn't among the first.
			if (_categoryId is { } chosen && shown.All(c => c.Id != chosen) && all.FirstOrDefault(c => c.Id == chosen) is { } picked)
				shown[^1] = picked;
		}

		foreach (var c in shown)
		{
			var category = c;

			tiles.Add(Tile(CategoryIcons.Glyph(c.Icon), c.Name, inkPair, c.Id == _categoryId, () =>
			{
				_categoryId = category.Id;
				_categoryError.Show(null);

				// The tag last used with this category, only if it had one.
				if (!_intentChosen)
					_intent = QuickAddMemory.IntentFor(_session.Me?.Id, category.Id);

				ShowCategories();
				ShowIntents();
				ShowDescriptionHint();
			}));
		}

		if (all.Count > FirstTiles)
		{
			var more = _allCategories ? "Fewer" : "More…";

			tiles.Add(Tile(CategoryIcons.Glyph("three-dots"), more, Muted, false, () =>
			{
				_allCategories = !_allCategories;
				ShowCategories();
			}, _allCategories ? "Show fewer categories" : "Show all categories"));
		}

		for (var i = 0; i < tiles.Count; i++)
		{
			if (i % TileColumns == 0)
				_categoryGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

			_categoryGrid.Children.Add(tiles[i].Row(i / TileColumns).Column(i % TileColumns));
		}
	}

	private void ShowRepeat()
	{
		_repeatRow.Children.Clear();

		if (Lending)
			return;

		var last = QuickAddMemory.Last(_session.Me?.Id);
		var account = Account(last?.AccountId);

		// An entry with no account (0) can be repeated too, in the reporting currency.
		if (last == null || (last.AccountId > 0 && account is not { IsArchived: false }))
			return;

		var lastCurrency = account?.Currency ?? _session.Me?.ReportingCurrency ?? Currency.USD;

		var what = last.Description
			?? (last.Type == TransactionType.Transfer
				? Account(last.ToAccountId)?.Name is { } to ? $"Transfer to {to}" : "Transfer"
				: _categories.FirstOrDefault(c => c.Id == last.CategoryId)?.Name ?? last.Type.ToString());

		var amount = Amounts.Format(last.Amount, lastCurrency);

		_repeatRow.Children.Add(Chip("Repeat last", false, () => Repeat(last), Icons.Retry, $"{what} · {amount}",
			$"Repeat last: {what}, {amount}"));
	}

	private void ShowAmounts()
	{
		var from = Account(_accountId);
		var to = Account(_toAccountId);
		var currency = EntryCurrency();
		var symbol = currency == null ? string.Empty : MyFinances.Services.Money.Symbol(currency.Value);

		_amountText.Text = symbol + _amount.Display;
		_amountText.Opacity = _amount.IsEmpty ? 0.45 : 1;
		_currency.Content = currency == null ? null : Parts.CurrencyTag(currency.Value);
		SemanticProperties.SetDescription(_amountBox, _amount.IsEmpty ? "Amount, empty" : $"Amount: {_amountText.Text} {from?.Currency}");

		var showReceived = _kind == TransactionType.Transfer && from != null && to != null && from.Currency != to.Currency;
		_receivedSection.IsVisible = showReceived;

		if (!showReceived)
			_typingReceived = false;

		if (showReceived)
		{
			_receivedText.Text = MyFinances.Services.Money.Symbol(to!.Currency) + _received.Display;
			_receivedText.Opacity = _received.IsEmpty ? 0.45 : 1;
			_receivedText.Tinted(Label.TextColorProperty, KindInk(TransactionType.Transfer));
			_receivedHint.Text = $"{from!.Name} is in {from.Currency} and {to.Name} in {to.Currency}: tap above, then type how much {to.Currency} arrived.";
		}

		// Which one the number pad is typing into.
		_receivedBox.StrokeThickness = _typingReceived ? 2 : 1;
		_receivedBox.Themed(_typingReceived ? OnEdge : Edge, Card);
		_amountBox.StrokeThickness = showReceived && !_typingReceived ? 2 : 0;
		_amountBox.Themed(OnEdge, ("#00FFFFFF", "#00000000"));
	}

	private void ShowDates()
	{
		_dateRow.Children.Clear();

		_dateRow.Children.Add(Chip("Today", _day == Day.Today, () => SetDate(DateTime.Today, Day.Today)));
		_dateRow.Children.Add(Chip("Yesterday", _day == Day.Yesterday, () => SetDate(DateTime.Today.AddDays(-1), Day.Yesterday)));
		_dateRow.Children.Add(Chip(_day == Day.Picked ? _date.ToString("ddd d MMM") : "Pick…", _day == Day.Picked, PickDate, Icons.Calendar,
			description: _day == Day.Picked ? $"Date: {_date:d MMMM yyyy}. Pick another date" : "Pick a date"));
	}

	private void ShowDescriptionHint()
	{
		var fallback = DefaultDescription();
		_description.Placeholder = Lending ? "e.g. For school fees, back at month end"
			: fallback == null ? "e.g. Lunch with the team" : $"“{fallback}” if left empty";
	}

	private void ShowReceipt()
	{
		_receiptRow.IsVisible = _receipt != null;
		_receiptName.Text = _receipt?.FileName;
	}

	private static Button ReceiptButton(string text, string glyph, string description)
	{
		var button = new Button
		{
			Text = text,
			Style = Parts.Style("LightButton"),
			FontSize = 14,
			MinimumHeightRequest = 48,
			ContentLayout = new Button.ButtonContentLayout(Button.ButtonContentLayout.ImagePosition.Left, 8)
		};

		var icon = new FontImageSource { FontFamily = "FA", Glyph = glyph, Size = 15 };
		icon.SetAppThemeColor(FontImageSource.ColorProperty, Color.FromArgb("#10675D"), Color.FromArgb("#9FCDC7"));
		button.ImageSource = icon;

		SemanticProperties.SetDescription(button, description);
		return button;
	}

	// ---------- Reacting ----------

	private void Press(char key)
	{
		var target = _typingReceived ? _received : _amount;
		target.Press(key);

		(_typingReceived ? _receivedError : _amountError).Show(null);
		ShowAmounts();
	}

	private void TypeInto(bool received)
	{
		_description.Unfocus();
		_typingReceived = received;
		_padArea.IsVisible = true;
		ShowAmounts();
	}

	private void SetDate(DateTime date, Day day)
	{
		_date = DateOnly.FromDateTime(date);
		_day = day;
		_dateError.Show(null);
		ShowDates();
	}

	private void PickDate()
	{
		_picking = true;
		_datePicker.Date = _date.ToDateTime(TimeOnly.MinValue);
		_datePicker.IsOpen = true;
	}

	private void PickedDate()
	{
		if (!_picking || _datePicker.Date is not { } picked)
			return;

		_picking = false;

		var day = picked.Date == DateTime.Today ? Day.Today
			: picked.Date == DateTime.Today.AddDays(-1) ? Day.Yesterday
			: Day.Picked;

		SetDate(picked.Date, day);
	}

	private void Repeat(QuickAddEntry last)
	{
		_kind = last.Type;
		// 0 was "None": keep the chosen account in the background for a later switch.
		_noAccount = last.AccountId <= 0;
		_accountId = last.AccountId > 0 ? last.AccountId : _accountId;
		_toAccountId = Account(last.ToAccountId) is { IsArchived: false } ? last.ToAccountId : null;
		_categoryId = last.CategoryId;
		_payer = last.Counterparty;
		// An expense repeats its spender (or its "not recorded"); anything else leaves the default.
		_spender = last.Type == TransactionType.Expense ? last.Spender : null;
		_spenderChosen = last.Type == TransactionType.Expense;
		_intent = last.Type == TransactionType.Expense ? last.Intent : null;
		_intentChosen = _intent != null;
		// The same project, while it is still active.
		_project = _projects.FirstOrDefault(p => p.Id == last.ProjectId);
		_allCategories = false;

		if (_categoryId != null && !Choosable().Any(c => c.Id == _categoryId))
			_categoryId = null;

		_amount.Set(last.Amount);

		if (last.ToAmount is { } received)
			_received.Set(received);
		else
			_received.Clear();

		_typingReceived = false;
		_description.Text = last.Description;

		foreach (var error in Errors())
			error.Show(null);

		SetKind(_kind);
		Feedback.Buzz();
	}

	private async Task UseReceiptAsync(Func<Task<(ReceiptPick? Pick, string? Problem)>> get)
	{
		try
		{
			var (pick, problem) = await get();

			if (problem != null)
				await DisplayAlertAsync("Receipt", problem, "OK");

			if (pick != null)
			{
				_receipt = pick;
				ShowReceipt();
			}
		}
		catch (Exception ex) when (ex is PermissionException or FeatureNotSupportedException)
		{
			await DisplayAlertAsync("Receipt", "The phone didn't allow that. Try choosing a file instead.", "OK");
		}
	}

	/// <summary>
	/// The full form, with what is entered so far. It takes the place of
	/// this screen, so going back from it returns to where quick add was opened.
	/// </summary>
	private async Task OpenFullFormAsync()
	{
		var query = new Dictionary<string, object> { ["type"] = _kind.ToString() };

		if (!NoAccount && _accountId is { } account)
			query["accountId"] = account;

		// Read by the full form once it takes them (see the report); ignored until then.
		if (!_amount.IsEmpty)
			query["amount"] = _amount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

		if (_kind != TransactionType.Transfer && _categoryId is { } category)
			query["categoryId"] = category;

		if (_kind == TransactionType.Transfer && _toAccountId is { } to)
			query["toAccountId"] = to;

		if (_kind == TransactionType.Transfer && !_received.IsEmpty)
			query["toAmount"] = _received.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

		if (!string.IsNullOrWhiteSpace(_description.Text))
			query["description"] = _description.Text.Trim();

		if (_kind != TransactionType.Transfer && _payer != null)
			query["counterparty"] = _payer;

		// Empty says "not recorded", so the form does not pick the account holder again.
		if (_kind == TransactionType.Expense)
			query["spender"] = _spender ?? string.Empty;

		if (_kind == TransactionType.Expense && _intent is { } intent)
			query["intent"] = intent.ToString();

		if (_kind != TransactionType.Transfer && _project != null)
			query["projectId"] = _project.Id;

		query["date"] = _date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

		_closing = true;
		await Shell.Current.GoToAsync($"../{AppShell.Routes.TransactionForm}", query);
	}

	// ---------- Saving ----------

	private string? DefaultDescription()
	{
		if (_kind == TransactionType.Transfer)
			return Account(_toAccountId) is { } to ? $"Transfer to {to.Name}" : null;

		return _categories.FirstOrDefault(c => c.Id == _categoryId)?.Name;
	}

	private Label[] Errors() =>
		[_amountError, _accountError, _payerError, _categoryError, _toError, _receivedError, _dateError, _descriptionError];

	/// <summary>Lend or Borrow as the website takes it, or null with the problems shown.</summary>
	private LendRequest? ReadLend()
	{
		var amount = _amount.Value;
		var from = _noAccount ? null : Account(_accountId);

		foreach (var error in Errors())
			error.Show(null);

		_amountError.Show(_amount.IsEmpty || amount <= 0 ? "Enter an amount above zero."
			: amount > MaxAmount ? "That amount is too large." : null);
		_accountError.Show(!_noAccount && from == null ? "Choose an account, or None." : null);
		_payerError.Show(_payer == null ? (_kind == TransactionType.DebtOut ? "Say who you lent it to." : "Say who you borrowed it from.") : null);
		_dateError.Show(from != null && _date < from.OpeningDate ? $"{from.Name} was opened on {from.OpeningDate:d MMM yyyy}; the date cannot be earlier." : null);

		if (Errors().FirstOrDefault(e => e.IsVisible) is { } first)
		{
			if (first != _amountError)
				_ = _scroll.ScrollToAsync(first, ScrollToPosition.Center, true);

			return null;
		}

		var note = _description.Text?.Trim();

		return new LendRequest
		{
			Direction = _kind == TransactionType.DebtOut ? DebtDirection.OwedToMe : DebtDirection.IOwe,
			Name = _payer,
			Amount = amount,
			AccountId = from?.Id,
			Currency = LendCurrency(),
			Date = _date,
			DueDate = _due,
			Notes = string.IsNullOrEmpty(note) ? null : note
		};
	}

	/// <summary>
	/// Lend or Borrow: sent at once, or kept in the People queue until
	/// there is a connection (the website takes the name, so someone new
	/// can be named offline). A refusal stays here with its reason.
	/// </summary>
	private async Task SaveLendAsync()
	{
		if (ReadLend() is not { } request)
			return;

		var money = Amounts.Format(request.Amount, request.Currency ?? Currency.USD);
		var summary = _kind == TransactionType.DebtOut ? $"Lend {money} to {request.Name}" : $"Borrow {money} from {request.Name}";

		_saving = true;
		_save.IsEnabled = false;

		try
		{
			var result = await _changes.SendAsync<PeopleChangeResponse>(HttpMethod.Post, "people/lend", request, summary, PeopleRoutes.Group);

			var message = result.Queued
				? PlanParts.SavedOffline
				: result.Value?.Note is { } note ? $"{result.Value.Message} {note}" : result.Value?.Message ?? "Saved";

			Feedback.Done(message);

			_closing = true;
			await Shell.Current.GoToAsync("..");
		}
		catch (ApiException ex)
		{
			_notice.Show($"Not accepted: {ex.Message}", Icons.Warning);
			await _scroll.ScrollToAsync(0, 0, true);
		}
		finally
		{
			_saving = false;

			if (!_closing)
				_save.IsEnabled = true;
		}
	}

	/// <summary>
	/// "Was this a gift or a loan?" after an expense, when the server says
	/// to ask (the same person paid again and again, no loan open).
	/// </summary>
	private async Task<GiftOrLoanAsk?> AskAsync()
	{
		try
		{
			return await _api.GetAsync<GiftOrLoanAsk>($"people/ask?clientId={_clientId}");
		}
		catch (Exception)
		{
			return null;
		}
	}

	private static async Task AnswerAsync(GiftOrLoanAsk ask)
	{
		const string gift = "A gift";
		const string loan = "A loan";

		if (Shell.Current?.CurrentPage is not { } page)
			return;

		var pick = await page.DisplayActionSheetAsync(ask.Text, "Cancel", null, gift, loan);

		if (pick is not (gift or loan))
			return;

		var changes = IPlatformApplication.Current?.Services.GetService<Changes>();

		if (changes == null)
			return;

		try
		{
			var result = await changes.SendAsync<PeopleChangeResponse>(HttpMethod.Post, "people/gift-or-loan",
				new GiftOrLoanRequest { TransactionId = ask.TransactionId, Answer = pick == loan ? GiftOrLoanAnswer.Loan : GiftOrLoanAnswer.Gift },
				$"{(pick == loan ? "Loan" : "Gift")} · {ask.Name}", PeopleRoutes.Group);

			PlanParts.Saved(result.Queued, result.Value?.Message ?? "Saved");
		}
		catch (ApiException ex)
		{
			await page.DisplayAlertAsync("Not saved", ex.Message, "OK");
		}
	}

	/// <summary>The entry as the website takes it, or null with the problems shown.</summary>
	private TransactionRequest? Read()
	{
		var amount = _amount.Value;
		var received = _received.Value;
		var from = NoAccount ? null : Account(_accountId);
		var to = Account(_toAccountId);
		var category = _kind == TransactionType.Transfer ? null : _categories.FirstOrDefault(c => c.Id == _categoryId);
		var typed = _description.Text?.Trim() ?? string.Empty;

		// The website requires a description: the category's name (or "Transfer to …") stands in.
		var description = typed.Length > 0 ? typed : DefaultDescription() ?? string.Empty;

		if (description.Length > MaxDescription)
			description = description[..MaxDescription];

		_amountError.Show(_amount.IsEmpty || amount <= 0 ? "Enter an amount above zero."
			: amount > MaxAmount ? "That amount is too large." : null);
		_accountError.Show(from == null && !NoAccount
			? _kind == TransactionType.Transfer ? "A transfer needs two accounts. Choose where the money comes from." : "Choose an account, or None."
			: null);
		_categoryError.Show(_kind != TransactionType.Transfer && category == null ? "Choose a category." : null);
		_toError.Show(_kind == TransactionType.Transfer
			? to == null ? "Choose where the money went." : to.Id == from?.Id ? "Choose a different account." : null
			: null);
		_receivedError.Show(_receivedSection.IsVisible
			? received <= 0 ? "Enter the amount that arrived." : received > MaxAmount ? "The amount received is too large." : null
			: null);
		_dateError.Show(
			from != null && _date < from.OpeningDate ? $"{from.Name} was opened on {from.OpeningDate:d MMM yyyy}; the date cannot be earlier."
			: _kind == TransactionType.Transfer && to != null && _date < to.OpeningDate ? $"{to.Name} was opened on {to.OpeningDate:d MMM yyyy}; the date cannot be earlier."
			: null);
		_descriptionError.Show(_kind == TransactionType.Transfer && description.Length == 0 ? "Say what it was." : null);

		if (Errors().FirstOrDefault(e => e.IsVisible) is { } first)
		{
			if (first != _amountError)
				_ = _scroll.ScrollToAsync(first, ScrollToPosition.Center, true);

			return null;
		}

		return new TransactionRequest
		{
			ClientId = _clientId,
			Type = _kind,
			Date = _date,
			Description = description,
			Amount = amount,
			// 0 is "no account": the server files it in the hidden automatic one.
			AccountId = from?.Id ?? 0,
			ToAccountId = _kind == TransactionType.Transfer ? to!.Id : null,
			ToAmount = _receivedSection.IsVisible ? received : null,
			CategoryId = category?.Id,
			Counterparty = _kind == TransactionType.Transfer ? null : _payer,
			Spender = _kind == TransactionType.Expense ? _spender : null,
			Intent = _kind == TransactionType.Expense ? _intent : null,
			OutsideArrangement = _outsideSection.IsVisible ? _outside.IsToggled : null,
			// The name goes too, in case the project's id changed while this waited offline.
			ProjectId = _projectSection.IsVisible ? _project?.Id : null,
			Project = _projectSection.IsVisible ? _project?.Name : null
		};
	}

	/// <summary>
	/// Saved as the full form saves a new transaction: queued with the
	/// id made on this phone (and the receipt), then sent at once. Saving
	/// again after a refusal changes the waiting entry instead of adding
	/// one, and the website takes a repeated id as the same entry.
	/// </summary>
	/// <summary>
	/// What the expense just saved did to the plan, as the website says
	/// after saving: only when its line is now stretched or over, with
	/// how much later the first goal comes. Nothing when it can't be had.
	/// </summary>
	private async Task<PlanEntryEffect?> EffectAsync()
	{
		try
		{
			return await _api.GetAsync<PlanEntryEffect>($"plans/effect?clientId={_clientId}");
		}
		catch (Exception)
		{
			return null;
		}
	}

	private async Task SaveAsync()
	{
		if (_saving || _closing)
			return;

		if (Lending)
		{
			await SaveLendAsync();
			return;
		}

		if (Read() is not { } request)
			return;

		var currency = EntryCurrency() ?? Currency.USD;
		var summary = $"{request.Description} · {Amounts.Format(request.Amount, currency)}";
		var outbox = _sync.Outbox;

		_saving = true;
		_save.IsEnabled = false;

		try
		{
			var waiting = (await outbox.AllAsync()).Any(o => o.Kind == OperationKind.CreateTransaction && o.ClientId == _clientId);

			if (waiting)
			{
				// Turned down before: the waiting entry is changed, not added again.
				await outbox.QueueUpdateAsync(null, _clientId, request, summary);

				if (_receipt != null)
					await outbox.QueueReceiptAsync(null, _clientId, _receipt.Bytes, _receipt.FileName, request.Description);
				else if (_receiptQueued)
					await outbox.QueueRemoveReceiptAsync(null, _clientId, request.Description);
			}
			else
			{
				await outbox.QueueCreateAsync(request, summary, _receipt?.Bytes, _receipt?.FileName);
			}

			_receiptQueued = _receipt != null;

			var outcome = await _sync.SendAsync();

			// Turned down: stay here with the reason, to fix and save again.
			var refused = (await outbox.AllAsync()).Where(o => o.Failed && o.ClientId == _clientId).ToList();

			if (refused.FirstOrDefault(o => o.Kind == OperationKind.CreateTransaction) is { } notAccepted)
			{
				_notice.Show($"Not accepted: {notAccepted.Error}", Icons.Warning);
				await _scroll.ScrollToAsync(0, 0, true);
				return;
			}

			QuickAddMemory.Remember(_session.Me?.Id, new QuickAddEntry(
				request.Type,
				request.Amount,
				request.AccountId,
				request.CategoryId,
				request.ToAccountId,
				request.ToAmount,
				string.IsNullOrWhiteSpace(_description.Text) ? null : request.Description,
				request.Counterparty,
				request.Spender,
				request.ProjectId,
				request.Intent));

			// The entry went in; only its receipt was turned down.
			if (refused.Count > 0)
			{
				await DisplayAlertAsync("Receipt not attached",
					$"The {_kind.ToString().ToLowerInvariant()} was saved, but not its receipt: {refused[0].Error}", "OK");
			}

			var offline = outcome is SyncOutcome.Offline or SyncOutcome.TryLater;
			var effect = !offline && _kind == TransactionType.Expense ? await EffectAsync() : null;
			var effectText = effect is { Status: PlanLineStatus.Stretch or PlanLineStatus.Over, Text: { } text } ? text : null;
			var message = offline
				? "Saved on your phone — it goes when you're back online"
				: effectText != null ? $"{_kind} saved. {effectText}" : $"{_kind} saved";

			// Past the line's limit: offer to say what covered the extra.
			if (effect?.Cover is { Extra: > 0 } offer)
			{
				Feedback.WithAction($"{message} Say what covers the extra {Amounts.Format(offer.Extra, offer.Currency)}?", "Cover it", async () =>
				{
					var changes = IPlatformApplication.Current?.Services.GetService<Changes>();

					if (changes != null && Shell.Current?.CurrentPage is { } page)
						await CoverParts.ChooseAsync(page, offer, changes);
				});
			}
			else if (!offline && _kind == TransactionType.Expense && request.Counterparty != null && await AskAsync() is { } ask)
			{
				Feedback.WithAction($"{message}. {ask.Text}", "Answer", () => AnswerAsync(ask), seconds: 10);
			}
			else
			{
				// Undo for a few seconds: a waiting entry leaves the queue, a sent one is taken back.
				Undo.Offer(message, null, _clientId, summary, isNew: true);
			}

			_closing = true;
			await Shell.Current.GoToAsync("..");
		}
		finally
		{
			_saving = false;

			if (!_closing)
				_save.IsEnabled = Active().Count > 0;
		}
	}
}
