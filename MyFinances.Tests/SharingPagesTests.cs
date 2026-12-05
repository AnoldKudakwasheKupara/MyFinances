using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.Tests
{
    /// <summary>
    /// The website's sharing pages, rendered for signed-in people: Settings ›
    /// Sharing, an invite made and its link shown once (no email here), the
    /// accept page, the shared household, and Activity › Insights.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public sealed partial class SharingPagesTests : IDisposable
    {
        private readonly WebFactory _factory;

        public SharingPagesTests(TestDatabase database)
        {
            _factory = new WebFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        [Fact]
        public async Task An_invite_made_on_the_website_is_accepted_and_opens_the_shared_household()
        {
            var (owner, _, _) = await SignedInAsync("Owner Person");
            var partnerEmail = $"{Guid.NewGuid():N}@test.local";

            var page = WebUtility.HtmlDecode(await owner.GetStringAsync("/Sharing"));
            Assert.Contains("Nothing is shared.", page);
            Assert.Contains("Never shared", page);

            var invited = await owner.PostAsync("/Sharing/Invite", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = Token(page),
                ["email"] = partnerEmail
            }));
            Assert.Equal(HttpStatusCode.Redirect, invited.StatusCode);

            // Email is off here, so the link is shown once to send by hand.
            var after = WebUtility.HtmlDecode(await owner.GetStringAsync("/Sharing"));
            var link = LinkPattern().Match(after).Value;
            Assert.Contains("/Sharing/Accept?token=", link);
            Assert.Contains(partnerEmail, after);
            Assert.DoesNotContain(link, WebUtility.HtmlDecode(await owner.GetStringAsync("/Sharing")));

            var (partner, _, _) = await SignedInAsync("Partner Person", partnerEmail);
            var none = WebUtility.HtmlDecode(await partner.GetStringAsync("/SharedHousehold"));
            Assert.Contains("No one shares a household with you", none);

            var path = new Uri(link).PathAndQuery;
            var accept = await partner.GetAsync(path);
            Assert.Equal("no-referrer", accept.Headers.GetValues("Referrer-Policy").Single());
            var acceptPage = WebUtility.HtmlDecode(await accept.Content.ReadAsStringAsync());
            Assert.Contains("Owner Person", acceptPage);
            Assert.Contains("You will not see their accounts, entries, notes or income.", acceptPage);

            var token = SharedHouseholdService.TokenOf(link);
            var accepted = await partner.PostAsync("/Sharing/Accept", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = Token(acceptPage),
                ["token"] = token
            }));
            Assert.Equal(HttpStatusCode.Redirect, accepted.StatusCode);
            Assert.StartsWith("/SharedHousehold", accepted.Headers.Location!.OriginalString);

            var shared = WebUtility.HtmlDecode(await partner.GetStringAsync(accepted.Headers.Location));
            Assert.Contains("Owner Person's household", shared);
            Assert.Contains("Owner Person can see that you have this view", shared);
            Assert.Contains("No line is shared yet.", shared);

            // The owner's page now says who can see it.
            var owners = WebUtility.HtmlDecode(await owner.GetStringAsync("/Sharing"));
            Assert.Contains("Partner Person can see what is listed below as shared", owners);

            // The link is used up.
            var again = WebUtility.HtmlDecode(await partner.GetStringAsync(path));
            Assert.Contains("This invite cannot be used", again);
        }

        [Fact]
        public async Task Insights_opens_under_Activity_with_or_without_entries()
        {
            var (client, _, _) = await SignedInAsync("Insight Person");

            var page = WebUtility.HtmlDecode(await client.GetStringAsync("/Insights"));
            Assert.Contains("Insights show after a whole month", page);
            Assert.Contains("section-tab is-on", page);
            Assert.Contains(">Insights</a>", page);
        }

        private static string Token(string html) => Antiforgery().Match(html).Groups[1].Value;

        [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
        private static partial Regex Antiforgery();

        [GeneratedRegex(@"https?://[^""\s<]+/Sharing/Accept\?token=[A-Za-z0-9_\-%]+")]
        private static partial Regex LinkPattern();

        private async Task<(HttpClient Client, int UserId, string Email)> SignedInAsync(string name, string? email = null)
        {
            email ??= $"{Guid.NewGuid():N}@test.local";
            int id;

            using (var scope = _factory.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = new ApplicationUser { UserName = email, Email = email, FullName = name };

                Assert.True((await users.CreateAsync(user, "Test-password-1")).Succeeded);
                await scope.ServiceProvider.GetRequiredService<UserSetupService>().EnsureSetUpAsync(user.Id, Currency.USD);
                id = user.Id;
            }

            var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            client.DefaultRequestHeaders.Add(TestAuth.Header, id.ToString());

            return (client, id, email);
        }

        /// <summary>The website, with a test sign-in in place of the cookie.</summary>
        private sealed class WebFactory(string connectionString) : WebApplicationFactory<Program>
        {
            protected override void ConfigureWebHost(IWebHostBuilder builder)
            {
                builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
                builder.UseEnvironment("Development");

                builder.ConfigureTestServices(services =>
                {
                    services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestAuth>(TestAuth.Scheme, _ => { });
                    services.PostConfigure<AuthenticationOptions>(o =>
                    {
                        o.DefaultScheme = TestAuth.Scheme;
                        o.DefaultAuthenticateScheme = TestAuth.Scheme;
                        o.DefaultChallengeScheme = TestAuth.Scheme;
                    });
                });
            }
        }

        private sealed class TestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
            : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
        {
            public const string Scheme = "Test";
            public const string Header = "X-Test-User";

            protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            {
                if (!Request.Headers.TryGetValue(Header, out var id))
                    return Task.FromResult(AuthenticateResult.NoResult());

                var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Name, "test")], Scheme);
                return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
            }
        }
    }
}
