using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>Routes and words for the import screens.</summary>
public static class ImportRoutes
{
	public const string Imports = "imports";
	public const string Review = "import-review";
	public const string Row = "import-row";
	public const string Rules = "import-rules";

	public const string CacheKey = "imports";

	public static string CacheKeyOf(int id) => $"import-{id}";

	public const string Offline = "Importing needs a connection: the statement is read on the server. Nothing was lost; try again when you're online.";
}

/// <summary>
/// Import: paste the text of bank or mobile-money messages (the app never
/// reads messages itself), or pick a .csv or .xlsx file. Every row waits
/// for review; nothing is added until it is posted. Past imports below.
/// </summary>
public sealed class ImportsPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;

	private readonly Notice _notice = new();
	private readonly Editor _text = new()
	{
		Placeholder = "e.g. Confirmed. You have paid USD 25.00 to OK Zimbabwe on 03/12/2026…",
		AutoSize = EditorAutoSizeOption.TextChanges,
		MinimumHeightRequest = 140
	};
	private readonly Picker _account = new() { Title = "Account" };
	private readonly Label _textError = Parts.ErrorLabel();
	private readonly Button _read = new() { Text = "Read the statement" };
	private readonly Button _file = new() { Text = "Pick a .csv or .xlsx file", Style = Parts.Style("LightButton") };
	private readonly VerticalStackLayout _list = new() { Spacing = 12 };
	private List<AccountResponse> _accounts = [];

	public ImportsPage(ApiClient api, DataStore data, Session session)
	{
		_api = api;
		_data = data;
		_session = session;

		Title = "Import";
		Kit.AddInfo(this, Capture.ImportHelp + " Rules fill in who and the category; a row that looks like an entry you already have is flagged.");

		ToolbarItems.Add(new ToolbarItem
		{
			Text = "Rules",
			IconImageSource = new FontImageSource { FontFamily = "FA", Glyph = Icons.SignsPost, Size = 18, Color = Palette.Muted },
			Command = new Command(async () => await Shell.Current.GoToAsync(ImportRoutes.Rules))
		});

		_read.Clicked += async (_, _) => await PasteAsync();
		_file.Clicked += async (_, _) => await UploadAsync();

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
							Spacing = 8,
							Children =
							{
								new Label { Text = "Paste a statement", Style = Parts.Style("PanelTitle") },
								PlanParts.Muted(Capture.PasteHelp),
								new Border { Style = Parts.Style("Field"), Content = _text },
								_textError,
								Parts.Field("Into account", _account),
								_read
							}
						}
					},
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Spacing = 8,
							Children =
							{
								new Label { Text = "Or a file", Style = Parts.Style("PanelTitle") },
								PlanParts.Muted("A bank export or your own spreadsheet. The columns are guessed; you can correct them on the website."),
								_file
							}
						}
					},
					new Label { Text = "Your imports", Style = Parts.Style("PanelTitle") },
					_list
				}
			}
		};
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		if (_accounts.Count == 0)
		{
			_accounts = ((await _data.LoadAsync("accounts", _api.AccountsAsync)).Value ?? []).Where(a => !a.IsArchived).ToList();
			_account.Items.Clear();
			foreach (var a in _accounts)
				_account.Items.Add($"{a.Name} · {a.Currency}");
			_account.SelectedIndex = Math.Max(0, _accounts.FindIndex(a => a.Id == _session.Me?.DefaultAccountId));
		}

		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync(ImportRoutes.CacheKey, _api.ImportsAsync);
		_list.Children.Clear();

		if (loaded.Value is not { } batches || batches.Count == 0)
		{
			_list.Children.Add(PlanParts.Muted(loaded.Problem ?? "Nothing imported yet."));
			return;
		}

		foreach (var b in batches.Take(30))
		{
			var parts = new List<string>();
			if (b.Waiting > 0) parts.Add($"{b.Waiting} to review");
			if (b.Posted > 0) parts.Add($"{b.Posted} added");
			if (b.Skipped > 0) parts.Add($"{b.Skipped} skipped");
			if (b.Duplicates > 0) parts.Add($"{b.Duplicates} possible duplicates");

			var id = b.Id;
			_list.Children.Add(new Border
			{
				Style = Parts.Style("Card"),
				Content = new Grid
				{
					ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
					ColumnSpacing = 12,
					Children =
					{
						Parts.IconTile(b.Kind == ImportKind.Pasted ? Icons.Paste : Icons.FileImport, size: 34),
						new VerticalStackLayout
						{
							Spacing = 2,
							Children =
							{
								new Label { Text = b.Source, Style = Parts.Style("RowTitle"), LineBreakMode = LineBreakMode.MiddleTruncation },
								new Label { Text = $"{Display.Date(DateOnly.FromDateTime(b.CreatedAt.ToLocalTime()), _session.Me?.DateFormat)} · {string.Join(" · ", parts)}", Style = Parts.Style("Muted") }
							}
						}.Column(1),
						new Label { Text = Icons.ChevronRight, FontFamily = "FA", FontSize = 12, TextColor = Palette.Muted, VerticalOptions = LayoutOptions.Center }.Column(2)
					}
				}
			}.OnTap(() => Shell.Current.GoToAsync($"{ImportRoutes.Review}?id={id}")));
		}
	}

	private int? AccountId => _account.SelectedIndex >= 0 && _account.SelectedIndex < _accounts.Count ? _accounts[_account.SelectedIndex].Id : null;

	private async Task PasteAsync()
	{
		_textError.Show(string.IsNullOrWhiteSpace(_text.Text) ? "Paste the text of your statement or messages first." : null);

		if (_textError.IsVisible)
			return;

		_read.IsEnabled = false;
		_notice.Hide();

		try
		{
			var details = await _api.PasteAsync(new ImportPasteRequest { Text = _text.Text!, AccountId = AccountId });
			_text.Text = string.Empty;
			Feedback.Done($"{details.Rows.Count} row(s) read. Nothing is added until you post them.");
			await Shell.Current.GoToAsync($"{ImportRoutes.Review}?id={details.Batch.Id}");
		}
		catch (OfflineException)
		{
			// The text stays in the box.
			_notice.Show(ImportRoutes.Offline);
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
		finally
		{
			_read.IsEnabled = true;
		}
	}

	private async Task UploadAsync()
	{
		FileResult? file;

		try
		{
			file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Pick a .csv or .xlsx file" });
		}
		catch (Exception)
		{
			file = null;
		}

		if (file == null)
			return;

		if (!file.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) &&
		    !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) &&
		    !file.FileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
		{
			_notice.Show("Pick a .csv or .xlsx file.", Icons.Warning);
			return;
		}

		_file.IsEnabled = false;
		_notice.Hide();

		try
		{
			await using var stream = await file.OpenReadAsync();
			using var memory = new MemoryStream();
			await stream.CopyToAsync(memory);

			var batches = await _api.UploadImportAsync(memory.ToArray(), file.FileName, AccountId);
			Feedback.Done("Read. Nothing is added until you post the rows.");

			if (batches.FirstOrDefault() is { } first)
				await Shell.Current.GoToAsync($"{ImportRoutes.Review}?id={first.Id}");
			else
				await LoadAsync();
		}
		catch (OfflineException)
		{
			_notice.Show(ImportRoutes.Offline);
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
		finally
		{
			_file.IsEnabled = true;
		}
	}
}
