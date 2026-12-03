using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using MyFinances.Contracts;
using MyFinances.Data;

namespace MyFinances.Controllers.Api
{
    /// <summary>
    /// Signing in to the app with Google, GitHub, Facebook or X.
    ///
    /// The app opens <c>auth/external/{provider}</c> in the phone's
    /// browser with the SHA-256 of a secret it keeps. The website sends
    /// the browser to the provider and back, finds the account linked
    /// to that login, and hands the browser back to the app
    /// (myfinances://signin) with a code good for five minutes. The app
    /// trades code and secret for tokens at <c>auth/external/token</c>;
    /// another app that caught the code has no secret to go with it.
    ///
    /// Only accounts already linked to the provider sign in here, as on
    /// the website. Someone new opens their account on the website
    /// first, and two-factor sign-in still asks for its code.
    /// </summary>
    [Route(ApiRoutes.Root + "/auth")]
    [AllowAnonymous]
    public class ExternalSignInApiController : ApiControllerBase
    {
        private const string ChallengeItem = "app_challenge";
        private static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(5);

        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ITimeLimitedDataProtector _codes;
        private readonly ILogger<ExternalSignInApiController> _logger;

        public ExternalSignInApiController(
            SignInManager<ApplicationUser> signInManager,
            UserManager<ApplicationUser> userManager,
            IDataProtectionProvider protection,
            ILogger<ExternalSignInApiController> logger)
        {
            _signInManager = signInManager;
            _userManager = userManager;
            _codes = Protector(protection);
            _logger = logger;
        }

        /// <summary>The providers the website has keys for, so the app shows the same buttons.</summary>
        [HttpGet("providers")]
        public async Task<IReadOnlyList<ExternalProviderResponse>> Providers() =>
            (await _signInManager.GetExternalAuthenticationSchemesAsync())
                .Select(s => new ExternalProviderResponse(s.Name, s.DisplayName ?? s.Name))
                .ToList();

        /// <summary>Opened in the phone's browser: off to the provider.</summary>
        [HttpGet("external/{provider}")]
        public async Task<IActionResult> Start(string provider, string? challenge)
        {
            if (string.IsNullOrWhiteSpace(challenge) || challenge.Length is < 43 or > 128)
                return BackToApp(error: "Update the app and try again.");

            var schemes = await _signInManager.GetExternalAuthenticationSchemesAsync();

            if (!schemes.Any(s => s.Name == provider))
                return BackToApp(error: "That sign-in isn't offered any more.");

            var properties = _signInManager.ConfigureExternalAuthenticationProperties(
                provider, Url.Action(nameof(Callback)));

            properties.Items[ChallengeItem] = challenge;

            return Challenge(properties, provider);
        }

        /// <summary>Back from the provider: find the account and return to the app.</summary>
        [HttpGet("external/callback")]
        public async Task<IActionResult> Callback(string? remoteError = null)
        {
            if (remoteError != null)
                return BackToApp(error: "The sign-in was cancelled or refused.");

            var info = await _signInManager.GetExternalLoginInfoAsync();

            // The browser's short-lived cookie from the trip; the app gets tokens instead.
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

            if (info == null ||
                info.AuthenticationProperties?.Items.TryGetValue(ChallengeItem, out var challenge) != true ||
                string.IsNullOrEmpty(challenge))
            {
                return BackToApp(error: "The sign-in took too long or was interrupted. Try again.");
            }

            var provider = info.ProviderDisplayName ?? info.LoginProvider;
            var user = await _userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey);

            if (user == null)
            {
                return BackToApp(error:
                    $"No MyFinances account is linked to that {provider} login. Sign in once on the website " +
                    $"with {provider} to open one, or link {provider} under My profile → External logins.");
            }

            if (await Refusal(user) is { } refusal)
                return BackToApp(error: refusal);

            var code = IssueCode(_codes, user.Id, await _userManager.GetSecurityStampAsync(user), challenge);

            _logger.LogInformation("User {UserId} signed in to the app with {Provider}.", user.Id, info.LoginProvider);

