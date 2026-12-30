using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ScraperCheck.Testing;
using Xunit;

namespace ScraperCheck.AspNet.Tests;

/// <summary>A real site in IIS Express.</summary>
public sealed class Site : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"scraper-check-site-{Guid.NewGuid():N}");
    private readonly HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
    private Process? server;
    private string url = "";

    public async Task InitializeAsync()
    {
        var here = AppDomain.CurrentDomain.BaseDirectory;
        Directory.CreateDirectory(Path.Combine(folder, "bin"));
        foreach (var file in Directory.GetFiles(Path.Combine(here, "site"))) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        foreach (var file in Directory.GetFiles(here, "*.dll").Where(one => Regex.IsMatch(Path.GetFileName(one), "^(ScraperCheck|System|Microsoft.Bcl)")))
        {
            if (!file.EndsWith("Tests.dll")) File.Copy(file, Path.Combine(folder, "bin", Path.GetFileName(file)));
        }
        // What Visual Studio writes in web.config by itself.
        var bindings = string.Concat(Regex.Matches(File.ReadAllText(Path.Combine(here, "ScraperCheck.AspNet.Tests.dll.config")), "<assemblyBinding.*?</assemblyBinding>", RegexOptions.Singleline).Cast<Match>().Select(one => one.Value));
        var config = Path.Combine(folder, "web.config");
        File.WriteAllText(config, File.ReadAllText(config).Replace("<!-- BINDINGS -->", bindings));
        var port = 20_000 + Process.GetCurrentProcess().Id % 20_000;
        url = $"http://localhost:{port}";
        var program = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "IIS Express", "iisexpress.exe");
        server = Process.Start(new ProcessStartInfo(program, $"/path:\"{folder}\" /port:{port} /systray:false") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true })!;
        server.BeginOutputReadLine();
        for (var tries = 0; ; tries++)
        {
            try
            {
                await Get("/shop.aspx");
                return;
            }
            catch (HttpRequestException) when (tries < 60)
            {
                await Task.Delay(250);
            }
        }
    }

    public async Task<HttpResponseMessage> Get(string path, string address = TestVisitors.Home, IReadOnlyDictionary<string, string>? form = null, string? cookie = null, HttpMethod? method = null)
    {
        var request = new HttpRequestMessage(method ?? (form is null ? HttpMethod.Get : HttpMethod.Post), url + path);
        if (form is not null) request.Content = new FormUrlEncodedContent(form);
        foreach (var one in TestVisitors.Browser) request.Headers.TryAddWithoutValidation(one.Key, one.Value);
        request.Headers.Add("X-Real-IP", address);
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        return await client.SendAsync(request);
    }

    public Task DisposeAsync()
    {
        client.Dispose();
        server?.Kill();
        server?.WaitForExit();
        Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }
}

public class SiteTests : IClassFixture<Site>
{
    private const string Human = "/are-you-human/", Cloud = TestVisitors.Cloud;
    private readonly Site site;
    public SiteTests(Site site) => this.site = site;

