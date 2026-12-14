using Microsoft.Maui.Controls.Shapes;
using MyFinances.Contracts;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;
using MyFinances.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Putting money towards a goal or taking it back out, as the form on
/// the website's goal page. When the goal has an account of its own,
/// picking another account records a transfer between the two. When it
/// has none, picking the account the money comes from gives the goal a
/// savings account and moves the money there (the website does that).
/// </summary>
public sealed class GoalContributionPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;
	private readonly Changes _changes;

	private readonly Notice _notice = new();
	private readonly Button _add = new() { Text = "Add", FontSize = 14, CornerRadius = 6, Padding = new Thickness(4, 8) };
	private readonly Button _withdraw = new() { Text = "Withdraw", FontSize = 14, CornerRadius = 6, Padding = new Thickness(4, 8) };
	private readonly Entry _amount = new() { Keyboard = Keyboard.Numeric, Placeholder = "0.00", FontSize = 20, FontFamily = "MontserratBold" };
	private readonly Label _amountLabel = new() { Text = "Amount", Style = Parts.Style("FieldLabel") };
	private readonly DatePicker _date = new() { Format = "dd MMM yyyy" };
	private readonly Picker _move = new() { Title = "Move the money" };
	private readonly VerticalStackLayout _moveField = new() { IsVisible = false };
	private readonly Label _noAccount = new() { IsVisible = false, Margin = new Thickness(0, 12, 0, 0) };
	private readonly Entry _notes = new() { Placeholder = "Optional", MaxLength = 500 };
	private readonly Label _amountError = Parts.ErrorLabel();
	private readonly Button _save = new() { Text = "Save" };

	private GoalResponse? _goal;
	private List<AccountResponse> _choices = [];
	private bool _withdrawing;
	private bool _started;
	private int _id;

	public GoalContributionPage(ApiClient api, DataStore data, Changes changes)
	{
		_api = api;
		_data = data;
		_changes = changes;

		Title = "Add or withdraw";

		_add.FontFamily = _withdraw.FontFamily = "MontserratSemiBold";
		_add.Clicked += (_, _) => SetWithdraw(false);
		_withdraw.Clicked += (_, _) => SetWithdraw(true);

		_date.Date = DateTime.Today;
		_noAccount.Style = Parts.Style("Secondary");
		_noAccount.Text = "This goal has no account of its own, so contributions earmark money you already have; no money moves.";


		_save.Clicked += async (_, _) => await SaveAsync();

		var cancel = new Button { Text = "Cancel", Style = Parts.Style("LightButton") };
		cancel.Clicked += async (_, _) => await Shell.Current.GoToAsync("..");

		var switcher = new Border
		{
			StrokeShape = new RoundRectangle { CornerRadius = 8 },
			StrokeThickness = 1,
			Content = new Grid
			{
				Padding = 4,
				ColumnSpacing = 6,
				ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
				Children = { _add, _withdraw.Column(1) }
			}
		}.Themed(("#E7E3DB", "#2C3337"), ("#F8FAFC", "#161A1D"));

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Spacing = 12,
				Children =
				{
					_notice,
					switcher,
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Children =
							{
								_amountLabel,
								new Border { Style = Parts.Style("Field"), Content = _amount },
								_amountError,
								Parts.Field("Date", _date),
								_moveField,
								_noAccount,
								Parts.Field("Notes", _notes)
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

		SetWithdraw(false);
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("id", out var id))
			_id = int.Parse(id.ToString()!);

		if (query.TryGetValue("withdraw", out var w) && bool.TryParse(w.ToString(), out var withdraw))
			SetWithdraw(withdraw);

		query.Clear();
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		if (_started)
			return;

		_started = true;

		var loaded = await _data.LoadAsync(GoalParts.CacheKey(_id), () => _api.GetAsync<GoalDetailResponse>($"goals/{_id}"));
		_goal = loaded.Value?.Goal
			?? (await GoalParts.CachedAsync(_data, _id));

		if (_goal == null)
		{
			_notice.Show(loaded.Problem ?? "This goal could not be loaded.", Icons.Warning);
			_save.IsEnabled = false;
			return;
		}

		Title = _goal.Name;
		_amountLabel.Text = $"Amount ({_goal.Currency})";

		var accounts = (await _data.LoadAsync("accounts", () => _api.GetAsync<List<AccountResponse>>("accounts"))).Value ?? [];
		_choices = GoalParts.MoveChoices(_goal, accounts);

		_move.Items.Clear();

		if (_goal.AccountId == null)
		{
			_move.Items.Add("No account: just set aside money I already have");

			foreach (var a in _choices)
				_move.Items.Add(a.Name);

			var already = _goal.Saved > 0 ? $"; the {Amounts.Format(_goal.Saved, _goal.Currency)} set aside before stays as it is" : "";
			_moveField.Children.Add(Parts.Field("Take the money from", _move,
				$"Picking an account moves this amount out of it into a savings account for this goal{already}. That account goes down, your net worth stays the same and nothing counts as spending."));
		}
		else
		{
			_move.Items.Add($"Already in {_goal.AccountName} — just earmark it");

			foreach (var a in _choices)
				_move.Items.Add($"Between {a.Name} and {_goal.AccountName}");

			_moveField.Children.Add(Parts.Field("Move the money", _move,
				"Picking an account records a transfer, so balances follow and nothing counts as income."));
		}

		_move.SelectedIndex = 0;
		ShowMove();
	}

	/// <summary>
	/// A goal with no account can only have money moved in: what it holds
	/// never left the person's accounts, so a withdrawal just releases it.
	/// </summary>
	private void ShowMove()
	{
		if (_goal == null)
			return;

		var noAccount = _goal.AccountId == null;
		_moveField.IsVisible = _choices.Count > 0 && !(noAccount && _withdrawing);
		_noAccount.IsVisible = noAccount && !_moveField.IsVisible;
		_noAccount.Text = _withdrawing
			? "This goal's money is still in your accounts, so withdrawing just releases it; no money moves."
			: "This goal has no account of its own, so contributions earmark money you already have; no money moves. Add an account in " + _goal.Currency + " to move money into it.";
	}

	private void SetWithdraw(bool withdraw)
	{
		_withdrawing = withdraw;

		Paint(_add, !withdraw, Palette.Income);
		Paint(_withdraw, withdraw, Palette.Expense);
		ShowMove();
	}

	private static void Paint(Button button, bool on, Color color)
	{
		button.BackgroundColor = on ? color : Colors.Transparent;
		button.TextColor = on ? Colors.White : Palette.Muted;
	}

	private async Task SaveAsync()
	{
		if (_goal is not { } goal)
			return;

		_amountError.Show(!Parts.TryAmount(_amount.Text, out var amount) || amount < 0.01m || amount > 9_999_999_999_999m
			? "Enter an amount above zero."
			: null);

		if (_amountError.IsVisible)
			return;

		var request = new ContributionRequest
		{
			Date = DateOnly.FromDateTime(_date.Date ?? DateTime.Today),
			Amount = amount,
			Withdraw = _withdrawing,
			OtherAccountId = _moveField.IsVisible && _move.SelectedIndex > 0 ? _choices[_move.SelectedIndex - 1].Id : null,
			Notes = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim()
		};

		var summary = _withdrawing
			? $"{Amounts.Format(amount, goal.Currency)} taken from {goal.Name}"
			: $"{Amounts.Format(amount, goal.Currency)} put towards {goal.Name}";

		_save.IsEnabled = false;
		_notice.Hide();

		try
		{
			var result = await _changes.SendAsync<GoalDetailResponse>(HttpMethod.Post, $"goals/{goal.Id}/contributions", request,
				summary, GoalParts.GoalGroup(goal.Id));

			PlanParts.Saved(result.Queued, _withdrawing ? "Withdrawal saved" : "Contribution saved");

			if (result.Value?.Message is { } message && message.EndsWith("Goal reached!", StringComparison.Ordinal))
				await DisplayAlertAsync("Goal reached!", message, "OK");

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
