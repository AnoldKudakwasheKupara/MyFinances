using MyFinances.Mobile.Services;
using MyFinances.Mobile.ViewModels;

namespace MyFinances.Mobile.Pages;

/// <summary>Everything recorded, as the website's download; and closing the account.</summary>
public sealed class DataSettingsPage : ContentPage
{
	private readonly ApiClient _api;
	private readonly Notice _notice = new();
	private readonly SettingRow _download;

	public DataSettingsPage(ApiClient api)
	{
		_api = api;

		Title = "Your data";

		_download = new SettingRow("Download my data", DownloadAsync, Icons.Download,
			"Everything you've recorded, as CSV files in a zip, the same download the website gives.");

		var close = new SettingRow("Close my account", () => Shell.Current.GoToAsync(AppShell.Routes.CloseAccount), Icons.UserXmark,
			"Deletes your accounts, transactions, receipts and everything else for good.", Palette.Expense);

		Kit.AddInfo(this, "Your data is yours: download a copy whenever you like. Closing your account deletes it all, on the website and on this phone.");

		Content = SettingsParts.Screen(
			_notice,
			SettingsParts.Group(null, _download),
			SettingsParts.Group(null, close));
	}

	private async Task DownloadAsync()
	{
		_notice.Hide();
		_download.Value = "Preparing…";

		try
		{
			var file = await _api.DownloadAsync("settings/export");
			var path = Path.Combine(FileSystem.CacheDirectory, file.FileName);

			await File.WriteAllBytesAsync(path, file.Bytes);
			await Share.Default.RequestAsync(new ShareFileRequest("Your MyFinances data", new ShareFile(path, file.ContentType)));
		}
		catch (OfflineException)
		{
			_notice.Show("The download needs a connection.");
		}
		catch (ApiException ex)
		{
			_notice.Show(ex.Message, Icons.Warning);
		}
		finally
		{
			_download.Value = null;
		}
	}
}