    [Fact]
    public async Task Asked()
    {
        var page = await site.Get("/shop.aspx?a=1");
        var words = await page.Content.ReadAsStringAsync();
        Assert.True(page.IsSuccessStatusCode, System.Text.RegularExpressions.Regex.Replace(words, "<[^>]+>|\\s+", " "));
        Assert.Equal("<p>The shop 1</p>", words.Trim());
        var asked = await site.Get("/shop.aspx?a=1&b=2", Cloud);
        var body = await asked.Content.ReadAsStringAsync();
        Assert.Equal((HttpStatusCode.Forbidden, "text/html; charset=utf-8"), (asked.StatusCode, asked.Content.Headers.ContentType.ToString()));
        Assert.StartsWith("<!doctype html>", body);
        Assert.Contains("name=\"next\" value=\"/shop.aspx?a=1&amp;b=2\"", body);
        Assert.Contains("help@shop.example", body);
        Assert.DoesNotContain("The shop", body);
        Assert.True(asked.Headers.CacheControl.NoStore && asked.Headers.CacheControl.NoCache);
        Assert.Equal("noindex, nofollow", asked.Headers.GetValues("X-Robots-Tag").Single());
        var css = await site.Get($"{Human}style.css", Cloud);
        Assert.Equal((HttpStatusCode.OK, "text/css; charset=utf-8", true), (css.StatusCode, css.Content.Headers.ContentType.ToString(), css.Headers.CacheControl.Public));
        Assert.Equal("", await (await site.Get("/shop.aspx", Cloud, method: HttpMethod.Head)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_form()
    {
        var failed = await site.Get(Human, Cloud, TestVisitors.GoodForm("/shop.aspx").ToDictionary(one => one.Key, one => one.Key == "cf-turnstile-response" ? "" : one.Value));
        Assert.Equal(HttpStatusCode.Forbidden, failed.StatusCode);
        Assert.Contains("class=\"error\"", await failed.Content.ReadAsStringAsync());
        var passed = await site.Get(Human, TestVisitors.Scraper, TestVisitors.GoodForm("/shop.aspx?a=1&b=2", "scraper"));
        Assert.Equal((HttpStatusCode.SeeOther, "/shop.aspx?a=1&b=2"), (passed.StatusCode, passed.Headers.Location.OriginalString));
        var cookie = passed.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        Assert.Equal(HttpStatusCode.OK, (await site.Get("/shop.aspx", TestVisitors.Scraper, cookie: cookie)).StatusCode);
    }

    [Fact]
    public async Task What_isnt_a_page()
    {
        foreach (var path in new[] { "/look.css", "/hook.ashx", "/api/things", "/ScriptResource.axd" }) Assert.NotEqual((path, HttpStatusCode.Forbidden), (path, (await site.Get(path, Cloud)).StatusCode));
        var posted = await site.Get("/post.aspx", Cloud, new Dictionary<string, string> { ["name"] = "me" });
        Assert.Contains("Posted me", await posted.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await site.Get("/.env")).StatusCode);
        await site.Get(Human, TestVisitors.Home, TestVisitors.GoodForm());
    }

    [Fact]
    public async Task Signed_in_people_are_never_asked()
    {
        var cookie = (await site.Get("/signin.aspx")).Headers.GetValues("Set-Cookie").First(one => one.StartsWith(".ASPXAUTH")).Split(';')[0];
        Assert.Equal(HttpStatusCode.OK, (await site.Get("/shop.aspx", TestVisitors.Vpn, cookie: cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await site.Get("/shop.aspx", TestVisitors.Vpn, cookie: ".ASPXAUTH=forged")).StatusCode);
    }

    [Fact]
    public async Task A_policy_lets_the_box_in_on_the_check_only()
    {
        Assert.Equal("default-src 'self'; script-src 'self' 'nonce-abc123'", (await site.Get("/shop.aspx?policy=1")).Headers.GetValues("Content-Security-Policy").Single());
        var asked = await site.Get("/shop.aspx?policy=1", Cloud);
        Assert.Contains("frame-src 'self' https://challenges.cloudflare.com", asked.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Contains("nonce=\"abc123\"", await asked.Content.ReadAsStringAsync());
    }
}

public class AppSettingsTests
{
    private static ScraperCheckOptions Read(params (string, string)[] rows)
    {
        var settings = new NameValueCollection { { "other", "x" } };
        foreach (var (name, value) in rows) settings.Add($"ScraperCheck:{name}", value);
        var options = new ScraperCheckOptions();
        AppSettings.Read(settings, options);
        return options;
    }

    [Fact]
    public void Read_and_refused()
    {
        var options = Read(("siteKey", "a"), ("PassHours", "3"), ("AutoUpdate", "true"), ("Provider", "hcaptcha"), ("ExemptPaths", "/api/, /hook"));
        Assert.Equal(("a", 3, true, CheckProvider.HCaptcha, "/api/ /hook"), (options.SiteKey, options.PassHours, options.AutoUpdate, options.Provider, string.Join(" ", options.ExemptPaths)));
        foreach (var wrong in new[] { ("SiteKeys", "x"), ("PassHours", "many"), ("AutoUpdate", "maybe"), ("Provider", "x"), ("SignedIn", "x") })
        {
            Assert.Throws<ConfigurationErrorsException>(() => Read(wrong));
        }
    }
}
