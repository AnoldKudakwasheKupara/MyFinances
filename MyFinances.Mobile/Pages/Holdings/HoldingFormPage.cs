using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// A new asset or liability with what it is worth today, or changes
/// to one, with the website form's fields and messages. Offline, it
/// waits to be sent and the list shows it as waiting.
/// </summary>
public sealed class HoldingFormPage : ContentPage, IQueryAttributable
{
	private static readonly HoldingKind[] Kinds = Enum.GetValues<HoldingKind>();
	private static readonly HoldingCategory[] Categories = Enum.GetValues<HoldingCategory>();
	private static readonly Currency[] Currencies = Enum.GetValues<Currency>();

	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Changes _changes;
	private readonly Session _session;

	private readonly Label _lede = new() { Style = Parts.Style("Secondary") };
	private readonly Picker _kind = new() { Title = "Kind" };
	private readonly Entry _name = new();
	private readonly Picker _category = new() { Title = "Category" };
	private readonly Picker _currency = new() { Title = "Currency" };
	private readonly Switch _acquiredKnown = new() { VerticalOptions = LayoutOptions.Center };
	private readonly DatePicker _acquiredOn = new() { Format = "dd MMM yyyy", IsVisible = false };
	private readonly Label _valueLabel = new() { Style = Parts.Style("FieldLabel") };
	private readonly Entry _value = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly DatePicker _valuedOn = new() { Format = "dd MMM yyyy" };
	private readonly Switch _closed = new() { VerticalOptions = LayoutOptions.Center };
	private readonly Editor _notes = new() { AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = 70 };
	private readonly Entry _putIn = new() { Keyboard = Keyboard.Numeric, Placeholder = "Optional" };
	private readonly Label _putInError = Parts.ErrorLabel();
	private readonly VerticalStackLayout _putInField;
	private readonly VerticalStackLayout _createOnly = new();
	private readonly VerticalStackLayout _editOnly = new() { IsVisible = false };

	private readonly Label _nameError = Parts.ErrorLabel();
	private readonly Label _valueError = Parts.ErrorLabel();
	private readonly Notice _notice = new();
	private readonly Button _save = new() { Text = "Add" };

	private IDictionary<string, object> _query = new Dictionary<string, object>();
	private bool _started;
	private int? _id;

