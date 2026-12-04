using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MyFinances.Data;

namespace MyFinances.Areas.Identity.Pages.Account;

/// <summary>Where the one door is: email first, then the password to sign in or the details to create an account.</summary>
public enum DoorStep
{
    Email,
    Password,
    Create
}

/// <summary>
/// One door for new and returning people. The first screen asks for an email
/// (or offers Google and the other providers); the email says which way the
/// person goes next: a password to sign in, or a name and a password to open
/// an account. Creating the account is done by the Register page.
/// </summary>
public class LoginModel : PageModel
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IConfiguration _configuration;
    private readonly ILogger<LoginModel> _logger;

    public LoginModel(
        SignInManager<ApplicationUser> signInManager,
        UserManager<ApplicationUser> userManager,
        IConfiguration configuration,
        ILogger<LoginModel> logger)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _configuration = configuration;
        _logger = logger;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public IList<AuthenticationScheme>? ExternalLogins { get; set; }

    public string? ReturnUrl { get; set; }

    public DoorStep Step { get; set; } = DoorStep.Email;

    public bool SignUpOpen => _configuration.GetValue("Registration:Enabled", true);

    [TempData]
    public string? ErrorMessage { get; set; }

    public class InputModel
    {
        [Required(ErrorMessage = "Enter your email address.")]
        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter your password.")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Display(Name = "Remember me")]
        public bool RememberMe { get; set; }
    }

    public async Task OnGetAsync(string? returnUrl = null)
    {
        if (!string.IsNullOrEmpty(ErrorMessage))
        {
            ModelState.AddModelError(string.Empty, ErrorMessage);
        }

        returnUrl ??= Url.Content("~/");

        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

        ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();

        ReturnUrl = returnUrl;
    }

    /// <summary>The email step: decide between signing in and creating an account.</summary>
    public async Task<IActionResult> OnPostContinueAsync(string? returnUrl = null)
    {
        returnUrl ??= Url.Content("~/");
        ReturnUrl = returnUrl;
        ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();

        // Only the email is being asked for on this step.
        ModelState.Remove("Input.Password");
        ModelState.Remove("Input.RememberMe");

        var email = Input.Email?.Trim() ?? string.Empty;

        if (!ModelState.IsValid || email.Length == 0)
        {
            return Page();
        }

        Input.Email = email;

        if (await _userManager.FindByEmailAsync(email) is not null)
        {
            Step = DoorStep.Password;
            return Page();
        }

        if (!SignUpOpen)
        {
            ModelState.AddModelError(
                string.Empty,
                "We could not find an account for that email, and new accounts are not being opened at the moment.");
            return Page();
        }

        Step = DoorStep.Create;
        return Page();
    }

    /// <summary>The password step: sign in.</summary>
    public async Task<IActionResult> OnPostAsync(string? returnUrl = null)
    {
        returnUrl ??= Url.Content("~/");
        ReturnUrl = returnUrl;
        Step = DoorStep.Password;

        ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();

        if (ModelState.IsValid)
        {
            var result = await _signInManager.PasswordSignInAsync(Input.Email, Input.Password, Input.RememberMe, lockoutOnFailure: true);
            if (result.Succeeded)
            {
                _logger.LogInformation("User logged in.");
                return LocalRedirect(returnUrl);
            }
            if (result.RequiresTwoFactor)
            {
                return RedirectToPage("./LoginWith2fa", new { ReturnUrl = returnUrl, RememberMe = Input.RememberMe });
            }
            if (result.IsLockedOut)
            {
                _logger.LogWarning("User account locked out.");
                return RedirectToPage("./Lockout");
            }
            if (result.IsNotAllowed)
            {
                ModelState.AddModelError(string.Empty, "Confirm your email address first. The link is in the email we sent when you signed up.");
                return Page();
            }
            else
            {
                ModelState.AddModelError(string.Empty, "That password does not match. Try again, or reset your password.");
                return Page();
            }
        }

        return Page();
    }
}
