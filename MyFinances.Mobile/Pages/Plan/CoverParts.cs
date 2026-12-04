using MyFinances.Contracts;
using MyFinances.Entities;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// "Cover the extra from:", the same on quick add, the transaction page,
/// the month view and a goal's page: the choices the server offers, the
/// covers already made, and putting money back. The server works out
/// every figure; changes go through the plan's outbox group.
/// </summary>
public static class CoverParts
{
	public const string LeaveOver = "Leave it over";

	/// <summary>
	/// Asks where the extra came from, as an action sheet of the choices
	/// the offer has, and records it. True when something was recorded.
	/// </summary>
	public static async Task<bool> ChooseAsync(Page page, CoverOffer offer, Changes changes, Notice? notice = null)
	{
		if (offer.Extra <= 0)
			return false;

		string M(decimal v) => Amounts.Format(v, offer.Currency);

		var choices = new List<(string Label, CoverRequest Request, string? Confirm)>();

		foreach (var l in offer.Lines)
		{
			choices.Add(($"{l.Name} ({M(l.Room)} left)", new CoverRequest
			{
				TransactionId = offer.TransactionId, Choice = CoverChoice.Line, LineId = l.LineId, Amount = Math.Min(offer.Extra, l.Room)
			}, null));
		}

		if (offer.Emergency is { } fund)
			choices.Add(($"Emergency fund ({M(fund.Balance)})", Goal(fund, CoverChoice.EmergencyFund), Confirm(fund, true)));

		foreach (var g in offer.Goals)
			choices.Add(($"{g.Name} ({M(g.Balance)})", Goal(g, CoverChoice.Goal), Confirm(g, false)));

		if (offer.CanBorrow)
		{
			choices.Add((Covers.Text(CoverChoice.NextCycle), new CoverRequest
			{
				TransactionId = offer.TransactionId, Choice = CoverChoice.NextCycle, Amount = offer.Extra
			}, $"Next cycle's {offer.Line} will plan {M(offer.Extra)} less."));
		}

		choices.Add((LeaveOver, new CoverRequest { TransactionId = offer.TransactionId, Choice = CoverChoice.LeaveOver }, null));

		var picked = await page.DisplayActionSheetAsync(offer.Text, "Cancel", null, choices.Select(c => c.Label).ToArray());
		var choice = choices.FirstOrDefault(c => c.Label == picked);

		if (choice.Label == null)
			return false;

		if (choice.Request.Choice == CoverChoice.LeaveOver)
		{
			Feedback.Done($"Left over. {offer.Line} shows the extra as over.");
			return false;
		}

		if (choice.Confirm != null && !await page.DisplayAlertAsync(choice.Label, choice.Confirm, "Cover it", "Not now"))
			return false;

		try
		{
			var result = await changes.SendAsync<CoverDone>(HttpMethod.Post, "plans/cover", choice.Request,
				$"Cover {M(choice.Request.Amount ?? offer.Extra)} on {offer.Line}", MonthPlanParts.Group);

			PlanParts.Saved(result.Queued, result.Value?.Message ?? "Covered");
			return true;
		}
		catch (ApiException ex)
		{
			if (notice != null)
				notice.Show(ex.Message, Icons.Warning);
			else
				await page.DisplayAlertAsync("Not covered", ex.Message, "OK");

			return false;
		}

		CoverRequest Goal(CoverGoalOption g, CoverChoice kind) => new()
		{
			TransactionId = offer.TransactionId, Choice = kind, GoalId = g.GoalId, Amount = g.Covers
		};

		string Confirm(CoverGoalOption g, bool emergency)
		{
			var text = $"{M(g.Covers)} comes out of {g.Name}" + (g.Covers < offer.Extra ? $", all it holds; {M(offer.Extra - g.Covers)} stays over." : ".");

			if (g.Days is { } days)
				text += $" It moves {g.Name} back by {Savings.Days(days)} (an estimate).";

			if (emergency && g.MonthsOfCoverAfter is { } cover)
				text += $" The fund would cover {cover:0.#} {(cover == 1 ? "month" : "months")} of essentials.";

			return text + " You can put it back later.";
		}
	}

