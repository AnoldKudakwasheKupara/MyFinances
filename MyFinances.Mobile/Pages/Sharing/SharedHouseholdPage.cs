using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// A household someone shares with me, read-only: their running cycle's
/// shared lines, the limits, spending per member on those lines and the
/// shared goals. Without an id it opens the first one shared with me.
/// Leaving needs a connection.
/// </summary>
public sealed class SharedHouseholdPage : ContentPage, IQueryAttributable
{
	private readonly ApiClient _api;
	private readonly DataStore _data;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private int _id;
	private SharedHouseholdResponse? _shown;

	public SharedHouseholdPage(ApiClient api, DataStore data)
	{
		_api = api;
		_data = data;

		Title = "Shared household";
		ToolbarItems.Add(new ToolbarItem { Text = "Leave", Order = ToolbarItemOrder.Secondary }.Let(t => t.Clicked += async (_, _) => await LeaveAsync()));
		Kit.RedrawOnAmounts(this, LoadAsync);

		Content = PlanParts.Refresher(new VerticalStackLayout
		{
			Padding = new Thickness(16, 16, 16, 32),
			Spacing = 14,
			Children = { _notice, _busy, _body }
		}, LoadAsync);
	}

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("id", out var id) && int.TryParse(id?.ToString(), out var parsed))
			_id = parsed;
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		if (_id == 0)
		{
			var mine = await _data.LoadAsync("shared", () => _api.GetAsync<List<SharedWithMe>>("shared"));

			if (mine.Value is not { Count: > 0 } list)
			{
				_busy.IsVisible = false;
				_notice.Show(mine.Problem);
				_body.Children.Clear();
				_body.Children.Add(PlanParts.Empty(Icons.HouseUser, "No one shares a household with you",
					"When someone invites you, open their link, or paste it under Settings › Sharing."));
				return;
			}

			_id = list[0].ShareId;
		}

		var loaded = await _data.LoadAsync(SharingRoutes.SharedKey(_id), () => _api.GetAsync<SharedHouseholdResponse>($"shared/{_id}"));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value is { } shared)
			Draw(shared);
	}

	private void Draw(SharedHouseholdResponse h)
	{
		_shown = h;
		_body.Children.Clear();
		Title = $"{h.OwnerName}'s household";
		string M(decimal v) => PlanParts.Format(v, h.Currency);

		_body.Children.Add(PlanParts.Detail(h.Statement));

		if (!h.HasPlan)
		{
			_body.Children.Add(PlanParts.Empty(Icons.HouseUser, "No plan this cycle", $"{h.OwnerName} has no monthly plan running at the moment."));
		}
		else if (h.Lines.Count == 0)
		{
			_body.Children.Add(PlanParts.Empty(Icons.EyeSlash, "No line is shared yet", $"{h.OwnerName} chooses which lines to share."));
		}
		else
		{
			_body.Children.Add(PlanParts.Hero("Left on the shared lines", M(h.Left),
				$"{PlanParts.Window(h.CycleStart, h.CycleEnd)} · {(h.DaysLeft == 1 ? "last day" : $"{h.DaysLeft} days left")}"));
			_body.Children.Add(PlanParts.Pair(PlanParts.Stat("Planned", M(h.Planned), null), PlanParts.Stat("Spent", M(h.Spent), null)));

			_body.Children.Add(SharingRoutes.Card("Shared lines", h.Lines.Select(l => (View)SharingRoutes.Row(
				l.MemberName == null || l.Name.Contains(l.MemberName) ? l.Name : $"{l.Name} · {l.MemberName}",
				l.PrivateAllowance
					? $"{l.StatusText} · {M(l.Spent)} of {M(l.Planned)} · one total"
					: $"{l.StatusText} · {M(l.Spent)} of {M(l.Planned)}" + (l.ByCategory.Count > 0 ? " · " + string.Join(", ", l.ByCategory.Take(3).Select(c => $"{c.Name} {M(c.Amount)}")) : ""),
				M(l.Left),
				l.Status switch { PlanLineStatus.Over => Palette.Expense, PlanLineStatus.Stretch => Palette.Warning, _ => null }))));
		}

		if (h.Limits.Count > 0)
			_body.Children.Add(SharingRoutes.Card("Limits", h.Limits.Select(l => (View)SharingRoutes.Row(
				l.MemberName == null ? l.Name : $"{l.Name} · {l.MemberName}",
				$"{l.Sentence} Set by {l.SetBy} on {l.SetOn.ToLocalTime():d MMM yyyy}.",
				$"{PlanParts.Format(l.Spent, l.Currency)} of {PlanParts.Format(l.Limit, l.Currency)}",
				l.Spent > l.Limit ? Palette.Expense : null))));

		if (h.Members.Count > 0)
			_body.Children.Add(SharingRoutes.Card("By person, on the shared lines", h.Members.Select(m => (View)SharingRoutes.Row(
				m.IsYou ? $"{m.Name} (you)" : m.Name,
				string.Join(", ", m.ByLine.Select(b => $"{b.Name} {M(b.Amount)}")),
				M(m.Spent)))));

		if (h.Goals.Count > 0)
			_body.Children.Add(SharingRoutes.Card("Shared goals", h.Goals.Select(g => (View)new VerticalStackLayout
			{
				Spacing = 6,
				Children =
				{
					SharingRoutes.Row(g.Name,
						$"{PlanParts.Format(g.Saved, g.Currency)} of {PlanParts.Format(g.Target, g.Currency)}" + (g.DueDate is { } due ? $" · by {due:d MMM yyyy}" : ""),
						$"{g.Percent:0}%"),
					PlanParts.Meter(g.Percent, Palette.Income, 6)
				}
			})));

		_body.Children.Add(SharingRoutes.Card("What you can see", h.Shared.Select(x => (View)SharingRoutes.Bullet(x)),
			$"{h.OwnerName} can see that you have this view. Their accounts, entries, notes and income are never shared."));
	}

	private async Task LeaveAsync()
	{
		if (_shown == null)
			return;

		if (!await DisplayAlertAsync($"Stop seeing {_shown.OwnerName}'s household?", "You would need a new invite to see it again.", "Leave", "Stay"))
			return;

		try
		{
			await _api.SendAsync(HttpMethod.Post, $"shared/{_shown.ShareId}/leave");
			Feedback.Done($"You no longer see {_shown.OwnerName}'s household");
			await Shell.Current.GoToAsync("..");
		}
		catch (OfflineException)
		{
			_notice.Show("Leaving needs a connection.");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}
}
