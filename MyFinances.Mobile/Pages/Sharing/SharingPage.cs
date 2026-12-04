using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

public static class SharingRoutes
{
	public const string Sharing = "sharing";
	public const string Shared = "shared-household";
	public const string Insights = "insights";

	public const string SharingKey = "sharing";
	public const string InsightsKey = "insights";

	public static string SharedKey(int id) => $"shared-{id}";

	public static string SharedRoute(int id) => $"{Shared}?id={id}";

	/// <summary>A card with a title and rows, as the other pages draw them.</summary>
	public static Border Card(string title, IEnumerable<View> rows, string? note = null)
	{
		var stack = new VerticalStackLayout { Spacing = 8, Children = { new Label { Text = title, Style = Parts.Style("PanelTitle") } } };

		if (note != null)
			stack.Children.Add(PlanParts.Muted(note));

		foreach (var row in rows)
			stack.Children.Add(row);

		return new Border { Style = Parts.Style("Card"), Content = stack };
	}

	/// <summary>A row: title and a line under it, with an optional figure on the right.</summary>
	public static Grid Row(string title, string? detail, string? end = null, Color? endColor = null)
	{
		var text = new VerticalStackLayout { Spacing = 2, Children = { new Label { Text = title, Style = Parts.Style("RowTitle") } } };

		if (!string.IsNullOrEmpty(detail))
			text.Children.Add(PlanParts.Muted(detail));

		var grid = new Grid
		{
			ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
			ColumnSpacing = 8,
			Children = { text }
		};

		if (end != null)
		{
			var label = new Label { Text = end, FontFamily = "MontserratBold", FontSize = 14, VerticalOptions = LayoutOptions.Center };

			if (endColor != null)
				label.TextColor = endColor;

			grid.Children.Add(label.Column(1));
		}

		return grid;
	}

	/// <summary>A bulleted line, for what is and is not shared.</summary>
	public static Label Bullet(string text) => PlanParts.Detail("• " + text);
}