	/// <summary>A cover already made, with Put back and Undo where they apply.</summary>
	public static Grid Row(DrawdownResponse d, Func<Task>? repay, Func<Task>? undo, bool showEntry = true)
	{
		var sub = new List<string> { d.Date.ToString("d MMM yyyy") };

		if (showEntry)
			sub.Add(d.Entry);

		if (d.Reason != null)
			sub.Add(d.Reason);

		var buttons = new VerticalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };

		if (repay != null && d.CanRepay)
			buttons.Children.Add(Parts.SmallButton($"Put {Amounts.Format(d.Amount, d.Currency)} back", repay));

		if (undo != null && d.CanUndo)
			buttons.Children.Add(Parts.SmallButton("Undo", undo));

		return HoldingsParts.Row(
			Parts.IconTile(d.Source == DrawdownSource.Goal ? Icons.PiggyBank : Icons.ArrowsLeftRight, d.RepaidOn == null ? Palette.Warning : Palette.Muted, 34),
			d.Text,
			string.Join(" · ", sub),
			buttons.Children.Count == 0 ? null : buttons);
	}

	/// <summary>"Put 50 back": a contribution of the same amount to the goal. True when done or queued.</summary>
	public static async Task<bool> RepayAsync(Page page, DrawdownResponse d, Changes changes, Notice notice)
	{
		var amount = Amounts.Format(d.Amount, d.Currency);

		if (!await page.DisplayAlertAsync($"Put {amount} back?", $"{amount} goes back into {d.From}.", "Put it back", "Not now"))
			return false;

		try
		{
			var result = await changes.SendAsync<CoverDone>(HttpMethod.Post, $"plans/cover/{d.Id}/repay", null,
				$"Put {amount} back into {d.From}", MonthPlanParts.Group);

			PlanParts.Saved(result.Queued, result.Value?.Message ?? $"{amount} put back");
			return true;
		}
		catch (ApiException ex)
		{
			notice.Show(ex.Message, Icons.Warning);
			return false;
		}
	}

	/// <summary>Takes a cover back: the goal gets its money back, or the move or borrow is undone.</summary>
	public static async Task<bool> UndoAsync(Page page, DrawdownResponse d, Changes changes, Notice notice)
	{
		var amount = Amounts.Format(d.Amount, d.Currency);
		var what = d.Source == DrawdownSource.Goal
			? $"{amount} goes back into {d.From}, and {d.Line} shows the extra as over again."
			: $"{d.Line} shows the extra as over again.";

		if (!await page.DisplayAlertAsync("Take this cover back?", what, "Take it back", "Keep"))
			return false;

		try
		{
			var queued = await changes.SendAsync(HttpMethod.Delete, $"plans/cover/{d.Id}", null,
				$"Take back a cover of {amount}", MonthPlanParts.Group);

			PlanParts.Saved(queued, "Taken back");
			return true;
		}
		catch (ApiException ex)
		{
			notice.Show(ex.Message, Icons.Warning);
			return false;
		}
	}

	/// <summary>The covers in a panel, each with its buttons; null when there are none.</summary>
	public static Border? Panel(Page page, IReadOnlyList<DrawdownResponse>? covers, Changes changes, Notice notice, Func<Task> reload, string title = "What covered spending", bool showEntry = true)
	{
		if (covers is not { Count: > 0 })
			return null;

		var body = new VerticalStackLayout();
		HoldingsParts.AddRows(body, covers.Select(d => (View)Row(d,
			async () => { if (await RepayAsync(page, d, changes, notice)) await reload(); },
			async () => { if (await UndoAsync(page, d, changes, notice)) await reload(); },
			showEntry)));

		return HoldingsParts.Panel(Icons.PiggyBank, title, null, body);
	}
}
