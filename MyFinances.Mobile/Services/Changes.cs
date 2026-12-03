using MyFinances.Mobile.Core;
using MyFinances.Mobile.Pages;

namespace MyFinances.Mobile.Services;

/// <summary>What became of a change: made on the server, or saved on the phone to send later.</summary>
public sealed record ChangeResult<T>(T? Value, bool Queued);

/// <summary>
/// How every screen past transactions makes a change. Online, it goes
/// straight away and the server's answer (or refusal) comes back at
/// once. Without a connection it waits in the outbox under the same
/// key, so if the first try did reach the server, the second does
/// nothing new. A refusal is thrown as an <see cref="ApiException"/>
/// for the form to show.
/// </summary>
public sealed class Changes(ApiClient api, SyncService sync)
{
	/// <param name="path">Under /api/v1, such as "budgets" or "bills/12/pay".</param>
	/// <param name="summary">What the person sees while it waits, such as "New budget: Groceries".</param>
	/// <param name="group">Which list shows it while it waits, such as "budgets".</param>
	public async Task<ChangeResult<T>> SendAsync<T>(HttpMethod method, string path, object? body, string summary, string group)
	{
		var key = Guid.NewGuid();

		try
		{
			return new ChangeResult<T>(await api.SendAsync<T>(method, path, body, key), false);
		}
		catch (OfflineException)
		{
			await sync.Outbox.QueueSendAsync(method.Method, path, body, summary, group, id: key);
			sync.Kick();
			return new ChangeResult<T>(default, true);
		}
	}

	/// <summary>The same, for changes with nothing to read back (deletes, say).</summary>
	public async Task<bool> SendAsync(HttpMethod method, string path, object? body, string summary, string group)
	{
		var key = Guid.NewGuid();

		try
		{
			await api.SendAsync(method, path, body, key);
			return false;
		}
		catch (OfflineException)
		{
			await sync.Outbox.QueueSendAsync(method.Method, path, body, summary, group, id: key);
			sync.Kick();
			return true;
		}
	}

	public Task<IReadOnlyList<PendingOperation>> WaitingAsync(string group) => sync.Outbox.InGroupAsync(group);

	/// <summary>
	/// Fills a layout with the changes waiting in a group, each with
	/// Try again and Discard when the server turned it down.
	/// </summary>
	public async Task ShowWaitingAsync(Layout into, string group)
	{
		var waiting = await WaitingAsync(group);

		into.Children.Clear();
		into.IsVisible = waiting.Count > 0;

		foreach (var op in waiting)
		{
			into.Children.Add(Parts.PendingRow(op, null,
				retry: async () =>
				{
					await sync.Outbox.RetryAsync(op.Id);
					sync.Kick();
				},
				discard: async () =>
				{
					if (await Shell.Current.DisplayAlertAsync("Discard this change?", $"\"{op.Summary}\" will not be sent.", "Discard", "Keep"))
						await sync.Outbox.DiscardAsync(op.Id);
				}));
		}
	}
}
