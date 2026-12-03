using Microsoft.Maui.Graphics.Platform;

namespace MyFinances.Mobile.Services;

/// <summary>A receipt chosen on the phone, ready to queue.</summary>
public sealed record ReceiptPick(byte[] Bytes, string FileName);

/// <summary>
/// Getting a receipt from the camera or the phone's files. Photos are
/// scaled down and saved as JPEG, so they stay well under the
/// website's 5 MB limit and send quickly on a slow connection.
/// </summary>
public static class Receipts
{
	public const long MaxBytes = 5 * 1024 * 1024;
	private const float LongestSide = 1600;

	private static readonly string[] Allowed = [".pdf", ".jpg", ".jpeg", ".png", ".webp"];

	public static async Task<(ReceiptPick? Pick, string? Problem)> TakePhotoAsync()
	{
		if (!MediaPicker.Default.IsCaptureSupported)
			return (null, "This phone has no camera the app can use. Choose a file instead.");

		if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
			return (null, "MyFinances needs the camera to photograph receipts. You can allow it in the phone's settings.");

		var photo = await MediaPicker.Default.CapturePhotoAsync();

		// Named by when it was taken, rather than the camera's random name.
		return photo == null ? (null, null) : await ShrinkAsync(photo, $"Receipt {DateTime.Now:yyyy-MM-dd HHmm}.jpg");
	}

	public static async Task<(ReceiptPick? Pick, string? Problem)> PickFileAsync()
	{
		var file = await FilePicker.Default.PickAsync(new PickOptions
		{
			PickerTitle = "Choose a receipt",
			FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
			{
				[DevicePlatform.Android] = ["image/jpeg", "image/png", "image/webp", "application/pdf"]
			})
		});

		if (file == null)
			return (null, null);

		var extension = Path.GetExtension(file.FileName).ToLowerInvariant();

		if (!Allowed.Contains(extension))
			return (null, "Receipts can be a PDF, JPG, PNG or WebP file.");

		if (extension == ".pdf")
		{
			await using var stream = await file.OpenReadAsync();
			using var memory = new MemoryStream();
			await stream.CopyToAsync(memory);

			return memory.Length > MaxBytes
				? (null, "Receipts can be up to 5 MB.")
				: (new ReceiptPick(memory.ToArray(), file.FileName), null);
		}

		return await ShrinkAsync(file);
	}

	private static async Task<(ReceiptPick?, string?)> ShrinkAsync(FileResult file, string? name = null)
	{
		await using var stream = await file.OpenReadAsync();

		var image = PlatformImage.FromStream(stream);

		if (image.Width > LongestSide || image.Height > LongestSide)
			image = image.Downsize(LongestSide, disposeOriginal: true);

		using var output = new MemoryStream();
		await image.SaveAsync(output, ImageFormat.Jpeg, 0.8f);
		image.Dispose();

		name ??= Path.ChangeExtension(file.FileName, ".jpg");

		return output.Length > MaxBytes
			? (null, "That photo is too large even after shrinking it. Try again closer up.")
			: (new ReceiptPick(output.ToArray(), name), null);
	}
}
