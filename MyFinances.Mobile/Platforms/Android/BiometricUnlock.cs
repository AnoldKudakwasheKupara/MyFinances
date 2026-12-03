using AndroidX.Biometric;
using AndroidX.Core.Content;
using AndroidX.Fragment.App;

namespace MyFinances.Mobile;

/// <summary>
/// Android's own fingerprint and face sheet (AndroidX BiometricPrompt),
/// for the app lock. Weak biometrics are allowed (most phones' face
/// unlock is "weak"): the lock keeps a glance at the screen away, and
/// nothing is decrypted with it. The PIN is always the way round it.
/// </summary>
internal static class BiometricUnlock
{
	private const int Allowed = BiometricManager.Authenticators.BiometricWeak;

	public static bool CanUse
	{
		get
		{
			try
			{
				var context = Platform.CurrentActivity ?? Android.App.Application.Context;
				return BiometricManager.From(context).CanAuthenticate(Allowed) == BiometricManager.BiometricSuccess;
			}
			catch (Exception)
			{
				return false;
			}
		}
	}

	/// <summary>True once a fingerprint or face is accepted; false when cancelled, failed for good, or impossible.</summary>
	public static Task<bool> AuthenticateAsync(string title, string usePin)
	{
		var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

		if (Platform.CurrentActivity is not FragmentActivity activity || activity.IsFinishing)
		{
			answer.TrySetResult(false);
			return answer.Task;
		}

		try
		{
			var prompt = new BiometricPrompt(activity, ContextCompat.GetMainExecutor(activity)!, new Callback(answer));

			var info = new BiometricPrompt.PromptInfo.Builder()
				.SetTitle(title)
				.SetNegativeButtonText(usePin)
				.SetAllowedAuthenticators(Allowed)
				.SetConfirmationRequired(false)
				.Build();

			prompt.Authenticate(info);
		}
		catch (Exception)
		{
			answer.TrySetResult(false);
		}

		return answer.Task;
	}

	private sealed class Callback(TaskCompletionSource<bool> answer) : BiometricPrompt.AuthenticationCallback
	{
		public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult result) =>
			answer.TrySetResult(true);

		// Cancelled, "Use PIN", too many tries, no fingerprint: the PIN pad is there.
		public override void OnAuthenticationError(int errorCode, Java.Lang.ICharSequence errString) =>
			answer.TrySetResult(false);

		// One finger not recognised: the sheet stays open for another try.
		public override void OnAuthenticationFailed()
		{
		}
	}
}
