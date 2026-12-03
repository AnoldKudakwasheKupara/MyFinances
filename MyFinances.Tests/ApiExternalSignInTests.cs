using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using MyFinances.Contracts;
using MyFinances.Controllers.Api;
using MyFinances.Data;
using MyFinances.Entities;
using MyFinances.Services;

namespace MyFinances.Tests
{
    /// <summary>
    /// Signing in to the app with Google and the like. The trip through
    /// the provider itself cannot run here, so the tests start from the
    /// code the website hands the browser at the end of it.
    /// </summary>
    [Collection(DatabaseCollection.Name)]
    public sealed class ApiExternalSignInTests : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly ApiFactory _factory;

        public ApiExternalSignInTests(TestDatabase database)
        {
            _factory = new ApiFactory(database.ConnectionString);
        }

        public void Dispose() => _factory.Dispose();

        [Fact]
        public async Task The_code_and_its_secret_give_tokens()
        {
            var userId = await SignUpAsync();
            var (verifier, code) = await CodeAsync(userId);
            var client = Client();

            var response = await client.PostAsJsonAsync("/api/v1/auth/external/token", new ExternalTokenRequest(code, verifier), Json);
            response.EnsureSuccessStatusCode();

            var tokens = (await response.Content.ReadFromJsonAsync<TokenResponse>(Json))!;
            client.DefaultRequestHeaders.Authorization = new("Bearer", tokens.AccessToken);

            var me = await client.GetFromJsonAsync<MeResponse>("/api/v1/me", Json);
            Assert.Equal(userId, me!.Id);
        }

        [Fact]
        public async Task The_code_without_its_secret_is_refused()
        {
            var userId = await SignUpAsync();
            var (_, code) = await CodeAsync(userId);

            var response = await Client().PostAsJsonAsync("/api/v1/auth/external/token",
                new ExternalTokenRequest(code, NewVerifier()), Json);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task A_made_up_code_is_refused()
        {
            var response = await Client().PostAsJsonAsync("/api/v1/auth/external/token",
                new ExternalTokenRequest("not-a-code", NewVerifier()), Json);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task A_password_change_since_makes_the_code_useless()
        {
            var userId = await SignUpAsync();
            var (verifier, code) = await CodeAsync(userId);

            using (var scope = _factory.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                await users.UpdateSecurityStampAsync((await users.FindByIdAsync(userId.ToString()))!);
            }

            var response = await Client().PostAsJsonAsync("/api/v1/auth/external/token", new ExternalTokenRequest(code, verifier), Json);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task Two_factor_accounts_are_asked_for_their_code()
        {
            var userId = await SignUpAsync();

            using (var scope = _factory.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = (await users.FindByIdAsync(userId.ToString()))!;
                await users.ResetAuthenticatorKeyAsync(user);
                await users.SetTwoFactorEnabledAsync(user, true);
            }

            var (verifier, code) = await CodeAsync(userId);
            var client = Client();

            var asked = await client.PostAsJsonAsync("/api/v1/auth/external/token", new ExternalTokenRequest(code, verifier), Json);
            Assert.Equal(HttpStatusCode.Unauthorized, asked.StatusCode);
            Assert.Equal(ApiErrorCodes.TwoFactorRequired, await CodeOfAsync(asked));

            var wrong = await client.PostAsJsonAsync("/api/v1/auth/external/token", new ExternalTokenRequest(code, verifier, "000000"), Json);
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        [Fact]
        public async Task A_provider_the_website_has_no_keys_for_goes_back_to_the_app_with_a_reason()
        {
            var response = await Client().GetAsync($"/api/v1/auth/external/Nowhere?challenge={Challenge(NewVerifier())}");

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

            var back = response.Headers.Location!;
            Assert.Equal(AppSignIn.CallbackScheme, back.Scheme);
            Assert.Equal("signin", back.Host);
            Assert.Contains("error=", back.Query);
        }

        [Fact]
        public async Task The_providers_list_is_open_without_signing_in()
        {
            var response = await Client().GetAsync("/api/v1/auth/providers");

            response.EnsureSuccessStatusCode();
            Assert.NotNull(await response.Content.ReadFromJsonAsync<List<ExternalProviderResponse>>(Json));
        }

        private async Task<(string Verifier, string Code)> CodeAsync(int userId)
        {
            using var scope = _factory.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByIdAsync(userId.ToString()))!;

            var verifier = NewVerifier();
            var codes = ExternalSignInApiController.Protector(scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>());

            return (verifier, ExternalSignInApiController.IssueCode(codes, userId, await users.GetSecurityStampAsync(user), Challenge(verifier)));
        }

        private static string NewVerifier() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

        private static string Challenge(string verifier) =>
            WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        private static async Task<string?> CodeOfAsync(HttpResponseMessage response)
        {
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return problem.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
        }

        private HttpClient Client() =>
            _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        private async Task<int> SignUpAsync()
        {
            var email = $"{Guid.NewGuid():N}@test.local";

            using var scope = _factory.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, FullName = "Google Person" };

            Assert.True((await users.CreateAsync(user)).Succeeded);
            await scope.ServiceProvider.GetRequiredService<UserSetupService>().EnsureSetUpAsync(user.Id, Currency.USD);

            return user.Id;
        }
    }
}
