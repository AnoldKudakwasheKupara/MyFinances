using MyFinances.Mobile.Pages;
using MyFinances.Mobile.Services;

namespace MyFinances.Mobile;

/// <summary>
/// The app's frame. Tabs along the bottom for what people use every day
/// (home, transactions, budgets, reports); everything else the website
/// has is one tap away under More. Other screens open on top of a tab,
/// with a back arrow.
/// </summary>
public partial class AppShell : Shell
{
	/// <summary>Pages reached from others rather than from a tab.</summary>
	public static class Routes
	{
		public const string Account = "account";
		public const string AccountForm = "account-form";
		public const string Accounts = "accounts";
		public const string Transaction = "transaction";
		public const string TransactionForm = "transaction-form";
		public const string QuickAdd = "quick-add";
		public const string Budget = "budget";
		public const string Goals = "goals";
		public const string Goal = "goal";
		public const string Debts = "debts";
		public const string Debt = "debt";
		public const string Bills = "bills";
		public const string Bill = "bill";
		public const string Holdings = "holdings";
		public const string Settings = "settings";
		public const string Categories = "categories";
		public const string ExchangeRates = "exchange-rates";
		public const string Reminders = "reminders";
		public const string CloseAccount = "close-account";
		public const string Start = "starting-position";
	}

	/// <summary>The tabs' own routes, for "//transactions?…" and the like.</summary>
	public static class Tabs
	{
		public const string Home = "dashboard";
		public const string Transactions = "transactions";
		public const string Budgets = "budgets";
		public const string Reports = "reports";
		public const string More = "more";
	}

