using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MyFinances.Contracts;
using MyFinances.Data;

namespace MyFinances.Controllers.Api
{
    /// <summary>
    /// Signing in from the app. The same rules hold as on the sign-in
    /// page: five wrong passwords lock the account for 15 minutes, a
    /// confirmed email is needed when email is turned on, and an
    /// account with two-factor sign-in needs its code. The answer is a
    /// short-lived access token and a refresh token; changing the
    /// password or closing the account makes the refresh token useless.
    /// </summary>
    [Route(ApiRoutes.Root + "/auth")]
    [AllowAnonymous]
    public class AuthApiController : ApiControllerBase
    {
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly IOptionsMonitor<BearerTokenOptions> _bearerOptions;
        private readonly TimeProvider _time;

        public AuthApiController(
            SignInManager<ApplicationUser> signInManager,
            IOptionsMonitor<BearerTokenOptions> bearerOptions,
            TimeProvider time)
        {
            _signInManager = signInManager;
            _bearerOptions = bearerOptions;
            _time = time;
        }

        /// <summary>Email and password (and code) for a token pair.</summary>
        [HttpPost("token")]
        [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
        public async Task<IActionResult> Token(SignInRequest request)
        {
            _signInManager.AuthenticationScheme = IdentityConstants.BearerScheme;

            var result = await _signInManager.PasswordSignInAsync(
                request.Email.Trim(), request.Password, isPersistent: false, lockoutOnFailure: true);

            if (result.RequiresTwoFactor)
            {
                if (string.IsNullOrWhiteSpace(request.TwoFactorCode))
                {
                    return Failure("Enter the code from your authenticator app.",
                        StatusCodes.Status401Unauthorized, ApiErrorCodes.TwoFactorRequired);
                }

                var code = request.TwoFactorCode.Replace(" ", string.Empty).Replace("-", string.Empty);

                result = await _signInManager.TwoFactorAuthenticatorSignInAsync(code, isPersistent: false, rememberClient: false);
            }

            if (result.Succeeded)
            {
                // The bearer handler has written the token pair already.
                return new EmptyResult();
            }

            if (result.IsLockedOut)
            {
                return Failure("Too many wrong attempts. Try again in 15 minutes.",
                    StatusCodes.Status401Unauthorized, ApiErrorCodes.LockedOut);
            }

            if (result.IsNotAllowed)
            {
                return Failure("Confirm your email address before signing in. The link is in the email we sent.",
                    StatusCodes.Status401Unauthorized, ApiErrorCodes.NotAllowed);
            }

            return Failure(
                string.IsNullOrWhiteSpace(request.TwoFactorCode)
                    ? "The email or password is not right."
                    : "That code is not right, or it has expired.",
                StatusCodes.Status401Unauthorized, ApiErrorCodes.WrongPassword);
        }

        /// <summary>A refresh token for a new pair, while the account is unchanged.</summary>
        [HttpPost("refresh")]
        [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
        public async Task<IActionResult> Refresh(RefreshRequest request)
        {
            var protector = _bearerOptions.Get(IdentityConstants.BearerScheme).RefreshTokenProtector;
            var ticket = protector.Unprotect(request.RefreshToken);

            if (ticket?.Properties.ExpiresUtc is not { } expires ||
                _time.GetUtcNow() >= expires ||
                await _signInManager.ValidateSecurityStampAsync(ticket.Principal) is not { } user)
            {
                return Failure("Sign in again.", StatusCodes.Status401Unauthorized, ApiErrorCodes.WrongPassword);
            }

            var principal = await _signInManager.CreateUserPrincipalAsync(user);

            return SignIn(principal, IdentityConstants.BearerScheme);
        }
    }
}
