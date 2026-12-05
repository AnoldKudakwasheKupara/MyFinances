using System.Text.Json;
using MyFinances.Contracts;

namespace MyFinances.Mobile.Core;

public enum OperationKind
{
	CreateTransaction,
	UpdateTransaction,
	DeleteTransaction,
	AttachReceipt,
	RemoveReceipt,

	/// <summary>
	/// Any other change (a budget, a bill payment, a setting): a request
	/// sent as it was queued, with the operation's Id as its
	/// Idempotency-Key so the server makes it once however often it goes.
	/// </summary>
	Send
}

/// <summary>
/// One change made in the app, waiting to reach the server. A new
/// transaction is known by its ClientId until the server gives it an
/// id; the changes queued after it carry the same ClientId and pick
/// the id up when it arrives.
/// </summary>
public sealed class PendingOperation
{
	public Guid Id { get; init; } = Guid.NewGuid();

	public OperationKind Kind { get; set; }

	public DateTimeOffset QueuedAt { get; init; } = DateTimeOffset.UtcNow;

	/// <summary>The transaction's id on the server, once there is one.</summary>
	public int? TransactionId { get; set; }

	/// <summary>The id the app gave a new transaction.</summary>
	public Guid? ClientId { get; set; }

	public TransactionRequest? Request { get; set; }

	/// <summary>A receipt saved on the phone, to send with or after the transaction.</summary>
	public string? ReceiptFile { get; set; }

	public string? ReceiptName { get; set; }

	/// <summary>For <see cref="OperationKind.Send"/>: POST, PUT or DELETE.</summary>
	public string? Method { get; set; }

	/// <summary>For <see cref="OperationKind.Send"/>: the path under /api/v1.</summary>
	public string? Path { get; set; }

	/// <summary>For <see cref="OperationKind.Send"/>: the JSON body, if any.</summary>
	public string? Body { get; set; }

	/// <summary>
	/// Which screen shows this change while it waits, such as "budgets"
	/// or "bill:12".
	/// </summary>
	public string? Group { get; set; }

	/// <summary>What the person sees for this change while it waits.</summary>
	public string Summary { get; set; } = string.Empty;

	/// <summary>
	/// Why the server turned this down. It stays in the queue, untouched,
	/// until the person changes it or lets it go.
	/// </summary>
	public string? Error { get; set; }

	public bool Failed => Error != null;
}

/// <summary>
/// The changes made in the app that have not reached the server yet,
/// kept in a file so they survive the app closing or the phone
/// restarting, and sent in the order they were made.
/// </summary>
public sealed class Outbox
{
	private readonly string _file;
	private readonly string _receipts;
	private readonly SemaphoreSlim _lock = new(1, 1);

	private List<PendingOperation>? _operations;

	public Outbox(string folder)
	{
		_file = Path.Combine(folder, "outbox.json");
		_receipts = Path.Combine(folder, "outbox-receipts");
	}

	/// <summary>Raised whenever the queue changes, on whichever thread changed it.</summary>
	public event Action? Changed;

	// The server ids of entries sent while the app is open, for Undo after a save.
	private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, int> _created = new();

	/// <summary>The id the server gave a new entry sent in this session, if it has been sent.</summary>
	public int? IdOf(Guid clientId) => _created.TryGetValue(clientId, out var id) ? id : null;

	public async Task<IReadOnlyList<PendingOperation>> AllAsync() =>
		await LockedAsync(ops => (IReadOnlyList<PendingOperation>)ops.Select(Copy).ToList(), save: false);

	public async Task<int> CountAsync() => (await AllAsync()).Count;

	// ---------- Queuing changes ----------

	/// <summary>A new income, expense or transfer, with its receipt if there is one.</summary>
	public Task<PendingOperation> QueueCreateAsync(TransactionRequest request, string summary, byte[]? receipt = null, string? receiptName = null)
	{
		request.ClientId ??= Guid.NewGuid();

		return LockedAsync(ops =>
		{
			var op = new PendingOperation
			{
				Kind = OperationKind.CreateTransaction,
				ClientId = request.ClientId,
				Request = request,
				Summary = summary
			};

			if (receipt != null)
				KeepReceipt(op, receipt, receiptName ?? "receipt.jpg");

			ops.Add(op);
			return op;
		});
	}

	/// <summary>
	/// A change to a transaction. One still waiting to be sent is
	/// changed where it waits, so only its final state goes.
	/// </summary>
	public Task QueueUpdateAsync(int? transactionId, Guid? clientId, TransactionRequest request, string summary) =>
		LockedAsync(ops =>
		{
			var waiting = WaitingCreate(ops, transactionId, clientId);

			if (waiting != null)
			{
				request.ClientId = waiting.ClientId;
				waiting.Request = request;
				waiting.Summary = summary;
				waiting.Error = null;
				return 0;
			}

			ops.Add(new PendingOperation
			{
				Kind = OperationKind.UpdateTransaction,
				TransactionId = transactionId,
				ClientId = clientId,
				Request = request,
				Summary = summary
			});

			return 0;
		});

