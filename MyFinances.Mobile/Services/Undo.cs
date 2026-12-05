using MyFinances.Contracts;
using MyFinances.Mobile.Core;

namespace MyFinances.Mobile.Services;

/// <summary>
/// "Undo" on the saved message, for a few seconds after a save. A new
/// entry still waiting on the phone simply leaves the queue; one the
/// server has is taken back there (a new entry removed, an edit put back
/// as it was). Rows made by bills, debts and goals are undone there.
/// </summary>
public static class Undo
{
	public static void Offer(string message, int? id, Guid? clientId, string summary, bool isNew) =>
		Feedback.WithAction(message, "Undo", () => RunAsync(id, clientId, summary, isNew), seconds: Capture.UndoSeconds);

	public static async Task RunAsync(int? id, Guid? clientId, string summary, bool isNew)
	{
		var services = IPlatformApplication.Current?.Services;
		var sync = services?.GetService<SyncService>();
		var api = services?.GetService<ApiClient>();

		if (sync == null || api == null)
			return;

		// Still on the phone: it never reaches the server.
		if (isNew && clientId is { } waitingId &&
		    (await sync.Outbox.AllAsync()).Any(o => o.Kind == OperationKind.CreateTransaction && o.ClientId == waitingId))
		{
			await sync.Outbox.QueueDeleteAsync(null, waitingId, summary);
			Feedback.Done("Undone. The entry was not sent.");
			return;
		}

		var serverId = id ?? (clientId is { } c ? sync.Outbox.IdOf(c) : null);

		if (serverId == null)
		{
			Feedback.Done("It can't be undone from here. Open the entry to change or delete it.");
			return;
		}

		try
		{
			var done = await api.SendAsync<UndoResponse>(HttpMethod.Post, $"transactions/{serverId}/undo");
			Feedback.Done(done.Message);
			sync.Kick();
		}
		catch (OfflineException)
		{
			if (isNew)
			{
				// Taking back a new entry is deleting it, which can wait for a connection.
				await sync.Outbox.QueueDeleteAsync(serverId, clientId, summary);
				Feedback.Done("Removed on your phone. It goes when you're back online.");
			}
			else
			{
				Feedback.Done("Undo needs a connection. You can change the entry back by hand.");
			}
		}
		catch (ApiException ex)
		{
			Feedback.Done(ex.Message);
		}
	}
}
