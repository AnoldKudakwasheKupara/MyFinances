using System.Security.Cryptography;
using MyFinances.Mobile.Pages;

namespace MyFinances.Mobile.Services;

/// <summary>
/// The app lock: off until turned on in Settings → Security. When on,
/// the app asks for a PIN of 4 to 6 digits (or a fingerprint or face,
/// if the person allows it) when it opens and after more than a minute
/// away. Only a salted PBKDF2 hash of the PIN is kept, in Android's
/// encrypted storage. Five wrong PINs in a row mean a wait of 30
/// seconds, doubling with each further wrong one; the count survives
/// closing the app. While the lock is on, the app's window is marked
/// secure, so the recent-apps screen shows no balances.
/// </summary>
public static class AppLock
{
	private const string OnKey = "app_lock_on";
	private const string BiometricsKey = "app_lock_biometrics";
	private const string FailuresKey = "app_lock_failures";
	private const string WaitUntilKey = "app_lock_wait_until";
	private const string PinKey = "app_lock_pin";

	private const int Iterations = 100_000;
	private const int FreeTries = 5;
	private static readonly TimeSpan Away = TimeSpan.FromSeconds(60);
	private static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(30);
	private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

	private static bool _unlockedThisRun;
	private static DateTime? _backgroundAt;
	private static TaskCompletionSource? _open;
	private static LockPage? _showing;
	private static int? _pinLength;

	/// <summary>Whether the person turned the lock on.</summary>
	public static bool IsOn => Preferences.Get(OnKey, false);

	/// <summary>
	/// Whether to show the lock now: it is on, and the app hasn't been
	/// unlocked since it started or was away for more than a minute
	/// (see <see cref="WentToBackground"/>). Read it when the app comes
	/// back; a shorter absence is forgiven there and then.
	/// </summary>
	public static bool ShouldLock
	{
		get
		{
			if (!IsOn)
				return false;

			if (!_unlockedThisRun)
				return true;

			if (_backgroundAt is not { } since)
				return false;

			if (DateTime.UtcNow - since > Away)
				return true;

			_backgroundAt = null;
			return false;
		}
	}

	/// <summary>Call when the app goes into the background (App.OnSleep).</summary>
	public static void WentToBackground() => _backgroundAt ??= DateTime.UtcNow;

	/// <summary>Whether to offer a fingerprint or face, as the person chose.</summary>
	public static bool UseBiometrics
	{
		get => Preferences.Get(BiometricsKey, false) && CanUseBiometrics;
		set => Preferences.Set(BiometricsKey, value);
	}

	/// <summary>Whether this phone has a fingerprint or face set up that the app can ask for.</summary>
	public static bool CanUseBiometrics
	{
		get
		{
#if ANDROID
			return BiometricUnlock.CanUse;
#else
			return false;
#endif
		}
	}

	/// <summary>
	/// Shows the lock over whatever is open and completes once it is
	/// unlocked (or the person signed out from it). Calling it again
	/// while it shows returns the same wait; there is never more than one.
	/// </summary>
	public static Task ShowAsync()
	{
		if (_open != null)
		{
			_showing?.OfferBiometrics();
			return _open.Task;
		}

		var open = _open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

		MainThread.BeginInvokeOnMainThread(async () =>
		{
			try
			{
				// At start the window may still be getting its first page.
				Page? root = null;

				for (var i = 0; i < 50 && (root = Root()) == null; i++)
					await Task.Delay(100);

				if (root == null || !IsOn)
				{
					Finish();
					return;
				}

				_showing = new LockPage(LockPage.Purpose.Unlock, Done);
				await root.Navigation.PushModalAsync(_showing, false);
			}
			catch (Exception)
			{
				// Never leave the app stuck behind a lock that didn't open.
				Finish();
			}
		});

		return open.Task;

		async void Done(bool unlocked)
		{
			if (_showing is { } page)
			{
				try
				{
					if (unlocked && page.Navigation.ModalStack.Contains(page))
						await page.Navigation.PopModalAsync(false);
				}
				catch (Exception)
				{
					// The page went with the window (signed out).
				}
			}

			Finish();
		}
	}

