using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// One asset or liability: what it is worth now, how that has moved,
/// its valuation history, and a new value, as the website's page.
/// </summary>
public sealed class HoldingPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly SyncService _sync;
	private readonly Changes _changes;
	private readonly Session _session;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private readonly VerticalStackLayout _pending = new() { Spacing = 10, IsVisible = false };
	private readonly Border _revalue;
	private readonly Label _valueLabel = new() { Text = "Value", Style = Parts.Style("FieldLabel") };
	private readonly Entry _value = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00" };
	private readonly DatePicker _on = new() { Format = "dd MMM yyyy" };
	private readonly Entry _notes = new() { Placeholder = "e.g. Agent's estimate" };
	private readonly Label _valueError = Parts.ErrorLabel();
	private readonly Button _save = new() { Text = "Save valuation" };
	private readonly Action _onSent;
	private readonly Action _onChanged;

	private int _id;
	private HoldingDetailResponse? _detail;

	public HoldingPage(ApiClient api, DataStore data, SyncService sync, Changes changes, Session session)
	{
		_api = api;
		_data = data;
		_sync = sync;
		_changes = changes;
		_session = session;

		Title = "Asset or liability";
		Kit.RedrawOnAmounts(this, LoadAsync);
		Kit.AddInfo(this, "What this is worth now, how that has moved since it was first valued, and every value recorded. " +
			"Record a new value whenever it changes; once sold or settled it is kept for history but left out of your net worth.");

		_on.Date = DateTime.Today;
		_save.Clicked += async (_, _) => await RevalueAsync();

		_revalue = HoldingsParts.Panel(HoldingsParts.ChartLine, "Update the value", null, new VerticalStackLayout
		{
			Padding = new Thickness(16, 4, 16, 16),
			Children =
			{
				new VerticalStackLayout
				{
					Children = { _valueLabel, new Border { Style = Parts.Style("Field"), Content = _value }, _valueError }
				},
				Parts.Field("On", _on),
				Parts.Field("Notes", _notes),
				new VerticalStackLayout { Margin = new Thickness(0, 14, 0, 0), Children = { _save } }
			}
		});

		Content = HoldingsParts.Refresher(new VerticalStackLayout
		{
			Padding = new Thickness(16, 16, 16, 32),
			Spacing = 14,
			Children = { _notice, _pending, _body }
		}, ReloadAsync);

		_onSent = HoldingsParts.OnMain(LoadAsync);
		_onChanged = HoldingsParts.OnMain(() => _changes.ShowWaitingAsync(_pending, Group));
	}

	private string Group => $"holding:{_id}";

	private string CacheKey => $"holding-{_id}";

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("id", out var id))
			_id = int.Parse(id.ToString()!);
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		_sync.Sent += _onSent;
		_sync.Changed += _onChanged;

		await _changes.ShowWaitingAsync(_pending, Group);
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
		var loaded = await _data.LoadAsync(CacheKey, () => _api.GetAsync<HoldingDetailResponse>($"holdings/{_id}"));
		var detail = loaded.Value;

		// Without a connection and no copy of this one, the list's copy gives its latest value.
		if (detail == null && (await _data.CachedAsync<List<HoldingResponse>>(HoldingsPage.Group))?.FirstOrDefault(h => h.Id == _id) is { } h)
			detail = new HoldingDetailResponse(h, [], null, null, null);

		_notice.Show(loaded.Problem);

		if (detail != null)
			Draw(detail);
	}

	private void Draw(HoldingDetailResponse detail)
	{
		var h = detail.Holding;
		var format = _session.Me?.DateFormat;
		var firstDraw = _detail?.Holding.Id != h.Id;

		_detail = detail;
		Title = h.Name;
		_body.Children.Clear();

		// Heading: name, kind, category, when acquired.
		var tags = new HorizontalStackLayout { Spacing = 8 };
		tags.Children.Add(Parts.Pill(h.Kind.ToString(), h.Kind.Ink(), h.Kind == HoldingKind.Asset ? ("#E3F4EC", "#15302A") : ("#FDE8E8", "#3A1F1F")));

		if (h.IsClosed)
			tags.Children.Add(Parts.Pill("Sold or settled", Palette.Muted, ("#F1F5F9", "#1E2427")));

		tags.Children.Add(Parts.CurrencyTag(h.Currency));

		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
			ColumnSpacing = 14,
			Children =
			{
				Parts.IconTile(h.Kind.Icon(), h.Kind.Ink(), 56, 12),
				new VerticalStackLayout
				{
					Spacing = 4,
					VerticalOptions = LayoutOptions.Center,
					Children =
					{
						// The name is the top bar's title; what kind of thing it is comes first here.
						new Label
						{
							Text = h.Category.Text() + (h.AcquiredOn is { } acquired ? $" · acquired {Display.Date(acquired, format)}" : ""),
							Style = Parts.Style("RowTitle")
						},
						tags
					}
				}.Column(1)
			}
		});

		// What it is worth, and how that has moved.
		_body.Children.Add(HoldingsParts.Hero("Current value", Amounts.Format(h.LatestValue ?? 0, h.Currency),
			h.ValuedOn is { } on ? $"as of {Display.Date(on, format)}" : null));

		if (detail.ChangeSinceFirst is { } change && detail.FirstValuedOn is { } first)
		{
			_body.Children.Add(HoldingsParts.Stat(
				$"Change since {Display.Date(first, format)}",
				Amounts.Signed(change, h.Currency),
				detail.ChangePercent is { } percent ? percent.ToString("+0.0;-0.0", System.Globalization.CultureInfo.InvariantCulture) + "%" : null,
				change < 0 ? Palette.Expense : null));
		}

		// What it cost, and what it has gained or lost.
		if (h.Cost is { Cost: { } cost } c)
		{
			var note = c.AmountPutIn is { } putIn && c.FromProjects != 0
				? $"{Amounts.Format(putIn, h.Currency)} put in, plus {Amounts.Format(c.FromProjects, h.Currency)} spent on projects"
				: c.FromProjects != 0 ? "Spent on the projects that build it" : "The amount you put in";

			_body.Children.Add(HoldingsParts.Pair(
				HoldingsParts.Stat("Cost put in", Amounts.Format(cost, h.Currency), note),
				c.Gain is { } gain
					? HoldingsParts.Stat("Gain or loss", HoldingsParts.Gain(gain, c.GainPercent, h.Currency), $"At the latest value, in {h.Currency}", gain < 0 ? Palette.Expense : Palette.Income)
					: HoldingsParts.Stat("Gain or loss", "—", "Record a value to see it")));

			if (c.Unconverted > 0)
			{
				_body.Children.Add(HoldingsParts.Alert(
					$"{c.Unconverted} project {(c.Unconverted == 1 ? "entry has" : "entries have")} no exchange rate to {h.Currency} and {(c.Unconverted == 1 ? "is" : "are")} left out of the cost.",
					action: () => Shell.Current.GoToAsync(HoldingsRoutes.ExchangeRates), actionText: "Record a rate"));
			}
		}

		if (detail.Projects is { Count: > 0 } projects)
		{
			var rows = new VerticalStackLayout();
			HoldingsParts.AddRows(rows, projects.Select(p => ProjectsRoutes.Row(p, () => Shell.Current.GoToAsync($"{ProjectsRoutes.Project}?id={p.Id}"))));
			_body.Children.Add(HoldingsParts.Panel(ProjectsRoutes.Hammer, "Projects that build it", "Part of the cost", rows));
		}

		// What can be done with it.
		var edit = new Button { Text = "Edit", Style = Parts.Style("LightButton") };
		edit.Clicked += async (_, _) => await Shell.Current.GoToAsync($"{HoldingsRoutes.HoldingForm}?id={h.Id}");

		var close = new Button { Text = h.IsClosed ? "Reopen" : "Sold or settled", Style = Parts.Style("LightButton") };
		close.Clicked += async (_, _) => await CloseAsync(h);

		var delete = new Button { Text = "Delete", Style = Parts.Style("LightButton"), TextColor = Palette.Expense };
		delete.Clicked += async (_, _) => await DeleteAsync(h);

		_body.Children.Add(new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star), new(GridLength.Star) },
			ColumnSpacing = 8,
			Children = { edit, close.Column(1), delete.Column(2) }
		});

		if (h.IsClosed)
			_body.Children.Add(new Label { Text = "Kept for history but left out of your net worth.", Style = Parts.Style("Secondary") });

		// A new value.
		_valueLabel.Text = $"Value ({h.Currency})";

		if (firstDraw)
			_value.Text = h.LatestValue is { } latest ? Parts.AmountText(latest) : null;

		_body.Children.Add(_revalue);

		// The history, newest first.
		if (detail.Valuations.Count > 0)
		{
			var rows = new VerticalStackLayout();
			var removable = detail.Valuations.Count > 1;

			HoldingsParts.AddRows(rows, detail.Valuations.Select(v =>
			{
				var end = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
				end.Children.Add(new Label { Text = Amounts.Format(v.Value, h.Currency), Style = Parts.Style("Amount"), VerticalOptions = LayoutOptions.Center });

				if (removable)
				{
					var remove = new Button
					{
						Text = Icons.Close,
						FontFamily = "FA",
						FontSize = 12,
						Style = Parts.Style("LinkButton"),
						Padding = 0,
						WidthRequest = 48,
						MinimumHeightRequest = 48,
						TextColor = Palette.Muted
					};
					SemanticProperties.SetDescription(remove, $"Remove the valuation of {Display.Date(v.Date, format)}");
					remove.Clicked += async (_, _) => await RemoveAsync(h, v);
					end.Children.Add(remove);
				}

				var main = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
				main.Children.Add(new Label { Text = Display.Date(v.Date, format), Style = Parts.Style("RowTitle") });

				if (v.Notes != null)
					main.Children.Add(new Label { Text = v.Notes, Style = Parts.Style("Muted") });

				return (View)new Grid
				{
					Padding = new Thickness(16, 10, 8, 10),
					ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
					ColumnSpacing = 8,
					Children = { main, end.Column(1) }
				};
			}));

			_body.Children.Add(HoldingsParts.Panel(Icons.Clock, "Valuation history", null, rows));
		}

		if (!string.IsNullOrWhiteSpace(h.Notes))
			_body.Children.Add(new Label { Text = h.Notes, Style = Parts.Style("Secondary") });
	}

	private async Task RevalueAsync()
	{
		if (_detail == null)
			return;

		var h = _detail.Holding;

		if (!Parts.TryAmount(_value.Text, out var value) || value < 0)
		{
			_valueError.Show("Enter a value of zero or more.");
			return;
		}

		_valueError.Show(null);
		_save.IsEnabled = false;
		_notice.Hide();

		var request = new ValuationRequest
		{
			Date = DateOnly.FromDateTime(_on.Date ?? DateTime.Today),
			Value = value,
			Notes = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim()
		};

		try
		{
			var result = await _changes.SendAsync<HoldingDetailResponse>(HttpMethod.Post, $"holdings/{h.Id}/valuations", request,
				$"New value for {h.Name}: {Amounts.Format(value, h.Currency)}", Group);

			PlanParts.Saved(result.Queued, "Value saved");
			_notes.Text = null;

			if (result.Queued)
			{
				await _changes.ShowWaitingAsync(_pending, Group);
			}
			else if (result.Value != null)
			{
				Draw(result.Value);
				_value.Text = Parts.AmountText(result.Value.Holding.LatestValue ?? value);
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

	private async Task RemoveAsync(HoldingResponse h, ValuationResponse v)
	{
		if (!await DisplayAlertAsync("Remove this valuation?",
				$"{Amounts.Format(v.Value, h.Currency)} on {Display.Date(v.Date, _session.Me?.DateFormat)}.", "Remove", "Cancel"))
		{
			return;
		}

		await SendAsync(HttpMethod.Delete, $"holdings/{h.Id}/valuations/{v.Id}", $"Removing a valuation of {h.Name}", Group);
	}

	private Task CloseAsync(HoldingResponse h) =>
		SendAsync(HttpMethod.Post, $"holdings/{h.Id}/close?closed={(!h.IsClosed).ToString().ToLowerInvariant()}",
			h.IsClosed ? $"Reopening {h.Name}" : $"{h.Name} sold or settled", Group);

	private async Task SendAsync(HttpMethod method, string path, string summary, string group)
	{
		_notice.Hide();

		try
		{
			var result = await _changes.SendAsync<HoldingDetailResponse>(method, path, null, summary, group);

			if (result.Queued)
				await _changes.ShowWaitingAsync(_pending, Group);
			else if (result.Value != null)
				Draw(result.Value);
		}
		catch (ApiException ex)
		{
			await DisplayAlertAsync("Not changed", ex.Message, "OK");
		}
	}

	private async Task DeleteAsync(HoldingResponse h)
	{
		if (!await DisplayAlertAsync($"Delete {h.Name}?", "It goes with its valuation history.", "Delete", "Cancel"))
			return;

		try
		{
			await _changes.SendAsync(HttpMethod.Delete, $"holdings/{h.Id}", null, $"Deleting {h.Name}", HoldingsPage.Group);
			await Shell.Current.GoToAsync("..");
		}
		catch (ApiException ex)
		{
			await DisplayAlertAsync("Not deleted", ex.Message, "OK");
		}
	}
}
