using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MyFinances.Contracts;
using MyFinances.Services;

namespace MyFinances.Controllers.Api
{
    /// <summary>
    /// The JSON API the Android app uses, under /api/v1. It signs in
    /// with a bearer token, never the website's cookie, so a page
    /// someone else's site loads cannot act for a signed-in person.
    /// Each endpoint hands the work to the same service the matching
    /// page uses, so the rules live in one place.
    /// </summary>
    [ApiController]
    [Authorize(Policy = ApiAuth.Policy)]
    [Produces("application/json")]
    [ServiceFilter(typeof(IdempotencyFilter))]
    public abstract class ApiControllerBase : ControllerBase
    {
        /// <summary>
        /// Checks a request against the same [Required], [StringLength]
        /// and [Range] rules the website's form carries, by checking the
        /// form it is turned into.
        /// </summary>
        protected bool Valid(object form)
        {
            var results = new List<ValidationResult>();

            if (Validator.TryValidateObject(form, new ValidationContext(form), results, validateAllProperties: true))
                return true;

            foreach (var result in results)
            {
                var keys = result.MemberNames.Any() ? result.MemberNames : [string.Empty];

                foreach (var key in keys)
                    ModelState.AddModelError(key, result.ErrorMessage ?? "This value is not accepted.");
            }

            return false;
        }

        /// <summary>A service turned the request down; its message says why.</summary>
        protected ObjectResult Refused(string message) =>
            Failure(message, StatusCodes.Status422UnprocessableEntity, ApiErrorCodes.Refused);

        /// <summary>A problem answer with a code the app can act on.</summary>
        protected static ObjectResult Failure(string title, int statusCode, string code)
        {
            var problem = new ProblemDetails { Title = title, Status = statusCode };
            problem.Extensions["code"] = code;

            return new ObjectResult(problem)
            {
                StatusCode = statusCode,
                ContentTypes = { "application/problem+json" }
            };
        }

        /// <summary>The usual answer to a change: 404, 422 with the reason, or what came next.</summary>
        protected IActionResult From(ServiceResult result, Func<IActionResult> succeeded)
        {
            if (!result.Found)
                return NotFound();

            return result.Succeeded ? succeeded() : Refused(result.Message ?? "This change was not accepted.");
        }

        protected async Task<IActionResult> FromAsync(ServiceResult result, Func<Task<IActionResult>> succeeded)
        {
            if (!result.Found)
                return NotFound();

            return result.Succeeded ? await succeeded() : Refused(result.Message ?? "This change was not accepted.");
        }
    }

    public static class ApiAuth
    {
        /// <summary>Signed in with a bearer token.</summary>
        public const string Policy = "Api";
    }
}
