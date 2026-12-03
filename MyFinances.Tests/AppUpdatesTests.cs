using System.Net;
using System.Security.Cryptography;
using MyFinances.Mobile.Core;

namespace MyFinances.Tests
{
    /// <summary>How the Android app decides there is a newer version, and checks what it downloads.</summary>
    public sealed class AppUpdatesTests : IDisposable
    {
        private static readonly Uri Server = new("https://myfinances.example.com");

        private readonly string _folder = Path.Combine(Path.GetTempPath(), $"myfinances-updates-{Guid.NewGuid():N}");

        public void Dispose()
        {
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, recursive: true);
        }

        [Fact]
        public void A_higher_version_code_is_an_update_from_the_websites_app_folder()
        {
            var update = AppUpdates.Newer(Latest(12, "MyFinances.apk", "ABC123"), Server, runningVersionCode: 10);

            Assert.NotNull(update);
            Assert.Equal(12, update.VersionCode);
            Assert.Equal("1.2", update.Version);
            Assert.Equal("https://myfinances.example.com/app/MyFinances.apk", update.Download.AbsoluteUri);
            Assert.Equal("abc123", update.Sha256);
        }

        [Theory]
        [InlineData(10)]
        [InlineData(9)]
        public void The_same_or_an_older_version_is_not_an_update(int listed) =>
            Assert.Null(AppUpdates.Newer(Latest(listed, "MyFinances.apk", "abc"), Server, runningVersionCode: 10));

        [Theory]
        [InlineData("{}")]
        [InlineData("not json")]
        [InlineData("""{"android":{"versionCode":12,"path":"MyFinances.apk"}}""")]
        public void A_missing_or_broken_listing_is_not_an_update(string json) =>
            Assert.Null(AppUpdates.Newer(json, Server, runningVersionCode: 10));

        [Fact]
        public void An_app_listed_on_another_site_is_never_downloaded() =>
            Assert.Null(AppUpdates.Newer(Latest(12, "https://elsewhere.example.net/evil.apk", "abc"), Server, runningVersionCode: 10));

        [Fact]
        public async Task A_download_that_matches_its_fingerprint_is_kept()
        {
            var bytes = new byte[] { 1, 2, 3, 4 };
            var file = Path.Combine(_folder, "MyFinances-12.apk");
            var update = new AppUpdate(12, "1.2", new Uri(Server, "/app/MyFinances.apk"), Sha(bytes));

            Assert.True(await AppUpdates.DownloadAsync(Http(bytes), update, file));
            Assert.True(AppUpdates.Matches(file, update.Sha256));
        }

        [Fact]
        public async Task A_download_that_does_not_match_is_thrown_away()
        {
            var file = Path.Combine(_folder, "MyFinances-12.apk");
            var update = new AppUpdate(12, "1.2", new Uri(Server, "/app/MyFinances.apk"), Sha([9, 9, 9]));

            Assert.False(await AppUpdates.DownloadAsync(Http([1, 2, 3, 4]), update, file));
            Assert.False(File.Exists(file));
            Assert.False(File.Exists(file + ".part"));
        }

        [Fact]
        public async Task No_connection_means_no_update_for_now()
        {
            var http = new HttpClient(new Answer(_ => throw new HttpRequestException("offline")));

            Assert.Null(await AppUpdates.CheckAsync(http, Server, runningVersionCode: 10));
        }

        private static string Latest(int code, string path, string sha) =>
            $$$"""{"android":{"versionCode":{{{code}}},"version":"1.{{{code - 10}}}","path":"{{{path}}}","sha256":"{{{sha}}}"}}""";

        private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

        private static HttpClient Http(byte[] body) =>
            new(new Answer(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }));

        private sealed class Answer(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(answer(request));
        }
    }
}
