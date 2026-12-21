using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;
using MyFinances.ViewModels;

namespace MyFinances.Controllers
{
    public class TransactionsController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly LedgerService _ledger;
        private readonly TransactionSearch _search;
        private readonly CategoryService _categories;
        private readonly UserPreferences _preferences;
        private readonly ReceiptStorage _receipts;
        private readonly CurrentUser _currentUser;
        private readonly HouseholdService _household;
        private readonly ArrangementService _arrangements;
        private readonly PlanService _plans;
        private readonly DrawdownService _drawdowns;
        private readonly PeopleService _people;
        private readonly HistoryService _history;

        public TransactionsController(
            ApplicationDbContext context,
            LedgerService ledger,
            TransactionSearch search,
            CategoryService categories,
            UserPreferences preferences,
            ReceiptStorage receipts,
            CurrentUser currentUser,
            HouseholdService household,
            ArrangementService arrangements,
            PlanService plans,
            DrawdownService drawdowns,
            PeopleService people,
            HistoryService history)
        {
            _history = history;
            _people = people;
            _plans = plans;
            _drawdowns = drawdowns;
            _household = household;
            _arrangements = arrangements;
            _context = context;
            _ledger = ledger;
            _search = search;
            _categories = categories;
            _preferences = preferences;
            _receipts = receipts;
            _currentUser = currentUser;
        }

        public async Task<IActionResult> Index([FromQuery] TransactionFilter filter)
        {
            if (filter.From != null && filter.To != null && filter.From > filter.To)
                (filter.From, filter.To) = (filter.To, filter.From);

            var settings = await _preferences.GetAsync();
            var totals = await _search.TotalsAsync(filter, settings.ReportingCurrency);

            return View(new TransactionsIndexViewModel
            {
                Filter = filter,
                Results = await _search.PageAsync(filter),
                Accounts = await _context.Accounts.Where(a => !a.IsAutomatic).AsNoTracking().OrderBy(a => a.IsArchived).ThenBy(a => a.Name).ToListAsync(),
                Categories = await _context.Categories.AsNoTracking().OrderBy(c => c.Kind).ThenBy(c => c.Name).ToListAsync(),
                ReportingCurrency = settings.ReportingCurrency,
                TotalIn = totals.In,
                TotalOut = totals.Out,
                Unconverted = totals.Unconverted,
                HasAccounts = await _context.Accounts.AnyAsync(),
                UnassignedCount = await _context.Transactions.CountAsync(t => t.Account!.IsAutomatic),
                CounterpartyName = filter.CounterpartyId == null ? null
                    : await _context.Counterparties.Where(c => c.Id == filter.CounterpartyId).Select(c => c.Name).FirstOrDefaultAsync(),
                Members = await _household.ListAsync(),
                Projects = await _context.Projects.AsNoTracking().OrderBy(p => p.Status == ProjectStatus.Done).ThenBy(p => p.Name).ToListAsync()
            });
        }

        /// <summary>Moves every entry on the old hidden "No account" to one real account.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MoveUnassigned(int accountId)
        {
            var account = await _context.Accounts.FirstOrDefaultAsync(a => a.Id == accountId && !a.IsAutomatic);

            if (account == null || account.IsArchived)
            {
                TempData["FlashError"] = "Pick one of your active accounts to move them to.";
                return RedirectToAction(nameof(Index));
            }

            var entries = await _context.Transactions.Where(t => t.Account!.IsAutomatic).ToListAsync();

            if (entries.Count == 0)
            {
                TempData["Flash"] = "Every entry already has an account.";
                return RedirectToAction(nameof(Index));
            }

            // Nothing is converted, so the entries must already be in the account's currency.
            if (entries.Any(t => t.Currency != account.Currency))
            {
                TempData["FlashError"] = $"{account.Name} is in {account.Currency}, but some of these entries are in another currency. Pick an account in the same currency, or move those one at a time.";
                return RedirectToAction(nameof(Index));
            }

            // They were recorded before the account was opened: it starts from the first of them.
            var first = entries.Min(t => t.Date);

            if (first < account.OpeningDate)
                account.OpeningDate = first;

            foreach (var t in entries)
                t.AccountId = account.Id;

            await _context.SaveChangesAsync();

            TempData["Flash"] = $"Moved {entries.Count} {(entries.Count == 1 ? "entry" : "entries")} to {account.Name}.";

            return RedirectToAction(nameof(Index));
        }