	/// <summary>
	/// Deleting a transaction. One that never reached the server simply
	/// leaves the queue, with everything queued after it.
	/// </summary>
	public Task QueueDeleteAsync(int? transactionId, Guid? clientId, string summary) =>
		LockedAsync(ops =>
		{
			var waiting = WaitingCreate(ops, transactionId, clientId);

			if (waiting != null)
			{
				foreach (var op in ops.Where(o => o.ClientId == waiting.ClientId).ToList())
					Drop(ops, op);

				return 0;
			}

			// Changes still waiting for it no longer matter.
			foreach (var op in ops.Where(o => Same(o, transactionId, clientId)).ToList())
				Drop(ops, op);

			ops.Add(new PendingOperation
			{
				Kind = OperationKind.DeleteTransaction,
				TransactionId = transactionId,
				ClientId = clientId,
				Summary = summary
			});

			return 0;
		});

	public Task QueueReceiptAsync(int? transactionId, Guid? clientId, byte[] receipt, string receiptName, string summary) =>
		LockedAsync(ops =>
		{
			var waiting = WaitingCreate(ops, transactionId, clientId);

			if (waiting != null)
			{
				DeleteFile(waiting.ReceiptFile);
				KeepReceipt(waiting, receipt, receiptName);
				return 0;
			}

			foreach (var op in ops.Where(o => Same(o, transactionId, clientId) && o.Kind is OperationKind.AttachReceipt or OperationKind.RemoveReceipt).ToList())
				Drop(ops, op);

			var attach = new PendingOperation
			{
				Kind = OperationKind.AttachReceipt,
				TransactionId = transactionId,
				ClientId = clientId,
				Summary = summary
			};

			KeepReceipt(attach, receipt, receiptName);
			ops.Add(attach);
			return 0;
		});

	public Task QueueRemoveReceiptAsync(int? transactionId, Guid? clientId, string summary) =>
		LockedAsync(ops =>
		{
			var waiting = WaitingCreate(ops, transactionId, clientId);

			if (waiting != null)
			{
				DeleteFile(waiting.ReceiptFile);
				waiting.ReceiptFile = waiting.ReceiptName = null;
				return 0;
			}

			foreach (var op in ops.Where(o => Same(o, transactionId, clientId) && o.Kind is OperationKind.AttachReceipt or OperationKind.RemoveReceipt).ToList())
				Drop(ops, op);

			ops.Add(new PendingOperation
			{
				Kind = OperationKind.RemoveReceipt,
				TransactionId = transactionId,
				ClientId = clientId,
				Summary = summary
			});

			return 0;
		});

	/// <summary>
	/// Any other change, sent later exactly as given. Queued again for the
	/// same <paramref name="replaces"/> while it still waits, the waiting
	/// one is changed instead, so only the final state goes.
	/// </summary>
	public Task<PendingOperation> QueueSendAsync(string method, string path, object? body, string summary, string group, Guid? replaces = null, Guid? id = null) =>
		LockedAsync(ops =>
		{
			var json = body == null ? null : JsonSerializer.Serialize(body, body.GetType(), ApiClient.Json);
			var waiting = replaces == null ? null : ops.FirstOrDefault(o => o.Id == replaces && o.Kind == OperationKind.Send);

			if (waiting != null)
			{
				waiting.Method = method;
				waiting.Path = path;
				waiting.Body = json;
				waiting.Summary = summary;
				waiting.Error = null;
				return Copy(waiting);
			}

			var op = new PendingOperation
			{
				Id = id ?? Guid.NewGuid(),
				Kind = OperationKind.Send,
				Method = method,
				Path = path,
				Body = json,
				Summary = summary,
				Group = group
			};

			ops.Add(op);
			return Copy(op);
		});

	/// <summary>The waiting changes a screen shows, oldest first.</summary>
	public async Task<IReadOnlyList<PendingOperation>> InGroupAsync(string group) =>
		(await AllAsync()).Where(o => o.Kind == OperationKind.Send && o.Group == group).ToList();

	// ---------- The person's decisions ----------

	/// <summary>Lets a change go: it will not be sent.</summary>
	public Task DiscardAsync(Guid operationId) =>
		LockedAsync(ops =>
		{
			var op = ops.FirstOrDefault(o => o.Id == operationId);

			if (op == null)
				return 0;

			// A new transaction that is let go takes its later changes with it.
			if (op.Kind == OperationKind.CreateTransaction)
			{
				foreach (var later in ops.Where(o => o.ClientId == op.ClientId).ToList())
					Drop(ops, later);
			}
			else
			{
				Drop(ops, op);
			}

			return 0;
		});

