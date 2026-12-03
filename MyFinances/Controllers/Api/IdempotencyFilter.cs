using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;

namespace MyFinances.Controllers.Api
{
    /// <summary>
    /// Makes any change the app sends safe to send twice. The app gives
    /// each queued change its own key in the Idempotency-Key header; the
    /// first time a key arrives the change is made and its answer kept,
    /// and every later time the kept answer is returned instead. A
    /// change that failed on the server's side (an error, not a refusal)
    /// is forgotten, so sending it again tries it again.
    /// </summary>
    public sealed class IdempotencyFilter : IAsyncActionFilter
    {
        private readonly ApplicationDbContext _context;
        private readonly JsonSerializerOptions _json;

        public IdempotencyFilter(ApplicationDbContext context, IOptions<JsonOptions> json)
        {
            _context = context;
            _json = json.Value.JsonSerializerOptions;
        }

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var request = context.HttpContext.Request;

            if (HttpMethods.IsGet(request.Method) ||
                !request.Headers.TryGetValue(ApiHeaders.IdempotencyKey, out var header) ||
                !Guid.TryParse(header.ToString(), out var key) ||
                _context.CurrentUserId == null)
            {
                await next();
                return;
            }

            var record = new ApiRequest
            {
                Key = key,
                Method = request.Method,
                Path = (request.Path.Value ?? string.Empty)[..Math.Min(300, request.Path.Value?.Length ?? 0)]
            };

            _context.ApiRequests.Add(record);

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (Exception ex) when (DbErrors.IsDuplicateKey(ex))
            {
                _context.Entry(record).State = EntityState.Detached;
                context.Result = await ReplayAsync(key, context.HttpContext);
                return;
            }

            _context.Entry(record).State = EntityState.Detached;

            var executed = await next();

            var status = executed.Exception != null && !executed.ExceptionHandled
                ? StatusCodes.Status500InternalServerError
                : StatusOf(executed.Result);

            var requests = _context.ApiRequests.Where(r => r.Id == record.Id);

            if (status >= 500)
            {
                await requests.ExecuteDeleteAsync();
                return;
            }

            var body = executed.Result is ObjectResult { Value: { } value }
                ? JsonSerializer.Serialize(value, value.GetType(), _json)
                : null;

            await requests.ExecuteUpdateAsync(s => s
                .SetProperty(r => r.StatusCode, status)
                .SetProperty(r => r.Body, body));
        }

        private async Task<IActionResult> ReplayAsync(Guid key, HttpContext http)
        {
            var earlier = await _context.ApiRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Key == key);

            // Still being made by the first send: the app tries again shortly.
            if (earlier == null || earlier.StatusCode == 0)
            {
                http.Response.Headers.RetryAfter = "5";

                var problem = new ProblemDetails
                {
                    Title = "This change is still being saved. It will be checked again shortly.",
                    Status = StatusCodes.Status503ServiceUnavailable
                };
                problem.Extensions["code"] = ApiErrorCodes.InProgress;

                return new ObjectResult(problem) { StatusCode = StatusCodes.Status503ServiceUnavailable };
            }

            http.Response.Headers[ApiHeaders.Replayed] = "true";

            return earlier.Body == null
                ? new StatusCodeResult(earlier.StatusCode)
                : new ContentResult
                {
                    StatusCode = earlier.StatusCode,
                    Content = earlier.Body,
                    ContentType = earlier.StatusCode >= 400 ? "application/problem+json" : "application/json"
                };
        }

        private static int StatusOf(IActionResult? result) => result switch
        {
            ObjectResult { StatusCode: { } code } => code,
            ObjectResult => StatusCodes.Status200OK,
            IStatusCodeActionResult { StatusCode: { } code } => code,
            _ => StatusCodes.Status200OK
        };
    }
}