	private static void Finish()
	{
		_showing = null;
		var open = _open;
		_open = null;
		open?.TrySetResult();
	}

	private static Page? Root() =>
		Application.Current?.Windows.FirstOrDefault()?.Page is { Handler: not null } page ? page : null;

	/// <summary>On sign-out: the lock goes off and the PIN is forgotten.</summary>
	public static void Reset()
	{
		Preferences.Remove(OnKey);
		Preferences.Remove(BiometricsKey);
		Preferences.Remove(FailuresKey);
		Preferences.Remove(WaitUntilKey);
		SecureStorage.Default.Remove(PinKey);

		_pinLength = null;
		_unlockedThisRun = false;
		_backgroundAt = null;

		MainThread.BeginInvokeOnMainThread(() => ProtectWindow());
		Finish();
	}

	// ---------- Turning it on and off (Settings → Security) ----------

	/// <summary>Asks for a new PIN twice and turns the lock on. False when the person backed out.</summary>
	public static async Task<bool> TurnOnAsync(INavigation navigation)
	{
		if (await PinSetupPage.ChooseAsync(navigation) is not { } pin)
			return false;

		await StorePinAsync(pin);

		Preferences.Set(OnKey, true);
		_unlockedThisRun = true;
		_backgroundAt = null;
		ProtectWindow();
		return true;
	}

	/// <summary>Asks for the PIN, then turns the lock off.</summary>
	public static async Task<bool> TurnOffAsync(INavigation navigation)
	{
		if (!await ConfirmAsync(navigation))
			return false;

		Reset();
		_unlockedThisRun = true;
		return true;
	}

	/// <summary>Asks for the PIN, then for a new one twice.</summary>
	public static async Task<bool> ChangePinAsync(INavigation navigation)
	{
		if (!await ConfirmAsync(navigation) || await PinSetupPage.ChooseAsync(navigation) is not { } pin)
			return false;

		await StorePinAsync(pin);
		return true;
	}

	/// <summary>The PIN (or fingerprint) again, before changing the lock.</summary>
	private static Task<bool> ConfirmAsync(INavigation navigation)
	{
		var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		LockPage? page = null;

		page = new LockPage(LockPage.Purpose.Confirm, async ok =>
		{
			try
			{
				if (navigation.ModalStack.Contains(page))
					await navigation.PopModalAsync(false);
			}
			finally
			{
				answer.TrySetResult(ok);
			}
		});

		_ = navigation.PushModalAsync(page, false);
		return answer.Task;
	}

	// ---------- The PIN ----------

	public enum PinCheck
	{
		Right,
		Wrong,
		Wait
	}

	/// <summary>How many digits the PIN has, so the lock can check it as soon as they are in.</summary>
	public static async Task<int> PinLengthAsync()
	{
		if (_pinLength is { } known)
			return known;

		var stored = await StoredAsync();
		_pinLength = stored?.Length ?? 6;
		return _pinLength.Value;
	}

	/// <summary>How long until another PIN may be tried; zero when one may now.</summary>
	public static TimeSpan WaitLeft
	{
		get
		{
			var until = new DateTime(Preferences.Get(WaitUntilKey, 0L), DateTimeKind.Utc);
			var left = until - DateTime.UtcNow;

			// A clock put back can't make the wait longer than the longest.
			return left <= TimeSpan.Zero ? TimeSpan.Zero : left > LongestWait ? LongestWait : left;
		}
	}

