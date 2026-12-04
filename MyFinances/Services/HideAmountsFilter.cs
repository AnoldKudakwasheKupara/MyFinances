using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MyFinances.Services
{
    /// <summary>
    /// Marks an action whose answer is a file or download: it always
    /// carries the real figures, whatever the eye says.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
    public sealed class ShowAmountsAttribute : Attribute
    {
    }

    /// <summary>
    /// The eye: while the person has amounts hidden, every page they open on
    /// the website is worked out and drawn with dots for amounts
    /// (<see cref="Money.Hidden"/>), sentences included. Only pages read with
    /// GET: a save never stores dots, the API always carries the real
    /// figures, and downloads are marked <see cref="ShowAmountsAttribute"/>.
    /// </summary>
    public class HideAmountsFilter : IAsyncResourceFilter
    {
        private readonly UserPreferences _preferences;

        public HideAmountsFilter(UserPreferences preferences)
        {
            _preferences = preferences;
        }

        public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
        {
            var http = context.HttpContext;
            var metadata = context.ActionDescriptor.EndpointMetadata;

            var applies = HttpMethods.IsGet(http.Request.Method)
                          && !metadata.OfType<ApiControllerAttribute>().Any()
                          && !metadata.OfType<ShowAmountsAttribute>().Any()
                          && http.User.Identity?.IsAuthenticated == true
                          && (await _preferences.GetAsync()).HideAmounts;

            if (!applies)
            {
                await next();
                return;
            }

            using (Money.HideAmounts())
                await next();
        }
    }
}
