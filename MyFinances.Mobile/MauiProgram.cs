using Microsoft.Extensions.Logging;
using MyFinances.Mobile.Pages;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();

		builder
			.UseMauiApp<App>()
			// Long-press the app icon: "Add expense" opens quick add.
			.ConfigureEssentials(essentials => essentials
				.AddAppAction(App.QuickAddAction, "Add expense", "Record money you spent")
				.OnAppAction(App.OnAppAction))
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("Montserrat-Regular.ttf", "Montserrat");
				fonts.AddFont("Montserrat-SemiBold.ttf", "MontserratSemiBold");
				fonts.AddFont("Montserrat-Bold.ttf", "MontserratBold");
				fonts.AddFont("FontAwesomeSolid.ttf", "FA");
			});

		builder.Services.AddSingleton<Session>();
		builder.Services.AddSingleton<Cache>();
		builder.Services.AddSingleton<DataStore>();
		builder.Services.AddSingleton(services => ApiClient.Create(services.GetRequiredService<Session>()));
		builder.Services.AddSingleton<SyncService>();
		builder.Services.AddSingleton<Changes>();
		builder.Services.AddSingleton<Reminders>();
		builder.Services.AddSingleton<Updater>();
		builder.Services.AddSingleton<Onboarding>();
#if ANDROID
		builder.Services.AddSingleton<INotifier, AndroidNotifier>();
#endif

		builder.Services.AddTransient<SignInPage>();
		builder.Services.AddTransient<DashboardViewModel>();
		builder.Services.AddTransient<DashboardPage>();
		builder.Services.AddTransient<AccountsPage>();
		builder.Services.AddTransient<AccountPage>();
		builder.Services.AddTransient<AccountFormPage>();
		builder.Services.AddTransient<TransactionsPage>();
		builder.Services.AddTransient<TransactionPage>();
		builder.Services.AddTransient<TransactionFormPage>();
		builder.Services.AddTransient<MonthPlanPage>();
		builder.Services.AddTransient<PlanFormPage>();
		builder.Services.AddTransient<BudgetsPage>();
		builder.Services.AddTransient<BudgetPage>();
		builder.Services.AddTransient<BudgetFormPage>();
		builder.Services.AddTransient<GoalsPage>();
		builder.Services.AddTransient<GoalPage>();
		builder.Services.AddTransient<GoalFormPage>();
		builder.Services.AddTransient<GoalContributionPage>();
		builder.Services.AddTransient<HoldingsPage>();
		builder.Services.AddTransient<HoldingPage>();
		builder.Services.AddTransient<HoldingFormPage>();
		builder.Services.AddTransient<PayersPage>();
		builder.Services.AddTransient<PayerFormPage>();
		builder.Services.AddTransient<HouseholdPage>();
		builder.Services.AddTransient<MemberFormPage>();
		builder.Services.AddTransient<CategoriesPage>();
		builder.Services.AddTransient<CategoryFormPage>();
		builder.Services.AddTransient<ExchangeRatesPage>();
		builder.Services.AddTransient<ExchangeRateFormPage>();
		builder.Services.AddTransient<DebtsPage>();
		builder.Services.AddTransient<PeoplePage>();
		builder.Services.AddTransient<ProjectsPage>();
		builder.Services.AddTransient<ProjectPage>();
		builder.Services.AddTransient<ProjectFormPage>();
		builder.Services.AddTransient<PersonPage>();
		builder.Services.AddTransient<DebtPage>();
		builder.Services.AddTransient<DebtFormPage>();
		builder.Services.AddTransient<DebtPaymentPage>();
		builder.Services.AddTransient<BillsPage>();
		builder.Services.AddTransient<BillPage>();
		builder.Services.AddTransient<BillFormPage>();
		builder.Services.AddTransient<BillPaymentPage>();
		builder.Services.AddTransient<RecurringPage>();
		builder.Services.AddTransient<RecurringFormPage>();
		builder.Services.AddTransient<RecurringConfirmPage>();
		builder.Services.AddTransient<ImportsPage>();
		builder.Services.AddTransient<ImportReviewPage>();
		builder.Services.AddTransient<ImportRowPage>();
		builder.Services.AddTransient<RulesPage>();
		builder.Services.AddTransient<SharingPage>();
		builder.Services.AddTransient<SharedHouseholdPage>();
		builder.Services.AddTransient<InsightsPage>();
		builder.Services.AddTransient<ReportsPage>();
		builder.Services.AddTransient<ReportPage>();
		builder.Services.AddTransient<SettingsPage>();
		builder.Services.AddTransient<MorePage>();
		builder.Services.AddTransient<ProfileSettingsPage>();
		builder.Services.AddTransient<MoneySettingsPage>();
		builder.Services.AddTransient<BudgetsSettingsPage>();
		builder.Services.AddTransient<NotificationsSettingsPage>();
		builder.Services.AddTransient<SecuritySettingsPage>();
		builder.Services.AddTransient<AppearanceSettingsPage>();
		builder.Services.AddTransient<DataSettingsPage>();
		builder.Services.AddTransient<QuickAddPage>();
		builder.Services.AddTransient<OnboardingPage>();
		builder.Services.AddTransient<RemindersPage>();
		builder.Services.AddTransient<CloseAccountPage>();
		builder.Services.AddTransient<StartingPositionPage>();
		builder.Services.AddTransient<WatchPage>();
		builder.Services.AddTransient<WatchSettingsPage>();
		builder.Services.AddTransient<MonthReviewPage>();
		builder.Services.AddTransient<YearReviewPage>();
		builder.Services.AddTransient<AppShell>();

#if DEBUG
		builder.Logging.AddDebug();
#endif

#if ANDROID
		// Fields sit in the website's bordered boxes, so Android's own
		// underline beneath the text is taken away.
		Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("NoUnderline", (handler, _) =>
			handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent));
		Microsoft.Maui.Handlers.EditorHandler.Mapper.AppendToMapping("NoUnderline", (handler, _) =>
			handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent));
		Microsoft.Maui.Handlers.PickerHandler.Mapper.AppendToMapping("NoUnderline", (handler, _) =>
			handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent));
		Microsoft.Maui.Handlers.DatePickerHandler.Mapper.AppendToMapping("NoUnderline", (handler, _) =>
			handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent));
#endif

		return builder.Build();
	}
}
