using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MyFinances.Contracts;
using MyFinances.Entities;

namespace MyFinances.Mobile.Core;

/// <summary>The server answered, but no.</summary>
public sealed class ApiException(HttpStatusCode status, string message, string? code) : Exception(message)
{
	public HttpStatusCode Status { get; } = status;

	/// <summary>One of <see cref="ApiErrorCodes"/>, when the server gave one.</summary>
	public string? Code { get; } = code;

	/// <summary>
	/// The server turned the request itself down (a rule, a missing
	/// record), as opposed to being unwell or busy: sending it again
	/// unchanged will not help.
	/// </summary>
	public bool IsRefusal =>
		(int)Status is >= 400 and < 500 &&
		Status is not (HttpStatusCode.Unauthorized or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests);
}

/// <summary>The server could not be reached at all.</summary>
public sealed class OfflineException(Exception inner)
	: Exception("MyFinances can't reach the server. Check your connection and try again.", inner);

/// <summary>A receipt file as the server sends it.</summary>
public sealed record ReceiptDownload(byte[] Bytes, string ContentType, string FileName);

/// <summary>
/// Calls the website's /api/v1. Every request carries the access
/// token; one that has run out is swapped for a new one first, and a
/// refused one is retried once with a fresh token. When the refresh
/// token is refused too, the person is signed out.
/// </summary>
public sealed class ApiClient
{
	public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
	{
		Converters = { new JsonStringEnumConverter() }
	};

	private readonly HttpClient _http;
	private readonly ISession _session;
	private readonly SemaphoreSlim _refreshing = new(1, 1);

	public ApiClient(HttpClient http, ISession session)
	{
		_http = http;
		_session = session;
	}

	public static ApiClient Create(ISession session) =>
		new(new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, session);

	// ---------- Signing in ----------

