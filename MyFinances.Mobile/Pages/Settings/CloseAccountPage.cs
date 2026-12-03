using MyFinances.Contracts;
using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>
/// Closing the account, as on the website: the password, then
/// everything goes, on the server and on this phone. Needs a connection;
/// it is never queued.
/// </summary>
public sealed class CloseAccountPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly Reminders _reminders;

	private readonly Notice _notice = new();
	private readonly Entry _password = new() { IsPassword = true, Placeholder = "Your password" };
	private readonly Button _close = new() { Text = "Close my account for good" };

	public CloseAccountPage(ApiClient api, Reminders reminders)
	{
		_api = api;
		_reminders = reminders;

		Title = "Close your account";

		_close.BackgroundColor = Palette.Expense;
		_close.TextColor = Colors.White;
		_close.Clicked += async (_, _) => await CloseAsync();

		var cancel = new Button { Text = "Keep my account", Style = Parts.Style("LightButton") };
		cancel.Clicked += async (_, _) => await Shell.Current.GoToAsync("..");

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = new Thickness(16, 16, 16, 32),
				Spacing = 16,
				Children =
				{
					_notice,
					new Border
					{
						Style = Parts.Style("Card"),
						Content = new VerticalStackLayout
						{
							Spacing = 12,
							Children =
							{
								new Label { Text = "This can't be undone", Style = Parts.Style("PanelTitle"), TextColor = Palette.Expense },
								new Label
								{
									Text = "Your accounts, transactions, receipts, budgets, goals, debts, bills, assets and settings are deleted, " +
										"and you can no longer sign in. Download your data first from Settings if you want to keep a copy.",
									Style = Parts.Style("Secondary")
								},
								Parts.Field("Password", _password, "If you signed up with Google, GitHub, Facebook or X and never set a password, leave this empty.")
							}
						}
					},
					_close,
					cancel
				}
			}
		};
	}

	private async Task CloseAsync()
	{
		if (!await DisplayAlertAsync("Close your account?", "Everything you've recorded is deleted for good.", "Close it", "Cancel"))
			return;

		_close.IsEnabled = false;
		_notice.Hide();

		try
		{
			await _api.SendAsync(HttpMethod.Post, "me/close", new CloseAccountRequest { Password = _password.Text });

			_reminders.Stop();
			await ((App)Application.Current!).SignOutAsync();
		}
		catch (OfflineException)
		{
			_notice.Show("Closing your account needs a connection.");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
		finally
		{
			_close.IsEnabled = true;
		}
	}
}
