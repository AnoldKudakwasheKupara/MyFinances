using Android.App;
using Android.Content;
using Android.Content.PM;
using MyFinances.Contracts;

namespace MyFinances.Mobile;

/// <summary>
/// Catches the website sending the browser back to the app
/// (myfinances://signin?code=…) after signing in with Google and the
/// like, and hands the address to the sign-in page that is waiting.
/// </summary>
[Activity(NoHistory = true, LaunchMode = LaunchMode.SingleTop, Exported = true)]
[IntentFilter([Intent.ActionView],
	Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
	DataScheme = AppSignIn.CallbackScheme,
	DataHost = "signin")]
public sealed class SignInCallbackActivity : WebAuthenticatorCallbackActivity
{
}