            return BackToApp(code: code);
        }

        /// <summary>The app's code and secret (and two-factor code) for a token pair.</summary>
        [HttpPost("external/token")]
        [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
        public async Task<IActionResult> Token(ExternalTokenRequest request)
        {
            Code? code;

            try
            {
                code = JsonSerializer.Deserialize<Code>(_codes.Unprotect(request.Code));
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException)
            {
                code = null;
            }

            if (code == null || !Matches(code.Challenge, request.Verifier) ||
                await _userManager.FindByIdAsync(code.UserId.ToString()) is not { } user ||
                await _userManager.GetSecurityStampAsync(user) != code.Stamp)
            {
                return Failure("That sign-in has expired. Try again.",
                    StatusCodes.Status401Unauthorized, ApiErrorCodes.WrongPassword);
            }

            if (await Refusal(user) is { } refusal)
            {
                return Failure(refusal, StatusCodes.Status401Unauthorized,
                    await _userManager.IsLockedOutAsync(user) ? ApiErrorCodes.LockedOut : ApiErrorCodes.NotAllowed);
            }

            if (await _userManager.GetTwoFactorEnabledAsync(user))
            {
                if (string.IsNullOrWhiteSpace(request.TwoFactorCode))
                {
                    return Failure("Enter the code from your authenticator app.",
                        StatusCodes.Status401Unauthorized, ApiErrorCodes.TwoFactorRequired);
                }

                var twoFactor = request.TwoFactorCode.Replace(" ", string.Empty).Replace("-", string.Empty);

                if (!await _userManager.VerifyTwoFactorTokenAsync(
                        user, _userManager.Options.Tokens.AuthenticatorTokenProvider, twoFactor))
                {
                    await _userManager.AccessFailedAsync(user);

                    return await _userManager.IsLockedOutAsync(user)
                        ? Failure("Too many wrong attempts. Try again in 15 minutes.",
                            StatusCodes.Status401Unauthorized, ApiErrorCodes.LockedOut)
                        : Failure("That code is not right, or it has expired.",
                            StatusCodes.Status401Unauthorized, ApiErrorCodes.TwoFactorRequired);
                }

                await _userManager.ResetAccessFailedCountAsync(user);
            }

            var principal = await _signInManager.CreateUserPrincipalAsync(user);

            return SignIn(principal, IdentityConstants.BearerScheme);
        }

        /// <summary>Why this account may not sign in now, as the sign-in page would say it.</summary>
        private async Task<string?> Refusal(ApplicationUser user)
        {
            if (await _userManager.IsLockedOutAsync(user))
                return "Too many wrong attempts. Try again in 15 minutes.";

            if (!await _signInManager.CanSignInAsync(user))
                return "Confirm your email address before signing in. The link is in the email we sent.";

            return null;
        }

        /// <summary>The verifier's SHA-256, base64url without padding, against the challenge.</summary>
        private static bool Matches(string challenge, string verifier)
        {
            if (string.IsNullOrEmpty(verifier))
                return false;

            var hash = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

            return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash), Encoding.ASCII.GetBytes(challenge));
        }

        private RedirectResult BackToApp(string? code = null, string? error = null)
        {
            var query = new Dictionary<string, string?>();

            if (code != null)
                query["code"] = code;

            if (error != null)
                query["error"] = error;

            return Redirect(QueryHelpers.AddQueryString(AppSignIn.Callback, query));
        }

        /// <summary>The one-off code the browser carries back to the app (public for the tests).</summary>
        public static string IssueCode(ITimeLimitedDataProtector codes, int userId, string? stamp, string challenge) =>
            codes.Protect(JsonSerializer.Serialize(new Code(userId, stamp, challenge)), CodeLife);

        public static ITimeLimitedDataProtector Protector(IDataProtectionProvider protection) =>
            protection.CreateProtector("MyFinances.AppExternalSignIn").ToTimeLimitedDataProtector();

        private sealed record Code(int UserId, string? Stamp, string Challenge);
    }
}
