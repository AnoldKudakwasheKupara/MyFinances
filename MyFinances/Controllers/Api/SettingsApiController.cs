using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyFinances.Contracts;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Controllers.Api
{
    /// <summary>
    /// The settings page, the reminders bell, the data download and
    /// closing the account, with the same rules as the website.
    /// </summary>
    [Route(ApiRoutes.Root)]
    public class SettingsApiController : ApiControllerBase
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _users;
        private readonly CurrencyService _currency;
        private readonly UserSetupService _setup;
        private readonly CurrentUser _currentUser;
        private readonly EmailService _email;

        public SettingsApiController(
            ApplicationDbContext context,
            UserManager<ApplicationUser> users,
            CurrencyService currency,
            UserSetupService setup,
            CurrentUser currentUser,
            EmailService email)
        {
            _context = context;
            _users = users;
            _currency = currency;
            _setup = setup;
            _currentUser = currentUser;
            _email = email;
        }

        [HttpGet("settings")]
        public async Task<ActionResult<SettingsResponse>> Get()
        {
            var user = await _users.GetUserAsync(User);

            if (user == null)
                return Unauthorized();

            return Map(user, await LoadAsync());
        }

        [HttpPut("settings")]
        public async Task<IActionResult> Update(SettingsRequest request)
        {
            var user = await _users.GetUserAsync(User);

            if (user == null)
                return Unauthorized();

            var form = new SettingsViewModel
            {
                FullName = request.FullName?.Trim() ?? string.Empty,
                ReportingCurrency = request.ReportingCurrency,
                DateFormat = request.DateFormat,
                FinancialYearStartMonth = request.FinancialYearStartMonth,
                DefaultDashboardPeriod = request.DefaultDashboardPeriod,
                BudgetWarningPercent = request.BudgetWarningPercent,
                BudgetLimitPercent = request.BudgetLimitPercent,
                Theme = request.Theme,
                BillReminderDays = request.BillReminderDays,
                EmailReminders = request.EmailReminders,
                ShowArchivedAccounts = request.ShowArchivedAccounts,
                DefaultAccountId = request.DefaultAccountId
            };

            Valid(form);

            // The same checks the website's settings page makes.
            if (!DateFormats.All.Contains(form.DateFormat))
                ModelState.AddModelError(nameof(form.DateFormat), "Pick one of the date formats.");

            if (form.BudgetWarningPercent >= form.BudgetLimitPercent)
                ModelState.AddModelError(nameof(form.BudgetWarningPercent), "The warning must come before the limit.");

            if (form.DefaultAccountId != null &&
                !await _context.Accounts.AnyAsync(a => a.Id == form.DefaultAccountId && !a.IsArchived))
            {
                ModelState.AddModelError(nameof(form.DefaultAccountId), "Pick one of your active accounts.");
            }

            if (!ModelState.IsValid)
                return ValidationProblem(ModelState);

            var settings = await LoadAsync();
            var currencyChanged = settings.ReportingCurrency != form.ReportingCurrency;

            settings.ReportingCurrency = form.ReportingCurrency;
            settings.DateFormat = form.DateFormat;
            settings.FinancialYearStartMonth = form.FinancialYearStartMonth;
            settings.DefaultDashboardPeriod = form.DefaultDashboardPeriod;
            settings.BudgetWarningPercent = form.BudgetWarningPercent;
            settings.BudgetLimitPercent = form.BudgetLimitPercent;
            settings.Theme = form.Theme;
            settings.BillReminderDays = form.BillReminderDays;
            settings.EmailReminders = form.EmailReminders && _email.IsEnabled;
            settings.ShowArchivedAccounts = form.ShowArchivedAccounts;
            settings.DefaultAccountId = form.DefaultAccountId;

            // Older apps send no tips setting: it stays as it was.
            if (request.TipsEnabled is { } tips)
                settings.TipsEnabled = tips;

            if (request.HideAmounts is { } hide)
                settings.HideAmounts = hide;

            await _context.SaveChangesAsync();

            if (user.FullName != form.FullName)
            {
                user.FullName = form.FullName;
                await _users.UpdateAsync(user);
            }

            var message = "Your settings were saved.";

            if (currencyChanged)
            {
                await _currency.RefreshSnapshotsAsync(form.ReportingCurrency, onlyMissing: false);

                message += $" Every transaction was converted again to {form.ReportingCurrency}, " +
                           "each at the rate recorded for its own date.";
            }

            return Ok(new SettingsSaved(Map(user, settings), message));
        }

        /// <summary>The hide-amounts switch (the eye) on its own; the settings as they now stand.</summary>
        [HttpPut("settings/hide-amounts")]
        public async Task<SettingsResponse> HideAmounts(HideAmountsRequest request)
        {
            var settings = await LoadAsync();
            settings.HideAmounts = request.Hidden;
            await _context.SaveChangesAsync();

            var user = await _users.GetUserAsync(User);

            return Map(user!, settings);
        }

        /// <summary>Everything the person has recorded, as the website's zip of CSV files.</summary>
        [HttpGet("settings/export")]
        public async Task<IActionResult> Export([FromServices] DataExportService export) =>
            File(await export.ZipAsync(), "application/zip", $"myfinances-{UserPreferences.Today:yyyy-MM-dd}.zip");

        /// <summary>What the website's bell lists.</summary>
        [HttpGet("reminders")]
        public async Task<List<ReminderResponse>> Reminders([FromServices] ReminderService reminders) =>
            (await reminders.ListAsync()).Select(Map).ToList();

        /// <summary>
        /// Closes the account for good: the ledger, every record, the
        /// receipts and the sign-in. A password account must give its
        /// password, as on the website.
        /// </summary>
        [HttpPost("me/close")]
        public async Task<IActionResult> Close(CloseAccountRequest request, [FromServices] ReceiptStorage receipts)
        {
            var user = await _users.GetUserAsync(User);

            if (user == null)
                return Unauthorized();

            if (await _users.HasPasswordAsync(user) && !await _users.CheckPasswordAsync(user, request.Password ?? string.Empty))
                return Failure("That password is not right.", StatusCodes.Status422UnprocessableEntity, ApiErrorCodes.WrongPassword);

            var userId = user.Id;

            await _context.InTransactionAsync(async () =>
            {
                await _setup.ClearLedgerAsync(userId);

                var result = await _users.DeleteAsync(user);

                if (!result.Succeeded)
                    throw new InvalidOperationException("The account could not be closed.");

                return result;
            });

            receipts.DeleteAll(userId);

            return NoContent();
        }

        private async Task<UserSettings> LoadAsync()
        {
            var settings = await _context.UserSettings.FirstOrDefaultAsync();

            if (settings != null)
                return settings;

            await _setup.EnsureSetUpAsync(_currentUser.RequiredUserId);

            return await _context.UserSettings.FirstAsync();
        }

        private SettingsResponse Map(ApplicationUser user, UserSettings s) => new(
            user.FullName,
            user.Email ?? string.Empty,
            s.ReportingCurrency,
            s.DateFormat,
            s.FinancialYearStartMonth,
            s.DefaultDashboardPeriod,
            s.BudgetWarningPercent,
            s.BudgetLimitPercent,
            s.Theme,
            s.BillReminderDays,
            s.EmailReminders,
            _email.IsEnabled,
            s.ShowArchivedAccounts,
            s.DefaultAccountId,
            DateFormats.All,
            s.LedgerStartDate,
            s.TipsEnabled,
            s.HideAmounts);

        /// <summary>The website links each reminder to a page; the app wants the record.</summary>
        private static ReminderResponse Map(Reminder r)
        {
            var parts = r.Url.Trim('/').Split('/');
            string? kind = parts.Length > 0 ? parts[0].ToLowerInvariant() : null;
            int? id = parts.Length == 3 && int.TryParse(parts[2], out var n) ? n : null;

            return new ReminderResponse(
                // The same record at the same level is the same reminder,
                // even as its figures move; a bill going from due to
                // overdue is a new one.
                $"{r.Url}|{r.Level}",
                (ReminderLevelCode)(int)r.Level,
                r.Title,
                r.Detail,
                kind,
                id);
        }
    }
}