	static AppShell()
	{
		// Sections that live under More.
		Routing.RegisterRoute(Routes.Accounts, typeof(AccountsPage));
		Routing.RegisterRoute(Routes.Goals, typeof(GoalsPage));
		Routing.RegisterRoute(Routes.Debts, typeof(DebtsPage));
		Routing.RegisterRoute(Routes.Bills, typeof(BillsPage));
		Routing.RegisterRoute(Routes.Holdings, typeof(HoldingsPage));
		Routing.RegisterRoute(Routes.Settings, typeof(SettingsPage));
		Routing.RegisterRoute(Routes.Start, typeof(StartingPositionPage));

		Routing.RegisterRoute(Routes.Account, typeof(AccountPage));
		Routing.RegisterRoute(Routes.AccountForm, typeof(AccountFormPage));
		Routing.RegisterRoute(Routes.Transaction, typeof(TransactionPage));
		Routing.RegisterRoute(Routes.TransactionForm, typeof(TransactionFormPage));
		Routing.RegisterRoute(Routes.QuickAdd, typeof(QuickAddPage));
		Routing.RegisterRoute(MonthPlanRoutes.Month, typeof(MonthPlanPage));
		Routing.RegisterRoute(MonthPlanRoutes.Form, typeof(PlanFormPage));
		Routing.RegisterRoute(PlanRoutes.Budget, typeof(BudgetPage));
		Routing.RegisterRoute(PlanRoutes.BudgetForm, typeof(BudgetFormPage));
		Routing.RegisterRoute(PlanRoutes.Goal, typeof(GoalPage));
		Routing.RegisterRoute(PlanRoutes.GoalForm, typeof(GoalFormPage));
		Routing.RegisterRoute(PlanRoutes.GoalContribution, typeof(GoalContributionPage));
		Routing.RegisterRoute(ReportsPage.Route, typeof(ReportPage));
		Routing.RegisterRoute(DebtRoutes.Debt, typeof(DebtPage));
		Routing.RegisterRoute(DebtRoutes.Form, typeof(DebtFormPage));
		Routing.RegisterRoute(DebtRoutes.Payment, typeof(DebtPaymentPage));
		Routing.RegisterRoute(BillRoutes.Bill, typeof(BillPage));
		Routing.RegisterRoute(BillRoutes.Form, typeof(BillFormPage));
		Routing.RegisterRoute(BillRoutes.Payment, typeof(BillPaymentPage));
		Routing.RegisterRoute(HoldingsRoutes.Holding, typeof(HoldingPage));
		Routing.RegisterRoute(HoldingsRoutes.HoldingForm, typeof(HoldingFormPage));
		Routing.RegisterRoute(PeopleRoutes.People, typeof(PeoplePage));
		Routing.RegisterRoute(PeopleRoutes.Person, typeof(PersonPage));
		Routing.RegisterRoute(ProjectsRoutes.Projects, typeof(ProjectsPage));
		Routing.RegisterRoute(ProjectsRoutes.Project, typeof(ProjectPage));
		Routing.RegisterRoute(ProjectsRoutes.ProjectForm, typeof(ProjectFormPage));
		Routing.RegisterRoute(PayerRoutes.Payers, typeof(PayersPage));
		Routing.RegisterRoute(PayerRoutes.Form, typeof(PayerFormPage));
		Routing.RegisterRoute(HouseholdRoutes.Household, typeof(HouseholdPage));
		Routing.RegisterRoute(HouseholdRoutes.Form, typeof(MemberFormPage));
		Routing.RegisterRoute(HoldingsRoutes.Categories, typeof(CategoriesPage));
		Routing.RegisterRoute(HoldingsRoutes.CategoryForm, typeof(CategoryFormPage));
		Routing.RegisterRoute(HoldingsRoutes.ExchangeRates, typeof(ExchangeRatesPage));
		Routing.RegisterRoute(HoldingsRoutes.ExchangeRateForm, typeof(ExchangeRateFormPage));
		Routing.RegisterRoute(Routes.Reminders, typeof(RemindersPage));
		Routing.RegisterRoute(Routes.CloseAccount, typeof(CloseAccountPage));
		Routing.RegisterRoute(ReviewRoutes.Watch, typeof(WatchPage));
		Routing.RegisterRoute(ReviewRoutes.WatchSettings, typeof(WatchSettingsPage));
		Routing.RegisterRoute(ReviewRoutes.Month, typeof(MonthReviewPage));
		Routing.RegisterRoute(ReviewRoutes.Year, typeof(YearReviewPage));
		Routing.RegisterRoute(RecurringRoutes.List, typeof(RecurringPage));
		Routing.RegisterRoute(RecurringRoutes.Form, typeof(RecurringFormPage));
		Routing.RegisterRoute(RecurringRoutes.Confirm, typeof(RecurringConfirmPage));
		Routing.RegisterRoute(ImportRoutes.Imports, typeof(ImportsPage));
		Routing.RegisterRoute(ImportRoutes.Review, typeof(ImportReviewPage));
		Routing.RegisterRoute(ImportRoutes.Row, typeof(ImportRowPage));
		Routing.RegisterRoute(ImportRoutes.Rules, typeof(RulesPage));
		Routing.RegisterRoute(SharingRoutes.Sharing, typeof(SharingPage));
		Routing.RegisterRoute(SharingRoutes.Shared, typeof(SharedHouseholdPage));
		Routing.RegisterRoute(SharingRoutes.Insights, typeof(InsightsPage));

		foreach (var (route, page) in SettingsRoutes.All)
			Routing.RegisterRoute(route, page);
	}

	public AppShell(DashboardPage dashboard, TransactionsPage transactions, IServiceProvider services)
	{
		InitializeComponent();

		Items.Add(new TabBar
		{
			Items =
			{
				Tab("Home", Tabs.Home, Icons.Dashboard, dashboard),
				Tab("Activity", Tabs.Transactions, Icons.Transactions, transactions),
				Tab("Budgets", Tabs.Budgets, Icons.Budgets, services.GetRequiredService<BudgetsPage>()),
				Tab("Reports", Tabs.Reports, Icons.Reports, services.GetRequiredService<ReportsPage>()),
				Tab("More", Tabs.More, Icons.Bars, services.GetRequiredService<MorePage>())
			}
		});
	}

	private static Tab Tab(string title, string route, string icon, Page page)
	{
		if (string.IsNullOrEmpty(page.Title))
			page.Title = title;

		return new Tab
		{
			Title = title,
			Route = route,
			Icon = new FontImageSource { FontFamily = "FA", Glyph = icon, Size = 20 },
			Items = { new ShellContent { Content = page, Route = route + "-page" } }
		};
	}
}
