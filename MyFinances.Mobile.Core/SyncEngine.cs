using System.Net;

namespace MyFinances.Mobile.Core;

public enum SyncOutcome
{
	/// <summary>Everything that could be sent was sent.</summary>
	Done,

	/// <summary>No connection: the rest waits for the next try.</summary>
	Offline,

	/// <summary>The server was unwell or busy: the rest waits.</summary>
	TryLater,

	/// <summary>The server no longer accepts the sign-in.</summary>
	SignedOut,

	/// <summary>Another send was already running.</summary>
	Busy
}

/// <summary>
/// Sends the queued changes, oldest first, each exactly as it was
/// queued. A new transaction carries its ClientId, so if the answer is
/// lost and it is sent again the server keeps one. A change the server
/// refuses stays queued with the reason, for the person to fix or let
/// go; it does not hold up the others.
/// </summary>
public sealed class SyncEngine
{
	private readonly ApiClient _api;
	private readonly Outbox _outbox;
	private readonly SemaphoreSlim _running = new(1, 1);

	public SyncEngine(ApiClient api, Outbox outbox)
	{
		_api = api;
		_outbox = outbox;
	}

	public async Task<SyncOutcome> RunAsync()
	{
		if (!await _running.WaitAsync(0))
			return SyncOutcome.Busy;

		try
		{
			// One pass at a time, re-reading the queue after each change:
			// sending a new transaction can turn it into a receipt to send.
			while (await NextAsync() is { } op)
			{
				try
				{
					await SendAsync(op);
				}
				catch (OfflineException)
				{
					return SyncOutcome.Offline;
				}
				catch (ApiException ex) when (ex.Status == HttpStatusCode.Unauthorized)
				{
					return SyncOutcome.SignedOut;
				}
				catch (ApiException ex) when (!ex.IsRefusal)
				{
					return SyncOutcome.TryLater;
				}
				catch (ApiException ex)
				{
					await _outbox.FailedAsync(op.Id, ex.Message);
				}
				catch (Exception)
				{
					// Something unforeseen: the change stays queued exactly
					// as it was, and the next send tries again.
					return SyncOutcome.TryLater;
				}
			}

			return SyncOutcome.Done;
		}
		finally
		{
			_running.Release();
		}
	}

	/// <summary>
	/// The oldest change that can go now: not refused, and not waiting
	/// for a new transaction that has itself been refused.
	/// </summary>
	private async Task<PendingOperation?> NextAsync()
	{
		var ops = await _outbox.AllAsync();

		var blocked = ops
			.Where(o => o.Failed && o.Kind == OperationKind.CreateTransaction)
			.Select(o => o.ClientId)
			.ToHashSet();

		return ops.FirstOrDefault(o =>
			!o.Failed &&
			!(o.TransactionId == null && o.Kind != OperationKind.CreateTransaction && blocked.Contains(o.ClientId)));
	}

	private async Task SendAsync(PendingOperation op)
	{
		switch (op.Kind)
		{
			case OperationKind.CreateTransaction:
			{
				var saved = await _api.CreateTransactionAsync(op.Request!);
				await _outbox.CreatedAsync(op.Id, saved.Id);
				break;
			}

			case OperationKind.UpdateTransaction:
				await _api.UpdateTransactionAsync(Id(op), op.Request!);
				await _outbox.DoneAsync(op.Id);
				break;

			case OperationKind.DeleteTransaction:
				try
				{
					await _api.DeleteTransactionAsync(Id(op));
				}
				catch (ApiException ex) when (ex.Status == HttpStatusCode.NotFound)
				{
					// Already gone, deleted on the website perhaps: what was asked for is true.
				}

				await _outbox.DoneAsync(op.Id);
				break;

			case OperationKind.AttachReceipt:
			{
				var bytes = await _outbox.ReceiptBytesAsync(op);

				if (bytes != null)
					await _api.AttachReceiptAsync(Id(op), bytes, op.ReceiptName ?? "receipt.jpg");

				await _outbox.DoneAsync(op.Id);
				break;
			}

			case OperationKind.RemoveReceipt:
				await _api.RemoveReceiptAsync(Id(op));
				await _outbox.DoneAsync(op.Id);
				break;

			case OperationKind.Send:
				try
				{
					await _api.SendQueuedAsync(op);
				}
				catch (ApiException ex) when (ex.Status == HttpStatusCode.NotFound && op.Method == "DELETE")
				{
					// Already gone: what was asked for is true.
				}

				await _outbox.DoneAsync(op.Id);
				break;
		}
	}

	private static int Id(PendingOperation op) =>
		op.TransactionId ?? throw new ApiException(HttpStatusCode.Conflict,
			"This change belongs to an entry that hasn't reached the server.", null);
}