        [ShowAmounts]
        public async Task<IActionResult> Export([FromQuery] TransactionFilter filter)
        {
            var bytes = await _search.CsvAsync(filter);

            return File(bytes, "text/csv", $"transactions-{UserPreferences.Today:yyyy-MM-dd}.csv");
        }

        public async Task<IActionResult> Details(int id)
        {
            var transaction = await _context.Transactions
                .AsNoTracking()
                .Include(t => t.Account)
                .Include(t => t.ToAccount)
                .Include(t => t.Category)
                .Include(t => t.Party)
                .Include(t => t.Spender)
                .Include(t => t.Project)
                .FirstOrDefaultAsync(t => t.Id == id);

            if (transaction == null)
                return NotFound();

            if (transaction.Type == TransactionType.Expense)
            {
                // This page shows its own cover block, so the flash need not repeat it.
                TempData.Remove("CoverFor");
                ViewData["Cover"] = await _drawdowns.OfferAsync(id, null, UserPreferences.Today);
                ViewData["Covers"] = await _drawdowns.ForTransactionAsync(id);
            }

            ViewData["History"] = await _history.GetAsync(id);

            return View(transaction);
        }

        /// <summary>
        /// Records what covered an entry's extra: another line, the emergency
        /// fund, a goal or next month's plan; "leave it over" records nothing.
        /// Pick is "Line:12", "EmergencyFund", "Goal:5", "NextCycle" or "LeaveOver".
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Cover(int transactionId, string? pick, decimal? amount, string? reason, string? returnUrl = null)
        {
            var parts = (pick ?? "").Split(':', 2);
            var request = new Contracts.CoverRequest { TransactionId = transactionId, Amount = amount, Reason = reason };

            if (!Enum.TryParse<Contracts.CoverChoice>(parts[0], out var choice))
            {
                TempData["FlashError"] = "Pick where the extra came from.";
                TempData["CoverFor"] = transactionId;
            }
            else
            {
                request.Choice = choice;

                if (parts.Length == 2 && int.TryParse(parts[1], out var id))
                {
                    if (choice == Contracts.CoverChoice.Line)
                        request.LineId = id;
                    else
                        request.GoalId = id;
                }

                var (result, _) = await _drawdowns.CoverAsync(request, UserPreferences.Today);
                TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

                if (!result.Succeeded)
                    TempData["CoverFor"] = transactionId;
            }

            return Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl!) : RedirectToAction(nameof(Details), new { id = transactionId });
        }

        public async Task<IActionResult> Create(TransactionType type = TransactionType.Expense, int? accountId = null, string? counterparty = null)
        {
            // DebtOut is Lend and DebtIn is Borrow here: they become a debt to or from a person.
            var settings = await _preferences.GetAsync();

            var form = new TransactionFormViewModel
            {
                Type = type,
                Counterparty = string.IsNullOrWhiteSpace(counterparty) ? null : counterparty.Trim(),
                LendCurrency = settings.ReportingCurrency,
                AccountId = accountId ?? settings.DefaultAccountId ?? 0,
                // A new expense is the account holder's until someone else is picked.
                SpenderId = (await _household.AccountHolderAsync(save: true)).Id
            };

            await FillAsync(form);

            return View("Form", form);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(ReceiptStorage.MaxBytes + 1024 * 1024)]
        public async Task<IActionResult> Create(TransactionFormViewModel form, string? next = null)
        {
            Tidy(form);

            if (!ModelState.IsValid)
                return View("Form", await FillAsync(form));

            if (form.IsLendOrBorrow)
            {
                var (lent, note, partyId) = await _people.LendAsync(form.ToLendRequest());

                if (!lent.Succeeded)
                {
                    ModelState.AddModelError(string.Empty, lent.Message!);
                    return View("Form", await FillAsync(form));
                }

                TempData["Flash"] = note == null ? lent.Message : $"{lent.Message} {note}";

                return next == "another"
                    ? RedirectToAction(nameof(Create), new { type = form.Type })
                    : RedirectToAction("Details", "People", new { id = partyId });
            }

            var result = await _ledger.CreateAsync(form.ToInput(), form.Receipt);

            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, result.Error!);
                return View("Form", await FillAsync(form));
            }

            var flash = $"{form.Type.Text()} of {Money.Format(result.Transaction!.Amount, result.Transaction.Currency)} recorded.";

            // What it did to the plan: the line beyond plan, and the days it delays the first goal.
            if (result.Transaction.Type == TransactionType.Expense &&
                await _drawdowns.EffectAsync(result.Transaction.Id, null, UserPreferences.Today) is { Status: PlanLineStatus.Stretch or PlanLineStatus.Over, Text: { } effect } full)
            {
                flash += " " + effect;

                // Past the line's limit: the next page asks what covered the extra.
                if (full.Cover is { Extra: > 0 })
                    TempData["CoverFor"] = result.Transaction.Id;
            }

            TempData["Flash"] = flash;
            TempData["UndoFor"] = result.Transaction.Id;

            // The same person paid again and again with no loan open: "Was this a gift or a loan?"
            if (await _people.AskAsync(result.Transaction.Id, null) is not null)
                TempData["GiftOrLoanFor"] = result.Transaction.Id;

            return next == "another"
                ? RedirectToAction(nameof(Create), new { type = form.Type, accountId = form.AccountId })
                : RedirectToAction(nameof(Index));
        }

        public async Task<IActionResult> Edit(int id)
        {
            var t = await _context.Transactions.AsNoTracking().Include(x => x.Party).Include(x => x.Spender).FirstOrDefaultAsync(x => x.Id == id);

            if (t == null)
                return NotFound();

            if (t.IsLinked)
            {
                TempData["FlashError"] = LedgerService.LinkedMessage(t);
                return RedirectToAction(nameof(Details), new { id });
            }

            var form = new TransactionFormViewModel
            {
                Id = t.Id,
                Type = t.Type,
                Date = t.Date,
                Description = t.Description,
                Amount = t.Amount,
                AccountId = t.AccountId,
                ToAccountId = t.ToAccountId,
                ToAmount = t.ToAmount,
                IncomeCategoryId = t.Type == TransactionType.Income ? t.CategoryId : null,
                ExpenseCategoryId = t.Type == TransactionType.Expense ? t.CategoryId : null,
                Counterparty = t.Party?.Name,
                SpenderId = t.Type == TransactionType.Expense ? t.SpenderId : null,
                ProjectId = t.ProjectId,
                Intent = t.Type == TransactionType.Expense ? t.Intent : null,
                OutsideArrangement = t.OutsideArrangement == true,
                Notes = t.Notes,
                ExistingReceiptName = t.ReceiptFileName
            };

            return View("Form", await FillAsync(form, t));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(ReceiptStorage.MaxBytes + 1024 * 1024)]
        public async Task<IActionResult> Edit(int id, TransactionFormViewModel form)
        {
            form.Id = id;
            Tidy(form);

            var existing = await _context.Transactions.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);

            if (existing == null)
                return NotFound();

            form.ExistingReceiptName = existing.ReceiptFileName;

            if (!ModelState.IsValid)
                return View("Form", await FillAsync(form, existing));

            var result = await _ledger.UpdateAsync(id, form.ToInput(), form.Receipt, form.RemoveReceipt);

            if (!result.Found)
                return NotFound();

            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, result.Message!);
                return View("Form", await FillAsync(form, existing));
            }

            TempData["Flash"] = result.Message;
            TempData["UndoFor"] = id;

            return RedirectToAction(nameof(Details), new { id });
        }

        /// <summary>
        /// Takes back the last save for a short while: a new entry is
        /// removed, an edit is put back as it was.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Undo(int id, [FromServices] HistoryService history)
        {
            var (result, deleted) = await history.UndoAsync(id);

            if (!result.Found)
                return NotFound();

            TempData[result.Succeeded ? "Flash" : "FlashError"] = result.Message;

            return deleted ? RedirectToAction(nameof(Index)) : RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var result = await _ledger.DeleteAsync(id);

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

        /// <summary>
        /// Hands over a receipt only after loading its transaction
        /// through the user's own records, so nobody can fetch another
        /// person's file by guessing an id.
        /// </summary>
        public async Task<IActionResult> Receipt(int id)
        {
            var t = await _context.Transactions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);

            if (t?.ReceiptPath == null)
                return NotFound();

            var stream = _receipts.Open(_currentUser.RequiredUserId, t.ReceiptPath);

            if (stream == null)
                return NotFound();

            Response.Headers["X-Content-Type-Options"] = "nosniff";

            return File(stream, t.ReceiptContentType ?? "application/octet-stream", t.ReceiptFileName ?? t.ReceiptPath);
        }

        /// <summary>Ignore checks on fields the chosen type does not use.</summary>
        private void Tidy(TransactionFormViewModel form)
        {
            if (form.Type != TransactionType.Transfer)
            {
                ModelState.Remove(nameof(form.ToAmount));
                ModelState.Remove(nameof(form.ToAccountId));
                form.ToAmount = null;
            }

            if (form.IsLendOrBorrow)
            {
                // A loan needs a person and an amount; the rest is optional.
                ModelState.Remove(nameof(form.Description));
                ModelState.Remove(nameof(form.AccountId));

                if (string.IsNullOrWhiteSpace(form.Counterparty))
                    ModelState.AddModelError(nameof(form.Counterparty), form.Type == TransactionType.DebtOut ? "Say who you lent it to." : "Say who you borrowed it from.");

                return;
            }

            ModelState.Remove(nameof(form.LendCurrency));

            if (form.Type is not (TransactionType.Income or TransactionType.Expense or TransactionType.Transfer))
                ModelState.AddModelError(nameof(form.Type), "Pick income, expense, transfer, lend or borrow.");
        }

        private async Task<TransactionFormViewModel> FillAsync(TransactionFormViewModel form, Transaction? existing = null)
        {
            var keep = new[] { existing?.AccountId ?? 0, existing?.ToAccountId ?? 0 };

            form.ReportingCurrency = (await _preferences.GetAsync()).ReportingCurrency;

            var since = UserPreferences.Today.AddDays(-90);
            form.CategoryUse = await _context.Transactions
                .Where(t => t.CategoryId != null && t.Date >= since)
                .GroupBy(t => t.CategoryId!.Value)
                .Select(g => new { g.Key, N = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.N);

            form.Accounts = await _context.Accounts.Where(a => !a.IsAutomatic)
                .AsNoTracking()
                .Where(a => !a.IsAutomatic)
                .Where(a => !a.IsArchived || keep.Contains(a.Id))
                .OrderBy(a => a.Name)
                .ToListAsync();

            form.IncomeCategories = await _categories.ActiveAsync(CategoryKind.Income, existing?.CategoryId);
            form.ExpenseCategories = await _categories.ActiveAsync(CategoryKind.Expense, existing?.CategoryId);

            form.CounterpartyNames = await _context.Counterparties
                .AsNoTracking()
                .Where(c => c.IsActive)
                .OrderByDescending(c => _context.Transactions.Count(t => t.CounterpartyId == c.Id))
                .ThenBy(c => c.Name)
                .Select(c => c.Name)
                .Take(500)
                .ToListAsync();

            form.Members = (await _household.ListAsync())
                .Where(m => m.IsActive || m.Id == existing?.SpenderId || m.Id == form.SpenderId)
                .ToList();

            // Projects still going, and the one the entry has.
            var keepProject = existing?.ProjectId ?? form.ProjectId;
            form.Projects = await _context.Projects
                .AsNoTracking()
                .Where(p => p.Status != ProjectStatus.Done || p.Id == keepProject)
                .OrderBy(p => p.Name)
                .ToListAsync();

            form.IntentByCategory = await LedgerService.IntentsByCategoryAsync(_context);

            var settings = await _preferences.GetAsync();
            form.LendCurrency ??= settings.ReportingCurrency;

            // Who still owes you, for the note shown before lending again.
            foreach (var p in (await _people.ListAsync()).People)
            {
                var owed = p.Amounts.Where(a => a.OwedToMe > 0)
                    .Select(a => MyFinances.Contracts.People.StillOwes(p.Name, Money.Format(a.OwedToMe, a.Currency)))
                    .ToList();

                if (owed.Count > 0)
                    form.StillOwes[MyFinances.Contracts.Counterparties.Normalize(p.Name)] = owed;
            }

            var arrangements = await _arrangements.AllAsync(UserPreferences.Today);

            if (arrangements.Count > 0)
            {
                var names = await _context.Counterparties.AsNoTracking()
                    .Where(c => arrangements.Keys.Contains(c.Id))
                    .ToDictionaryAsync(c => c.Id, c => c.Name);

                form.Arrangements = arrangements
                    .Where(a => names.ContainsKey(a.Key))
                    .ToDictionary(
                        a => MyFinances.Contracts.Counterparties.Normalize(names[a.Key]),
                        a => new ArrangementHint(names[a.Key], a.Value.Currency.ToString(), a.Value.ThisPeriod.Left, a.Value.Summary, a.Value.ThisPeriod.Label));
            }

            return form;
        }
    }
}