	public async Task<TokenResponse> SignInAsync(string server, SignInRequest request)
	{
		var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, Url(server, "auth/token"))
		{
			Content = JsonContent.Create(request, options: Json)
		});

		return await ReadAsync<TokenResponse>(response);
	}

	/// <summary>Google, GitHub and the like, as the website offers them; none when it can't say.</summary>
	public async Task<List<ExternalProviderResponse>> ProvidersAsync(string server)
	{
		var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, Url(server, "auth/providers")));

		return await ReadAsync<List<ExternalProviderResponse>>(response);
	}

	/// <summary>The address the phone's browser opens to sign in with a provider.</summary>
	public static Uri ExternalSignInUrl(string server, string provider, string challenge) =>
		Url(server, $"auth/external/{Uri.EscapeDataString(provider)}?challenge={Uri.EscapeDataString(challenge)}");

	/// <summary>The code the browser brought back, and the app's secret, for tokens.</summary>
	public async Task<TokenResponse> ExternalSignInAsync(string server, ExternalTokenRequest request)
	{
		var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, Url(server, "auth/external/token"))
		{
			Content = JsonContent.Create(request, options: Json)
		});

		return await ReadAsync<TokenResponse>(response);
	}

	// ---------- You ----------

	public Task<MeResponse> MeAsync() => GetAsync<MeResponse>("me");

	public Task<DashboardResponse> DashboardAsync(DashboardPeriod? period) =>
		GetAsync<DashboardResponse>(period == null ? "dashboard" : $"dashboard?period={period}");

	// ---------- Accounts ----------

	public Task<List<AccountResponse>> AccountsAsync() => GetAsync<List<AccountResponse>>("accounts");

	public Task<AccountTotalsResponse> AccountTotalsAsync() => GetAsync<AccountTotalsResponse>("accounts/totals");

	public Task<AccountResponse> AccountAsync(int id) => GetAsync<AccountResponse>($"accounts/{id}");

	public Task<AccountResponse> CreateAccountAsync(AccountRequest request) =>
		SendJsonAsync<AccountResponse>(HttpMethod.Post, "accounts", request);

	public Task<AccountResponse> UpdateAccountAsync(int id, AccountRequest request) =>
		SendJsonAsync<AccountResponse>(HttpMethod.Put, $"accounts/{id}", request);

	public Task<AccountResponse> ArchiveAccountAsync(int id, bool archived) =>
		SendJsonAsync<AccountResponse>(HttpMethod.Post, $"accounts/{id}/archive?archived={archived.ToString().ToLowerInvariant()}", null);

	public Task DeleteAccountAsync(int id) => SendAsync(HttpMethod.Delete, $"accounts/{id}");

	// ---------- Categories ----------

	public Task<List<CategoryResponse>> CategoriesAsync() => GetAsync<List<CategoryResponse>>("categories");

	// ---------- Transactions ----------

	public Task<PageResponse<TransactionResponse>> TransactionsAsync(TransactionQuery query) =>
		GetAsync<PageResponse<TransactionResponse>>("transactions" + QueryString(query));

	public Task<TransactionResponse> TransactionAsync(int id) => GetAsync<TransactionResponse>($"transactions/{id}");

	/// <summary>
	/// Records a transaction. With the same ClientId a second time, the
	/// server returns the first one instead of recording another.
	/// </summary>
	public Task<TransactionResponse> CreateTransactionAsync(TransactionRequest request) =>
		SendJsonAsync<TransactionResponse>(HttpMethod.Post, "transactions", request);

	public Task<TransactionResponse> UpdateTransactionAsync(int id, TransactionRequest request) =>
		SendJsonAsync<TransactionResponse>(HttpMethod.Put, $"transactions/{id}", request);

	public Task DeleteTransactionAsync(int id) => SendAsync(HttpMethod.Delete, $"transactions/{id}");

	public async Task<ReceiptDownload> ReceiptAsync(int id)
	{
		var response = await AuthorizedAsync(HttpMethod.Get, $"transactions/{id}/receipt");

		using (response)
		{
			if (!response.IsSuccessStatusCode)
				await ReadAsync<object>(response);

			return new ReceiptDownload(
				await response.Content.ReadAsByteArrayAsync(),
				response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream",
				response.Content.Headers.ContentDisposition?.FileNameStar
					?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
					?? $"receipt-{id}");
		}
	}

	public async Task<TransactionResponse> AttachReceiptAsync(int id, byte[] bytes, string fileName)
	{
		var response = await AuthorizedAsync(HttpMethod.Put, $"transactions/{id}/receipt", () =>
		{
			var file = new ByteArrayContent(bytes);
			file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
			return new MultipartFormDataContent { { file, "file", fileName } };
		});

		return await ReadAsync<TransactionResponse>(response);
	}

	public Task<TransactionResponse> RemoveReceiptAsync(int id) =>
		SendJsonAsync<TransactionResponse>(HttpMethod.Delete, $"transactions/{id}/receipt", null);

	// ---------- Capture: regular entries, imports, rules, history ----------

	public Task<List<RecurringEntryResponse>> RecurringAsync() => GetAsync<List<RecurringEntryResponse>>("recurring");

	public Task<RecurringPendingResponse> RecurringPendingAsync() => GetAsync<RecurringPendingResponse>("recurring/pending");

	public Task<RecurringEntryResponse> RecurringEntryAsync(int id) => GetAsync<RecurringEntryResponse>($"recurring/{id}");

	public Task<List<ImportBatchResponse>> ImportsAsync() => GetAsync<List<ImportBatchResponse>>("imports");

	public Task<ImportDetailsResponse> ImportAsync(int id) => GetAsync<ImportDetailsResponse>($"imports/{id}");

	public Task<ImportDetailsResponse> PasteAsync(ImportPasteRequest request) =>
		SendJsonAsync<ImportDetailsResponse>(HttpMethod.Post, "imports/paste", request);

	public Task<ImportDetailsResponse> EditImportRowAsync(int batchId, int rowId, ImportRowRequest request) =>
		SendJsonAsync<ImportDetailsResponse>(HttpMethod.Put, $"imports/{batchId}/rows/{rowId}", request);

	public Task<ImportPosted> PostImportAsync(int batchId, ImportPostRequest request) =>
		SendJsonAsync<ImportPosted>(HttpMethod.Post, $"imports/{batchId}/post", request);

	public Task<ImportDetailsResponse> ImportBalancesAsync(int batchId, ImportBalancesRequest request) =>
		SendJsonAsync<ImportDetailsResponse>(HttpMethod.Post, $"imports/{batchId}/balances", request);

	public Task DiscardImportAsync(int batchId) => SendAsync(HttpMethod.Delete, $"imports/{batchId}");

	/// <summary>A CSV or .xlsx file: one import per sheet, waiting for review.</summary>
	public async Task<List<ImportBatchResponse>> UploadImportAsync(byte[] bytes, string fileName, int? accountId)
	{
		var response = await AuthorizedAsync(HttpMethod.Post, "imports/upload", () =>
		{
			var file = new ByteArrayContent(bytes);
			file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
			var form = new MultipartFormDataContent { { file, "file", fileName } };

			if (accountId != null)
				form.Add(new StringContent(accountId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)), "accountId");

			return form;
		});

		return await ReadAsync<List<ImportBatchResponse>>(response);
	}

	public Task<List<MatchRuleResponse>> RulesAsync() => GetAsync<List<MatchRuleResponse>>("rules");

	public Task<TransactionHistoryResponse> HistoryAsync(int transactionId) =>
		GetAsync<TransactionHistoryResponse>($"transactions/{transactionId}/history");

	public Task<UndoResponse> UndoAsync(int transactionId) =>
		SendJsonAsync<UndoResponse>(HttpMethod.Post, $"transactions/{transactionId}/undo", null);

	public Task<SettingsResponse> HideAmountsAsync(bool hidden) =>
		SendJsonAsync<SettingsResponse>(HttpMethod.Put, "settings/hide-amounts", new HideAmountsRequest { Hidden = hidden });

	// ---------- Any other part of the API ----------

	/// <summary>Reads any /api/v1 path, such as "budgets" or "reports/cash-flow?from=2026-01-01".</summary>
	public Task<T> GetAsync<T>(string path) => GetJsonAsync<T>(path);

	/// <summary>
	/// Sends a change now and returns the server's answer. The key, when
	/// given, makes a repeat of the same change harmless.
	/// </summary>
	public Task<T> SendAsync<T>(HttpMethod method, string path, object? body = null, Guid? idempotencyKey = null) =>
		SendJsonAsync<T>(method, path, body, idempotencyKey);

	/// <summary>Sends a change now when there is nothing to read back.</summary>
	public async Task SendAsync(HttpMethod method, string path, object? body = null, Guid? idempotencyKey = null)
	{
		var response = await AuthorizedAsync(method, path, Body(body), idempotencyKey);

		using (response)
		{
			if (!response.IsSuccessStatusCode)
				await ReadAsync<object>(response);
		}
	}

	/// <summary>A change that waited in the outbox, sent as it was queued.</summary>
	public async Task SendQueuedAsync(PendingOperation op)
	{
		Func<HttpContent>? content = op.Body == null
			? null
			: () => new StringContent(op.Body, System.Text.Encoding.UTF8, "application/json");

		var response = await AuthorizedAsync(new HttpMethod(op.Method ?? "POST"), op.Path ?? string.Empty, content, op.Id);

		using (response)
		{
			if (!response.IsSuccessStatusCode)
				await ReadAsync<object>(response);
		}
	}

	/// <summary>A file the server makes, such as a report as CSV or PDF, or the data download.</summary>
	public async Task<ReceiptDownload> DownloadAsync(string path, HttpMethod? method = null, object? body = null)
	{
		var response = await AuthorizedAsync(method ?? HttpMethod.Get, path, Body(body));

		using (response)
		{
			if (!response.IsSuccessStatusCode)
				await ReadAsync<object>(response);

			return new ReceiptDownload(
				await response.Content.ReadAsByteArrayAsync(),
				response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream",
				response.Content.Headers.ContentDisposition?.FileNameStar
					?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
					?? path.Split('?')[0].Replace('/', '-'));
		}
	}

	// ---------- Plumbing ----------

	private static Func<HttpContent>? Body(object? body) =>
		body == null ? null : () => JsonContent.Create(body, body.GetType(), options: Json);

	private static string QueryString(TransactionQuery q)
	{
		var parts = new List<string>();

		void Add(string name, object? value)
		{
			if (value != null && value.ToString() is { Length: > 0 } text)
				parts.Add($"{name}={Uri.EscapeDataString(text)}");
		}

		Add("q", q.Q);
		Add("from", q.From?.ToString("yyyy-MM-dd"));
		Add("to", q.To?.ToString("yyyy-MM-dd"));
		Add("accountId", q.AccountId);
		Add("categoryId", q.CategoryId);
		Add("counterpartyId", q.CounterpartyId);
		Add("spenderId", q.SpenderId);
		Add("projectId", q.ProjectId);
		Add("type", q.Type);
		Add("sort", q.Sort == "date" ? null : q.Sort);
		Add("asc", q.Asc ? "true" : null);
		Add("page", q.Page > 1 ? q.Page : null);

		return parts.Count == 0 ? string.Empty : "?" + string.Join("&", parts);
	}

	private async Task<T> GetJsonAsync<T>(string path) =>
		await ReadAsync<T>(await AuthorizedAsync(HttpMethod.Get, path));

	private async Task<T> SendJsonAsync<T>(HttpMethod method, string path, object? body, Guid? idempotencyKey = null) =>
		await ReadAsync<T>(await AuthorizedAsync(method, path, Body(body), idempotencyKey));

	private async Task SendAsync(HttpMethod method, string path)
	{
		var response = await AuthorizedAsync(method, path);

		using (response)
		{
			if (!response.IsSuccessStatusCode)
				await ReadAsync<object>(response);
		}
	}

	private static Uri Url(string server, string path) =>
		new($"{server.TrimEnd('/')}/{ApiRoutes.Root}/{path}");

	/// <summary>
	/// Sends with the access token. The content is made afresh for each
	/// try, since a request cannot be sent twice.
	/// </summary>
	private async Task<HttpResponseMessage> AuthorizedAsync(HttpMethod method, string path, Func<HttpContent>? content = null, Guid? idempotencyKey = null)
	{
		HttpRequestMessage Build(string token)
		{
			var request = new HttpRequestMessage(method, Url(_session.ServerUrl, path)) { Content = content?.Invoke() };
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

			if (idempotencyKey != null)
				request.Headers.Add(ApiHeaders.IdempotencyKey, idempotencyKey.Value.ToString());

			return request;
		}

		var tokens = await _session.TokensAsync();

		if (tokens == null)
		{
			_session.SignOut();
			throw new ApiException(HttpStatusCode.Unauthorized, "Sign in again.", ApiErrorCodes.WrongPassword);
		}

		if (tokens.Expired)
			tokens = await RefreshAsync(tokens);

		var response = await SendAsync(() => Build(tokens.AccessToken));

		if (response.StatusCode != HttpStatusCode.Unauthorized)
			return response;

		// Refused although it looked valid: try once more with a new token.
		response.Dispose();
		tokens = await RefreshAsync(tokens);

		return await SendAsync(() => Build(tokens.AccessToken));
	}

	/// <summary>
	/// Swaps the refresh token for a new pair. Several requests may
	/// find the token expired at once; only the first one asks.
	/// </summary>
	private async Task<StoredTokens> RefreshAsync(StoredTokens stale)
	{
		await _refreshing.WaitAsync();

		try
		{
			var current = await _session.TokensAsync();

			if (current != null && current.AccessToken != stale.AccessToken && !current.Expired)
				return current;

			var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, Url(_session.ServerUrl, "auth/refresh"))
			{
				Content = JsonContent.Create(new RefreshRequest(stale.RefreshToken), options: Json)
			});

			if (!response.IsSuccessStatusCode)
			{
				response.Dispose();
				_session.SignOut();
				throw new ApiException(HttpStatusCode.Unauthorized,
					"You've been signed out. Sign in again to carry on.", ApiErrorCodes.WrongPassword);
			}

			await _session.StoreAsync(await ReadAsync<TokenResponse>(response));

			return (await _session.TokensAsync())!;
		}
		finally
		{
			_refreshing.Release();
		}
	}

	private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> build)
	{
		try
		{
			return await _http.SendAsync(build());
		}
		catch (Exception ex) when (IsNoConnection(ex))
		{
			throw new OfflineException(ex);
		}
	}

	/// <summary>
	/// The ways "no connection" arrives. Desktop .NET says
	/// HttpRequestException; Android's own handler says WebException
	/// ("Failed to connect"); a dropped line can surface as a socket or
	/// I/O error, and a timeout as a cancellation.
	/// </summary>
	public static bool IsNoConnection(Exception ex) =>
		ex is HttpRequestException or WebException or System.Net.Sockets.SocketException
			or IOException or TaskCanceledException or OperationCanceledException;

	private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
	{
		using (response)
		{
			if (response.IsSuccessStatusCode)
			{
				try
				{
					return (await response.Content.ReadFromJsonAsync<T>(Json))!;
				}
				catch (Exception ex) when (IsNoConnection(ex))
				{
					// The answer was cut off on its way back.
					throw new OfflineException(ex);
				}
			}

			string message = response.StatusCode switch
			{
				HttpStatusCode.TooManyRequests => "Too many attempts. Wait a few minutes and try again.",
				HttpStatusCode.NotFound => "That record is no longer there.",
				_ => "Something went wrong on the server. Try again in a moment."
			};
			string? code = null;

			try
			{
				var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Json);

				if (problem.TryGetProperty("title", out var title) && title.GetString() is { Length: > 0 } t &&
					response.StatusCode != HttpStatusCode.NotFound)
				{
					message = t;
				}

				if (problem.TryGetProperty("code", out var c))
					code = c.GetString();

				// Field errors from the website's form rules.
				if (problem.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
				{
					var first = errors.EnumerateObject()
						.SelectMany(e => e.Value.EnumerateArray())
						.Select(e => e.GetString())
						.FirstOrDefault(e => !string.IsNullOrEmpty(e));

					if (first != null)
						message = first;
				}
			}
			catch (Exception)
			{
				// Not a problem document; the general message stands.
			}

			throw new ApiException(response.StatusCode, message, code);
		}
	}
}
