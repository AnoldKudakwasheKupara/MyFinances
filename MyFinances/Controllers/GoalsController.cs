using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Controllers
{
    public class GoalsController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly GoalService _goals;
        private readonly UserPreferences _preferences;
        private readonly SavingsService _savings;
        private readonly DrawdownService _drawdowns;
        private readonly BillService _bills;
        private readonly PlanService _plans;

        public GoalsController(ApplicationDbContext context, GoalService goals, UserPreferences preferences, SavingsService savings, BillService bills, PlanService plans, DrawdownService drawdowns)
        {
            _drawdowns = drawdowns;
            _context = context;
            _goals = goals;
            _preferences = preferences;
            _savings = savings;
            _bills = bills;
            _plans = plans;
        }

        /// <summary>The Save view: saving rate, saved so far, the goals in order with their dates, and what waits.</summary>
        public async Task<IActionResult> Index() => View(new SavingsViewModel
        {
            Summary = await _savings.SummaryAsync(UserPreferences.Today),
            Accounts = await _context.Accounts.Where(a => !a.IsAutomatic).AsNoTracking().Where(a => !a.IsArchived).OrderBy(a => a.Name).ToListAsync()
        });

        public async Task<IActionResult> Details(int id)
        {
            var progress = (await _goals.ListAsync()).FirstOrDefault(g => g.Goal.Id == id);

            if (progress == null)
                return NotFound();

            return View(await DetailsModelAsync(progress));
        }

        public async Task<IActionResult> Create(string? idea = null, GoalKind? kind = null, string? template = null)
        {
            var settings = await _preferences.GetAsync();
            var pick = GoalFormViewModel.Ideas.FirstOrDefault(i => i.Example == idea);
            var from = Contracts.Savings.Templates.FirstOrDefault(t => t.Key == template);

            if (from != null)
                kind = GoalKind.SinkingFund;
            else if (pick.Icon == "shield-check" && kind == null)
                kind = GoalKind.Emergency;

            var form = new GoalFormViewModel
            {
                Currency = settings.ReportingCurrency,
                Name = from?.Name ?? (pick.Example is null or "Something else" ? string.Empty : pick.Example),
                Icon = from?.Icon ?? pick.Icon ?? (kind == GoalKind.Emergency ? "shield-check" : "piggy-bank"),
                Kind = kind ?? GoalKind.Standard,
                CoverMonths = kind == GoalKind.Emergency ? Contracts.Savings.DefaultCoverMonths : null,
                DueDate = kind == GoalKind.SinkingFund ? Periods.Advance(UserPreferences.Today, from?.Frequency ?? Frequency.Yearly) : null,
                Description = from?.Hint
            };

            if (form.Kind == GoalKind.Emergency)
            {
                var (essentials, currency) = await _plans.EssentialsAsync(UserPreferences.Today);
                form.Currency = currency;
                form.TargetAmount = GoalMath.EmergencyTarget(form.CoverMonths ?? Contracts.Savings.DefaultCoverMonths, essentials);
            }

            return View("Form", await FillAsync(form));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> Create(GoalFormViewModel form) => SaveAsync(null, form);

        public async Task<IActionResult> Edit(int id)
        {
            var g = await _context.SavingsGoals.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);

            if (g == null)
                return NotFound();

            return View("Form", await FillAsync(new GoalFormViewModel
            {
                Id = g.Id,
                Name = g.Name,
                Description = g.Description,
                TargetAmount = g.TargetAmount,
                Currency = g.Currency,
                TargetDate = g.TargetDate,
                AccountId = g.AccountId,
                Status = g.Status,
                Icon = g.Icon,
                Kind = g.Kind,
                DueDate = g.DueDate,
                CoverMonths = g.CoverMonths
            }));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> Edit(int id, GoalFormViewModel form) => SaveAsync(id, form);

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Contribute(int id, [Bind(Prefix = "Form")] ContributionFormViewModel form)
        {
            if (!ModelState.IsValid)
            {
                var progress = (await _goals.ListAsync()).FirstOrDefault(g => g.Goal.Id == id);
                return progress == null ? NotFound() : View(nameof(Details), await DetailsModelAsync(progress, form));
            }

            var result = await _goals.ContributeAsync(id, form);

            if (!result.Found)
                return NotFound();

            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, result.Message!);
                var progress = (await _goals.ListAsync()).First(g => g.Goal.Id == id);
                return View(nameof(Details), await DetailsModelAsync(progress, form));
            }

            TempData["Flash"] = result.Message;

            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveContribution(int id, int contributionId)
        {
            var result = await _goals.RemoveContributionAsync(id, contributionId);

            if (!result.Found)
                return NotFound();

            TempData["Flash"] = result.Message;

            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var result = await _goals.DeleteAsync(id);

            if (!result.Found)
                return NotFound();

            if (!result.Succeeded)
            {
                TempData["FlashError"] = result.Message;
                return RedirectToAction(nameof(Details), new { id });
            }

            TempData["Flash"] = result.Message;

            return RedirectToAction(nameof(Index));
        }

        // ---------- Order, pause, review ----------

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Move(int id, bool up)
        {
            var result = await _goals.MoveAsync(id, up);

            if (!result.Found)
                return NotFound();

            TempData["Flash"] = result.Message;
            return Redirect(Url.Action(nameof(Index)) + "#goals");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Pause(int id, bool pause = true, string? back = null)
        {
            var result = await _goals.PauseAsync(id, pause);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;
            return back == "index" ? Redirect(Url.Action(nameof(Index)) + "#goals") : RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Reviewed(int id, string? back = null)
        {
            var result = await _goals.MarkReviewedAsync(id, UserPreferences.Today);

            if (!result.Found)
                return NotFound();

            TempData["Flash"] = result.Message;
            return back == "index" ? RedirectToAction(nameof(Index)) : RedirectToAction(nameof(Details), new { id });
        }

        // ---------- Pay yourself first ----------

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Payday(int id, [Bind(Prefix = "Payday")] PaydayFormViewModel form)
        {
            var (result, _) = await _goals.SetUpPaydayAsync(id, new Contracts.PaydayTransferRequest
            {
                Amount = form.Amount,
                FromAccountId = form.FromAccountId,
                NextDueDate = form.NextDueDate,
                Frequency = form.Frequency
            });

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;
            return RedirectToAction(nameof(Details), new { id });
        }

        /// <summary>One tap: the payday transfer due now is recorded, moving the money towards its goal.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ConfirmTransfer(int billId)
        {
            var bill = await _context.Bills.AsNoTracking().FirstOrDefaultAsync(b => b.Id == billId && b.GoalId != null);

            if (bill == null)
                return NotFound();

            var result = await _bills.PayAsync(billId, new BillPaymentFormViewModel
            {
                PaidDate = UserPreferences.Today < bill.NextDueDate ? UserPreferences.Today : bill.NextDueDate,
                Amount = bill.Amount
            });

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;
            return RedirectToAction(nameof(Index));
        }

        // ---------- Extra income ----------

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Allocate(AllocationFormViewModel form)
        {
            var (result, _) = await _savings.AllocateAsync(new Contracts.IncomeAllocationRequest
            {
                GoalId = form.GoalId,
                Amount = form.Amount,
                FromAccountId = form.FromAccountId
            }, UserPreferences.Today);

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;
            return Redirect(Url.Action(nameof(Index)) + "#extra");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UndoAllocation(int id)
        {
            var result = await _savings.UndoAllocationAsync(id, UserPreferences.Today);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;
            return Redirect(Url.Action(nameof(Index)) + "#extra");
        }

        /// <summary>Places extra income in several places at once, from the suggested split.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Split(List<Contracts.SplitPartRequest> parts, int? fromAccountId)
        {
            var result = await _savings.SplitAsync(new Contracts.SplitRequest
            {
                Parts = parts ?? new(),
                FromAccountId = fromAccountId
            }, UserPreferences.Today);

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;
            return Redirect(Url.Action(nameof(Index)) + "#extra");
        }

        // ---------- What if I saved more? ----------

        /// <summary>The effect of saving more a month; changes nothing.</summary>
        [HttpGet]
        public async Task<IActionResult> WhatIf(decimal extra) =>
            Json(await _savings.WhatIfAsync(extra, UserPreferences.Today));

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ApplyWhatIf(decimal extra)
        {
            var (result, _) = await _savings.ApplyWhatIfAsync(extra, UserPreferences.Today);

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;
            return Redirect(Url.Action(nameof(Index)) + "#what-if");
        }

        private async Task<IActionResult> SaveAsync(int? id, GoalFormViewModel form)
        {
            form.Id = id;

            if (!ModelState.IsValid)
                return View("Form", await FillAsync(form));

            var result = await _goals.SaveAsync(id, form);

            if (!result.Found)
                return NotFound();

            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, result.Message!);
                return View("Form", await FillAsync(form));
            }

            TempData["Flash"] = result.Message;

            return RedirectToAction(nameof(Details), new { id = form.Id });
        }

        private async Task<GoalFormViewModel> FillAsync(GoalFormViewModel form)
        {
            form.Accounts = await _context.Accounts.Where(a => !a.IsAutomatic).AsNoTracking()
                .Where(a => !a.IsArchived || a.Id == form.AccountId)
                .OrderBy(a => a.Name)
                .ToListAsync();

            (form.Essentials, form.EssentialsCurrency) = await _plans.EssentialsAsync(UserPreferences.Today);

            return form;
        }

        private async Task<GoalDetailsViewModel> DetailsModelAsync(GoalProgress progress, ContributionFormViewModel? form = null)
        {
            var today = UserPreferences.Today;
            var goal = (await _savings.GoalsAsync(today)).FirstOrDefault(g => g.Id == progress.Goal.Id);
            var bill = await _context.Bills.AsNoTracking().Include(b => b.Account).FirstOrDefaultAsync(b => b.GoalId == progress.Goal.Id);
            var settings = await _preferences.GetAsync();

            return new GoalDetailsViewModel
            {
                Progress = progress,
                Timeline = goal?.Timeline,
                MonthlySetAside = goal?.MonthlySetAside,
                NeedsReview = goal?.NeedsReview ?? false,
                MonthsOfCover = goal?.MonthsOfCover,
                Drawdowns = await _drawdowns.ForGoalAsync(progress.Goal.Id),
                PaydayBill = bill,
                TargetChanges = await _context.GoalTargetChanges.AsNoTracking()
                    .Where(c => c.GoalId == progress.Goal.Id)
                    .OrderByDescending(c => c.ChangedOn).ThenByDescending(c => c.Id)
                    .ToListAsync(),
                Payday = new PaydayFormViewModel
                {
                    Amount = bill?.Amount ?? 0,
                    FromAccountId = bill?.AccountId ?? settings.DefaultAccountId,
                    NextDueDate = bill?.NextDueDate ?? today,
                    Frequency = bill?.Frequency ?? Frequency.Monthly
                },
                FromAccounts = await _context.Accounts.Where(a => !a.IsAutomatic).AsNoTracking()
                    .Where(a => !a.IsArchived && a.Currency == progress.Goal.Currency && a.Id != progress.Goal.AccountId)
                    .OrderBy(a => a.Name)
                    .ToListAsync(),
                Contributions = await ContributionsAsync(progress.Goal.Id),
                Form = form ?? new ContributionFormViewModel(),
                Accounts = await _context.Accounts.Where(a => !a.IsAutomatic).AsNoTracking()
                    .Where(a => !a.IsArchived && a.Currency == progress.Goal.Currency && a.Id != progress.Goal.AccountId)
                    .OrderBy(a => a.Name)
                    .ToListAsync()
            };
        }

        private Task<List<GoalContribution>> ContributionsAsync(int goalId) =>
            _context.GoalContributions.AsNoTracking()
                .Include(c => c.Transactions).ThenInclude(t => t.Account)
                .Include(c => c.Transactions).ThenInclude(t => t.ToAccount)
                .Where(c => c.GoalId == goalId)
                .OrderByDescending(c => c.Date)
                .ThenByDescending(c => c.Id)
                .ToListAsync();
    }
}
