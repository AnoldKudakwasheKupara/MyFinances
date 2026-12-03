using MyFinances.Contracts;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Deleting a transaction, the same from the list's swipe and from the
/// transaction's own screen: it disappears at once, "Undo" shows for a
/// few seconds, and only when that passes is the delete queued (and sent,
/// or kept for when there's a connection). No "are you sure?" first.
/// </summary>
public static class TransactionActions
{
	/// <summary>Whether a transaction can be changed here, rather than from its bill, debt or goal.</summary>
	public static bool Editable(TransactionResponse t) => !t.IsLinked;

	public static void DeleteWithUndo(SyncService sync, TransactionResponse t, Action restore)
	{
		Feedback.WithUndo(
			$"Deleted “{t.Description}”",
			commit: async () =>
			{
				await sync.Outbox.QueueDeleteAsync(t.Id, t.ClientId, t.Description);
				sync.Kick();
			},
			undo: () =>
			{
				restore();
				return Task.CompletedTask;
			});
	}

	public static Task EditAsync(TransactionResponse t) =>
		Shell.Current.GoToAsync($"{AppShell.Routes.TransactionForm}?id={t.Id}");
}