/// <summary>
/// Settings › Sharing, as the website's: invite a partner by email, stop
/// a share, choose what is shared (line by line, goal by goal, habit
/// limits), and the households shared with me. Every change here needs a
/// connection: an invite or a stop is never left waiting in the outbox.
/// </summary>
public sealed class SharingPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly DataStore _data;

	private readonly Notice _notice = new();
	private readonly VerticalStackLayout _busy = PlanParts.Placeholder();
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private SharingResponse? _sharing;

	public SharingPage(ApiClient api, DataStore data)
	{
		_api = api;
		_data = data;

		Title = "Sharing";
		Kit.AddInfo(this, "Let a partner see your household plan with their own MyFinances account: the lines and goals you choose, read-only. " +
			"Nothing is shared until you share it, and either of you can stop at any time.");

		Content = PlanParts.Refresher(new VerticalStackLayout
		{
			Padding = new Thickness(16, 16, 16, 32),
			Spacing = 14,
			Children = { _notice, _busy, _body }
		}, LoadAsync);
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		var loaded = await _data.LoadAsync(SharingRoutes.SharingKey, () => _api.GetAsync<SharingResponse>("sharing"));

		_busy.IsVisible = false;
		_notice.Show(loaded.Problem);

		if (loaded.Value is { } sharing)
			Draw(sharing);
	}

	private void Draw(SharingResponse s)
	{
		_sharing = s;
		_body.Children.Clear();

		_body.Children.Add(PlanParts.Detail(s.Statement));

		// People I share with.
		var open = s.Shares.Where(x => x.Status == ShareStatus.Active || (x.Status == ShareStatus.Invited && !x.InviteExpired)).ToList();
		var people = open.Select(x => (View)SharingRoutes.Row(
			x.PartnerName ?? x.InviteEmail,
			x.Status == ShareStatus.Active
				? $"Sharing since {(x.AcceptedAt ?? x.CreatedAt).ToLocalTime():d MMM yyyy}"
				: $"Invited · the link works until {x.InviteExpiresAt?.ToLocalTime():d MMM yyyy}")
			.OnTap(() => StopAsync(x))).ToList();

		if (people.Count == 0)
			people.Add(PlanParts.Muted("No one yet."));

		var invite = new Button { Text = "Invite someone", Style = Parts.Style("PrimaryButton") };
		invite.Clicked += async (_, _) => await InviteAsync();
		people.Add(invite);

		_body.Children.Add(SharingRoutes.Card("People you share with", people));

		// What is shared, item by item.
		var items = new List<View>();

		if (s.Lines.Count == 0)
			items.Add(PlanParts.Muted("No plan yet. Make a plan to share its lines."));

		foreach (var l in s.Lines)
		{
			var state = l.Visibility != ShareVisibility.Shared ? "Private" : l.PrivateAllowance ? "Shared as one total" : "Shared";
			items.Add(SharingRoutes.Row(l.Name, state).OnTap(() => LineAsync(l)));
		}

		foreach (var g in s.Goals)
			items.Add(SharingRoutes.Row(g.Name, g.Visibility == ShareVisibility.Shared ? "Goal · shared, with its progress" : "Goal · private")
				.OnTap(() => SetAsync($"sharing/goals/{g.GoalId}", new ShareSwitchRequest { Shared = g.Visibility != ShareVisibility.Shared })));

		items.Add(SharingRoutes.Row("Habit limits", s.ShareHabitLimits ? "Shared: limits, who set them, and this month against them" : "Private")
			.OnTap(() => SetAsync("sharing/habits", new ShareSwitchRequest { Shared = !s.ShareHabitLimits })));

		_body.Children.Add(SharingRoutes.Card("What is shared", items, "Tap a line or goal to share it or keep it private. A personal allowance can be shared as one total, never what it went on."));

		_body.Children.Add(SharingRoutes.Card("What they see", s.Shared.Select(x => (View)SharingRoutes.Bullet(x))));
		_body.Children.Add(SharingRoutes.Card("Never shared", s.NeverShared.Select(x => (View)SharingRoutes.Bullet(x)),
			"They see the same figures you do. MyFinances does not support tracking another adult in secret."));

		// Shared with me.
		var mine = s.SharedWithMe
			.Select(x => (View)SharingRoutes.Row($"{x.OwnerName}'s household", $"Since {x.SharedSince.ToLocalTime():d MMM yyyy}")
				.OnTap(() => Shell.Current.GoToAsync(SharingRoutes.SharedRoute(x.ShareId))))
			.ToList();

		if (mine.Count == 0)
			mine.Add(PlanParts.Muted("No one shares a household with you."));

		var accept = new Button { Text = "I have an invite link", Style = Parts.Style("LightButton") };
		accept.Clicked += async (_, _) => await AcceptAsync();
		mine.Add(accept);

		_body.Children.Add(SharingRoutes.Card("Shared with you", mine));
	}

	private async Task InviteAsync()
	{
		var email = await DisplayPromptAsync("Invite someone", "Their email. They sign in with their own account, or make one with this address, then accept.",
			"Next", "Cancel", "name@example.com", Sharing.MaxEmail, Keyboard.Email);

		if (string.IsNullOrWhiteSpace(email))
			return;

		// Who they are in the household, so their own totals read "you".
		int? memberId = null;
		var members = (await _data.LoadAsync("members", () => _api.GetAsync<List<MemberResponse>>("members"))).Value?
			.Where(m => m.IsActive && !m.IsAccountHolder).ToList() ?? [];

		if (members.Count > 0)
		{
			const string none = "Not recorded";
			var picked = await DisplayActionSheetAsync("In your household as", "Cancel", null, [.. members.Select(m => m.Name), none]);

			if (picked == null || picked == "Cancel")
				return;

			memberId = members.FirstOrDefault(m => m.Name == picked)?.Id;
		}

		try
		{
			var invite = await _api.SendAsync<ShareInviteResponse>(HttpMethod.Post, "sharing/invite", new ShareInviteRequest { Email = email.Trim(), MemberId = memberId });
			await LoadAsync();

			if (invite.EmailSent)
			{
				Feedback.Done($"Invite sent to {invite.Share.InviteEmail}");
				return;
			}

			// No email from the server: the link is handed over once, to send by message.
			if (await DisplayAlertAsync("Send the invite link", $"No email went out, so send this link yourself. It works once, for {Sharing.InviteDays} days, for {invite.Share.InviteEmail} only. It is shown this once.",
				"Share the link", "Close"))
			{
				await Share.Default.RequestAsync(new ShareTextRequest { Title = "MyFinances invite", Text = invite.Link });
			}
		}
		catch (OfflineException)
		{
			_notice.Show("Inviting someone needs a connection.");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}

	private async Task StopAsync(ShareResponse share)
	{
		var who = share.PartnerName ?? share.InviteEmail;
		var active = share.Status == ShareStatus.Active;

		if (!await DisplayAlertAsync(active ? $"Stop sharing with {who}?" : $"Cancel the invite to {who}?",
			active ? "They will see nothing of yours from now on." : "The link stops working.", active ? "Stop sharing" : "Cancel invite", "Keep"))
			return;

		await SendAsync(HttpMethod.Post, $"sharing/{share.Id}/revoke", null, active ? "Sharing stopped" : "Invite cancelled");
	}

	private async Task LineAsync(ShareableLine line)
	{
		const string share = "Share", total = "Share as one total", keep = "Keep private";
		var choices = line.CanBePrivateAllowance ? new[] { share, total, keep } : new[] { share, keep };
		var picked = await DisplayActionSheetAsync(line.Name, "Cancel", null, choices);

		if (picked is share or total or keep)
			await SetAsync($"sharing/lines/{line.LineId}", new ShareLineRequest { Shared = picked != keep, PrivateAllowance = picked == total });
	}

	private Task SetAsync(string path, object body) => SendAsync(HttpMethod.Put, path, body, "Saved");

	private async Task AcceptAsync()
	{
		var link = await DisplayPromptAsync("Accept an invite", "Paste the invite link you were sent.", "Accept", "Cancel", "https://…");

		if (string.IsNullOrWhiteSpace(link))
			return;

		try
		{
			var share = await _api.SendAsync<SharedWithMe>(HttpMethod.Post, "sharing/accept", new ShareAcceptRequest { Token = link.Trim() });
			Feedback.Done($"You can now see what {share.OwnerName} shares");
			await Shell.Current.GoToAsync(SharingRoutes.SharedRoute(share.ShareId));
		}
		catch (OfflineException)
		{
			_notice.Show("Accepting an invite needs a connection.");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}

	private async Task SendAsync(HttpMethod method, string path, object? body, string done)
	{
		try
		{
			await _api.SendAsync(method, path, body);
			Feedback.Done(done);
			await LoadAsync();
		}
		catch (OfflineException)
		{
			_notice.Show("Changing what is shared needs a connection.");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
	}
}