	/// <summary>Tries a refused change again, as it is.</summary>
	public Task RetryAsync(Guid operationId) =>
		LockedAsync(ops =>
		{
			ops.FirstOrDefault(o => o.Id == operationId)?.Let(o => o.Error = null);
			return 0;
		});

	/// <summary>On sign-out: nothing of this person stays on the phone.</summary>
	public Task ClearAsync() =>
		LockedAsync(ops =>
		{
			ops.Clear();

			if (Directory.Exists(_receipts))
				Directory.Delete(_receipts, recursive: true);

			return 0;
		});

	// ---------- Used while sending ----------

	public async Task<byte[]?> ReceiptBytesAsync(PendingOperation op) =>
		op.ReceiptFile != null && File.Exists(Path.Combine(_receipts, op.ReceiptFile))
			? await File.ReadAllBytesAsync(Path.Combine(_receipts, op.ReceiptFile))
			: null;

	/// <summary>
	/// The server recorded a new transaction. Changes queued after it
	/// learn its id; its receipt, if any, is now sent on its own.
	/// </summary>
	internal Task CreatedAsync(Guid operationId, int transactionId) =>
		LockedAsync(ops =>
		{
			var op = ops.FirstOrDefault(o => o.Id == operationId);

			if (op == null)
				return 0;

			foreach (var later in ops.Where(o => o.ClientId == op.ClientId))
				later.TransactionId = transactionId;

			if (op.ClientId is { } clientId)
				_created[clientId] = transactionId;

			if (op.ReceiptFile != null)
			{
				op.Kind = OperationKind.AttachReceipt;
				op.Request = null;
			}
			else
			{
				ops.Remove(op);
			}

			return 0;
		});

	internal Task DoneAsync(Guid operationId) =>
		LockedAsync(ops =>
		{
			ops.FirstOrDefault(o => o.Id == operationId)?.Let(o => Drop(ops, o));
			return 0;
		});

	internal Task FailedAsync(Guid operationId, string error) =>
		LockedAsync(ops =>
		{
			ops.FirstOrDefault(o => o.Id == operationId)?.Let(o => o.Error = error);
			return 0;
		});

	// ---------- Plumbing ----------

	private static PendingOperation? WaitingCreate(List<PendingOperation> ops, int? transactionId, Guid? clientId) =>
		ops.FirstOrDefault(o => o.Kind == OperationKind.CreateTransaction && Same(o, transactionId, clientId));

	private static bool Same(PendingOperation op, int? transactionId, Guid? clientId) =>
		(clientId != null && op.ClientId == clientId) ||
		(transactionId != null && op.TransactionId == transactionId);

	private void KeepReceipt(PendingOperation op, byte[] bytes, string name)
	{
		Directory.CreateDirectory(_receipts);

		var file = $"{Guid.NewGuid():N}{Path.GetExtension(name)}";
		File.WriteAllBytes(Path.Combine(_receipts, file), bytes);

		op.ReceiptFile = file;
		op.ReceiptName = name;
	}

	private void Drop(List<PendingOperation> ops, PendingOperation op)
	{
		ops.Remove(op);
		DeleteFile(op.ReceiptFile);
	}

	private void DeleteFile(string? file)
	{
		if (file != null)
			File.Delete(Path.Combine(_receipts, file));
	}

	private async Task<T> LockedAsync<T>(Func<List<PendingOperation>, T> change, bool save = true)
	{
		T result;

		await _lock.WaitAsync();

		try
		{
			_operations ??= await LoadAsync();
			result = change(_operations);

			if (save)
				await SaveAsync(_operations);
		}
		finally
		{
			_lock.Release();
		}

		if (save)
			Changed?.Invoke();

		return result;
	}

	private async Task<List<PendingOperation>> LoadAsync()
	{
		if (!File.Exists(_file))
			return new List<PendingOperation>();

		await using var stream = File.OpenRead(_file);

		return await JsonSerializer.DeserializeAsync<List<PendingOperation>>(stream, ApiClient.Json) ?? new();
	}

	/// <summary>Written beside the old file and moved over it, so the queue is never half-written.</summary>
	private async Task SaveAsync(List<PendingOperation> ops)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(_file)!);

		var temp = _file + ".tmp";

		await using (var stream = File.Create(temp))
			await JsonSerializer.SerializeAsync(stream, ops, ApiClient.Json);

		File.Move(temp, _file, overwrite: true);
	}

	private static PendingOperation Copy(PendingOperation op) =>
		JsonSerializer.Deserialize<PendingOperation>(JsonSerializer.Serialize(op, ApiClient.Json), ApiClient.Json)!;
}

internal static class ObjectExtensions
{
	public static void Let<T>(this T value, Action<T> action) => action(value);
}
