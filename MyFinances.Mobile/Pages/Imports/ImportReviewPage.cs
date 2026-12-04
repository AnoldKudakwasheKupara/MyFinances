using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// The review queue of one import: each row with its date, description,
/// amount in or out, who, category, and what needs fixing or looks like a
/// duplicate. Tap a row to correct or skip it. "Post" adds the rows that
/// are ready; possible duplicates wait unless posted one by one. A
/// balances sheet offers "Use these as my starting balances".
/// </summary>
public sealed class ImportReviewPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Session _session;
	private readonly SyncService _sync;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private int _id;

	public ImportReviewPage(ApiClient api, DataStore data, Session session, SyncService sync)
	{
		_api = api;
		_data = data;
		_session = session;
		_sync = sync;

		Title = "Review import";
		Kit.AddInfo(this, Capture.ImportHelp + " Tap a row to change it or skip it. A change to who or the category is remembered for the next import.");

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Spacing = 14,
				Children = { _notice, _busy, _body }
			}
		};

		Amounts.Changed += () => MainThread.BeginInvokeOnMainThread(async () => await LoadAsync());
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query) =>
		_id = int.Parse(query["id"].ToString()!);

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync(ImportRoutes.CacheKeyOf(_id), () => _api.ImportAsync(_id));
		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value != null)
			Draw(loaded.Value);
	}

	private void Draw(ImportDetailsResponse d)
	{
		_body.Children.Clear();

		var b = d.Batch;
		var waiting = d.Rows.Where(r => r.Status == ImportRowStatus.Waiting).ToList();
		var ready = waiting.Count(r => r.Problem == null && r.DuplicateOfId == null);

		_body.Children.Add(new Label { Text = b.Source, Style = Parts.Style("Heading"), FontSize = 18 });
		_body.Children.Add(PlanParts.Detail(
			$"{waiting.Count} to review · {b.Posted} added · {b.Skipped} skipped" +
			(b.Duplicates > 0 ? $" · {b.Duplicates} possible duplicate{(b.Duplicates == 1 ? "" : "s")}" : "") +
			(b.Problems > 0 ? $" · {b.Problems} to fix" : "")));

		if (b.Kind == ImportKind.Balances)
		{
			_body.Children.Add(PlanParts.Muted("This sheet holds balances, one for each account. Use them as your starting position: each account is set to its balance on today's date."));
			_body.Children.Add(Parts.SmallButton("Use these as my starting balances", BalancesAsync));
		}
		else if (waiting.Count > 0)
		{
			var post = new Button { Text = ready == 0 ? "Nothing ready to post yet" : ready == 1 ? "Post 1 ready row" : $"Post {ready} ready rows", IsEnabled = ready > 0 };
			post.Clicked += async (_, _) => await PostAsync(new ImportPostRequest());
			_body.Children.Add(post);
		}

		var rows = new VerticalStackLayout();

		foreach (var r in d.Rows)
		{
			if (rows.Children.Count > 0)
				rows.Children.Add(new BoxView { Style = Parts.Style("Rule") });

			rows.Children.Add(Row(r, b.Kind));
		}

		_body.Children.Add(new Border { Style = Parts.Style("Card"), Padding = 0, Content = rows });

		var discard = new Button { Text = "Discard this import", Style = Parts.Style("LightButton"), TextColor = Palette.Expense };
		discard.Clicked += async (_, _) => await DiscardAsync();
		_body.Children.Add(discard);
	}

	private View Row(ImportRowResponse r, ImportKind kind)
	{
		var format = _session.Me?.DateFormat;
		var income = r.Type == TransactionType.Income;
		var amount = kind == ImportKind.Balances
			? r.Balance is { } bal && r.Currency is { } bc ? Amounts.Format(bal, bc) : r.Balance?.ToString("0.00") ?? "—"
			: r.Amount is { } a
				? (income ? "+" : "−") + (r.Currency is { } c ? Amounts.Format(a, c) : Amounts.Hidden ? Amounts.Mask : a.ToString("#,##0.00"))
				: "No amount";

		var sub = new List<string>();
		sub.Add(r.Date is { } date ? Display.Date(date, format) : "No date");
		if (r.AccountName != null) sub.Add(r.AccountName);
		if (r.CounterpartyName != null) sub.Add((income ? "from " : "to ") + r.CounterpartyName);
		if (r.CategoryName != null) sub.Add(r.CategoryName);

		var status = new VerticalStackLayout { Spacing = 2 };

		if (r.Status == ImportRowStatus.Posted)
			status.Children.Add(PlanParts.Muted("Added to your records", Palette.Income));
		else if (r.Status == ImportRowStatus.Skipped)
			status.Children.Add(PlanParts.Muted("Skipped"));
		else
		{
			if (r.Problem != null)
				status.Children.Add(PlanParts.Muted(Amounts.Text(r.Problem), Palette.Warning));

			if (r.DuplicateText != null)
				status.Children.Add(PlanParts.Muted(Amounts.Text(r.DuplicateText), Palette.Warning));
		}

		var grid = new Grid
		{
			Padding = new Thickness(16, 12),
			Opacity = r.Status == ImportRowStatus.Waiting ? 1 : 0.7,
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 12,
			Children =
			{
				new VerticalStackLayout
				{
					Spacing = 2,
					Children =
					{
						new Label { Text = r.Description.Length > 0 ? r.Description : "No description", Style = Parts.Style("RowTitle") },
						new Label { Text = string.Join(" · ", sub), Style = Parts.Style("Muted") },
						status
					}
				},
				new Label
				{
					Text = amount,
					Style = Parts.Style("Amount"),
					TextColor = kind == ImportKind.Balances ? Palette.Muted : income ? Palette.Income : Palette.Expense,
					VerticalOptions = LayoutOptions.Center
				}.Column(1)
			}
		};

		if (r.Status == ImportRowStatus.Posted)
		{
			return r.TransactionId is { } tid
				? grid.OnTap(() => Shell.Current.GoToAsync($"{AppShell.Routes.Transaction}?id={tid}"))
				: grid;
		}

		return grid.OnTap(() => Shell.Current.GoToAsync($"{ImportRoutes.Row}?batch={_id}&row={r.Id}"));
	}

	private async Task PostAsync(ImportPostRequest request)
	{
		try
		{
			var posted = await _api.PostImportAsync(_id, request);
			Feedback.Done(Amounts.Text(posted.Message));
			_sync.Kick();
			await LoadAsync();
		}
		catch (OfflineException)
		{
			_notice.Show("Posting needs a connection. The rows wait here.");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}

	private async Task BalancesAsync()
	{
		if (!await DisplayAlertAsync("Use as starting balances?", "Each account's opening balance is set so that its balance today is the one in this sheet.", "Use them", "Not now"))
			return;

		try
		{
			var d = await _api.ImportBalancesAsync(_id, new ImportBalancesRequest());
			Feedback.Done("Starting balances set.");
			Draw(d);
		}
		catch (OfflineException)
		{
			_notice.Show("This needs a connection.");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}

	private async Task DiscardAsync()
	{
		if (!await DisplayAlertAsync("Discard this import?", "The rows still waiting are thrown away. Entries already added stay in your records.", "Discard", "Keep"))
			return;

		try
		{
			await _api.DiscardImportAsync(_id);
			Feedback.Done("Import discarded");
			await Shell.Current.GoToAsync("..");
		}
		catch (OfflineException)
		{
			_notice.Show("This needs a connection.");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}
}