	public HoldingFormPage(ApiClient api, DataStore data, Changes changes, Session session)
	{
		_api = api;
		_data = data;
		_changes = changes;
		_session = session;

		Title = "Add asset";

		foreach (var k in Kinds)
			_kind.Items.Add(k.ToString());

		foreach (var c in Categories)
			_category.Items.Add(c.Text());

		foreach (var c in Currencies)
			_currency.Items.Add(c.ToString());

		_kind.SelectedIndex = 0;
		_category.SelectedIndex = Array.IndexOf(Categories, HoldingCategory.Property);
		_currency.SelectedIndex = Math.Max(0, Array.IndexOf(Currencies, _session.Me?.ReportingCurrency ?? Currency.USD));
		_acquiredOn.Date = DateTime.Today;
		_valuedOn.Date = DateTime.Today;

		_kind.SelectedIndexChanged += (_, _) => ShowKind();
		_acquiredKnown.Toggled += (_, e) => _acquiredOn.IsVisible = e.Value;
		_save.Clicked += async (_, _) => await SaveAsync();

		var cancel = new Button { Text = "Cancel", Style = Parts.Style("LightButton") };
		cancel.Clicked += async (_, _) => await Shell.Current.GoToAsync("..");

		_createOnly.Children.Add(new VerticalStackLayout
		{
			Children = { _valueLabel, new Border { Style = Parts.Style("Field"), Content = _value }, _valueError }
		});
		_createOnly.Children.Add(Parts.Field("Valued on", _valuedOn));

		_editOnly.Children.Add(SwitchRow("Sold or settled", _closed, "Kept for history but left out of your net worth."));
		_putInField = Parts.Field("Amount put in", _putIn,
			"What you paid for it or put in, so it can show what it has gained or lost. Spending on a project that builds it is added on its own.", _putInError);

		ShowKind();

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Spacing = 14,
				Children =
				{
					_notice,
					_lede,
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Children =
							{
								Parts.Field("Kind", _kind),
								Parts.Field("Name", _name, error: _nameError),
								Parts.Field("Category", _category),
								Parts.Field("Currency", _currency),
								SwitchRow("Acquired on a known date", _acquiredKnown, null),
								_acquiredOn,
								_putInField,
								_createOnly,
								_editOnly,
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

	private static View SwitchRow(string label, Switch toggle, string? hint)
	{
		var stack = new VerticalStackLayout
		{
			Margin = new Thickness(0, 12, 0, 0),
			Children =
			{
				new Grid
				{
					ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
					Children =
					{
						new Label { Text = label, Style = Parts.Style("FieldLabel"), VerticalOptions = LayoutOptions.Center },
						toggle.Column(1)
					}
				}
			}
		};

		if (hint != null)
			stack.Children.Add(new Label { Text = hint, Style = Parts.Style("Muted") });

		return stack;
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

		if (_query.TryGetValue("kind", out var kind) && Enum.TryParse<HoldingKind>(kind.ToString(), out var k))
		{
			_kind.SelectedIndex = Array.IndexOf(Kinds, k);
			_category.SelectedIndex = Array.IndexOf(Categories, k == HoldingKind.Asset ? HoldingCategory.Property : HoldingCategory.Loan);
		}

		if (_query.TryGetValue("id", out var id))
			await LoadAsync(int.Parse(id.ToString()!));
	}

	private HoldingKind Kind => Kinds[Math.Max(0, _kind.SelectedIndex)];

	private void ShowKind()
	{
		var asset = Kind == HoldingKind.Asset;

		if (_id == null)
			Title = asset ? "Add asset" : "Add liability";

		_name.Placeholder = asset ? "e.g. House in Borrowdale" : "e.g. Edgars account";
		_putInField.IsVisible = asset;
		_valueLabel.Text = asset ? "What it is worth today" : "What is owed today";
		_lede.Text = (asset
			? "Something you own that is not an account: a house, a car, equipment, a share in a business."
			: "Something you owe that is not tracked under Debts & Loans, such as a store account or tax due.")
			+ " Do not add bank balances or debts here — they are already counted.";
	}

	private async Task LoadAsync(int id)
	{
		_id = id;
		_save.Text = "Save changes";
		_createOnly.IsVisible = false;
		_editOnly.IsVisible = true;

		var loaded = await _data.LoadAsync($"holding-{id}", () => _api.GetAsync<HoldingDetailResponse>($"holdings/{id}"));
		var h = loaded.Value?.Holding
			?? (await _data.CachedAsync<List<HoldingResponse>>(HoldingsPage.Group))?.FirstOrDefault(x => x.Id == id);

		_notice.Show(loaded.Problem);

		if (h == null)
		{
			_save.IsEnabled = false;
			return;
		}

		Title = "Edit " + h.Name;
		_kind.SelectedIndex = Array.IndexOf(Kinds, h.Kind);
		_name.Text = h.Name;
		_category.SelectedIndex = Array.IndexOf(Categories, h.Category);
		_currency.SelectedIndex = Array.IndexOf(Currencies, h.Currency);
		_acquiredKnown.IsToggled = h.AcquiredOn != null;
		_acquiredOn.Date = (h.AcquiredOn ?? HoldingsParts.Today).ToDateTime(TimeOnly.MinValue);
		_closed.IsToggled = h.IsClosed;
		_notes.Text = h.Notes;
		_putIn.Text = h.AmountPutIn is { } putIn ? Parts.AmountText(putIn) : null;
		ShowKind();
	}

	private async Task SaveAsync()
	{
		var name = _name.Text?.Trim() ?? string.Empty;
		var value = 0m;

		_nameError.Show(name.Length == 0 ? "The Name field is required."
			: name.Length > 100 ? "Keep the name to 100 characters." : null);

		if (_id == null)
		{
			_valueError.Show(string.IsNullOrWhiteSpace(_value.Text) ? "Enter what it is worth today."
				: !Parts.TryAmount(_value.Text, out value) || value < 0 ? "Enter a value of zero or more."
				: null);
		}

		var putIn = 0m;
		_putInError.Show(Kind == HoldingKind.Asset && !string.IsNullOrWhiteSpace(_putIn.Text) && (!Parts.TryAmount(_putIn.Text, out putIn) || putIn < 0)
			? "Enter an amount of zero or more."
			: null);

		if (_nameError.IsVisible || _valueError.IsVisible || _putInError.IsVisible)
			return;

		var request = new HoldingRequest
		{
			Kind = Kind,
			Name = name,
			Category = Categories[Math.Max(0, _category.SelectedIndex)],
			Currency = Currencies[Math.Max(0, _currency.SelectedIndex)],
			AcquiredOn = _acquiredKnown.IsToggled ? DateOnly.FromDateTime(_acquiredOn.Date ?? DateTime.Today) : null,
			Value = _id == null ? value : null,
			ValuedOn = _id == null ? DateOnly.FromDateTime(_valuedOn.Date ?? DateTime.Today) : null,
			IsClosed = _id != null && _closed.IsToggled,
			Notes = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim(),
			// Empty takes it away (0); a liability has none.
			AmountPutIn = Kind == HoldingKind.Asset && !string.IsNullOrWhiteSpace(_putIn.Text) ? putIn : 0
		};

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			if (_id == null)
			{
				var result = await _changes.SendAsync<HoldingDetailResponse>(HttpMethod.Post, "holdings", request,
					$"New {Kind.ToString().ToLowerInvariant()}: {name}", HoldingsPage.Group);

				PlanParts.Saved(result.Queued, Kind == HoldingKind.Asset ? "Asset saved" : "Liability saved");

				await Shell.Current.GoToAsync(result.Value is { } saved && !result.Queued
					? $"../{HoldingsRoutes.Holding}?id={saved.Holding.Id}"
					: "..");
			}
			else
			{
				var result = await _changes.SendAsync<HoldingDetailResponse>(HttpMethod.Put, $"holdings/{_id}", request,
					$"Changes to {name}", $"holding:{_id}");

				PlanParts.Saved(result.Queued, Kind == HoldingKind.Asset ? "Asset saved" : "Liability saved");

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