	public static async Task<PinCheck> CheckPinAsync(string pin)
	{
		if (WaitLeft > TimeSpan.Zero)
			return PinCheck.Wait;

		var stored = await StoredAsync();
		var right = stored != null && await Task.Run(() =>
			CryptographicOperations.FixedTimeEquals(Hash(pin, stored.Salt, stored.Iterations), stored.Hash));

		if (right)
		{
			Preferences.Remove(FailuresKey);
			Preferences.Remove(WaitUntilKey);
			return PinCheck.Right;
		}

		var failures = Preferences.Get(FailuresKey, 0) + 1;
		Preferences.Set(FailuresKey, failures);

		if (failures < FreeTries)
			return PinCheck.Wrong;

		// 30 s after the fifth, then 1 min, 2 min… up to an hour.
		var wait = TimeSpan.FromSeconds(Math.Min(FirstWait.TotalSeconds * Math.Pow(2, failures - FreeTries), LongestWait.TotalSeconds));
		Preferences.Set(WaitUntilKey, (DateTime.UtcNow + wait).Ticks);
		return PinCheck.Wait;
	}

	/// <summary>Wrong PINs before the next wait.</summary>
	public static int TriesLeft => Math.Max(0, FreeTries - Preferences.Get(FailuresKey, 0));

	/// <summary>The lock was opened: with the PIN or a fingerprint.</summary>
	internal static void Unlocked()
	{
		_unlockedThisRun = true;
		_backgroundAt = null;
	}

	/// <summary>Asks for a fingerprint or face. False when it wasn't given or isn't possible.</summary>
	public static async Task<bool> BiometricAsync(string title)
	{
#if ANDROID
		if (!CanUseBiometrics)
			return false;

		var ok = await BiometricUnlock.AuthenticateAsync(title, "Use PIN");

		if (ok)
		{
			Preferences.Remove(FailuresKey);
			Preferences.Remove(WaitUntilKey);
		}

		return ok;
#else
		await Task.CompletedTask;
		return false;
#endif
	}

	private static async Task StorePinAsync(string pin)
	{
		var salt = RandomNumberGenerator.GetBytes(16);
		var hash = await Task.Run(() => Hash(pin, salt, Iterations));

		await SecureStorage.Default.SetAsync(PinKey,
			$"1:{pin.Length}:{Iterations}:{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}");

		_pinLength = pin.Length;
		Preferences.Remove(FailuresKey);
		Preferences.Remove(WaitUntilKey);
	}

	private static byte[] Hash(string pin, byte[] salt, int iterations) =>
		Rfc2898DeriveBytes.Pbkdf2(pin, salt, iterations, HashAlgorithmName.SHA256, 32);

	private sealed record StoredPin(int Length, int Iterations, byte[] Salt, byte[] Hash);

	private static async Task<StoredPin?> StoredAsync()
	{
		try
		{
			var parts = (await SecureStorage.Default.GetAsync(PinKey))?.Split(':');

			if (parts is not ["1", var length, var iterations, var salt, var hash])
				return null;

			return new StoredPin(int.Parse(length), int.Parse(iterations), Convert.FromBase64String(salt), Convert.FromBase64String(hash));
		}
		catch (Exception)
		{
			// Encrypted storage lost its key (a restored phone): only signing out opens it.
			return null;
		}
	}

	// ---------- The recent-apps screen ----------

#if ANDROID
	/// <summary>
	/// While the lock is on, the window is marked secure: the recent-apps
	/// screen shows it blank and screenshots of it are refused. Called by
	/// MainActivity.OnCreate and whenever the lock is turned on or off.
	/// </summary>
	public static void ProtectWindow(Android.App.Activity? activity = null)
	{
		activity ??= Platform.CurrentActivity;

		if (activity?.Window is not { } window)
			return;

		if (IsOn)
			window.SetFlags(Android.Views.WindowManagerFlags.Secure, Android.Views.WindowManagerFlags.Secure);
		else
			window.ClearFlags(Android.Views.WindowManagerFlags.Secure);

		if (OperatingSystem.IsAndroidVersionAtLeast(33))
			activity.SetRecentsScreenshotEnabled(!IsOn);
	}
#else
	public static void ProtectWindow() { }
#endif
}
