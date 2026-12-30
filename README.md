# ScraperCheck.AspNet

An **"Are you human?" page for the visitors of your classic ASP.NET site who look like scrapers and AI crawlers**, and only for them.
For MVC 5, Web Forms, Web Pages and Web API on .NET Framework.

Most people never see it. A visitor who does ticks a box once and isn't asked again for 12 hours. **No address is ever blocked**:
everybody gets the check instead, so a real person behind a VPN can go on.

**ASP.NET Core or Blazor?** Take [ScraperCheck.AspNetCore](https://github.com/JDODER260/aspnetcore-scraper-check).

## Set it up

```
Install-Package ScraperCheck.AspNet
```

1. Make two free keys for your site at [Cloudflare Turnstile](https://www.cloudflare.com/products/turnstile/) (or hCaptcha, or reCAPTCHA v2).
   Your site doesn't have to be behind Cloudflare.
2. In `web.config`:

```xml
<appSettings>
  <add key="ScraperCheck:SiteKey" value="..." />
  <add key="ScraperCheck:SecretKey" value="..." />
  <add key="ScraperCheck:ListsFile" value="~/App_Data/addresses.bin" />
  <add key="ScraperCheck:AutoUpdate" value="true" />
  <add key="ScraperCheck:ExemptPaths" value="/api/, /bundles/, /signalr/" />
  <add key="ScraperCheck:Contact" value="help@example.com" />
</appSettings>
```

That is all: it puts itself in your site. Lists have commas between them. The site must be allowed to write in `App_Data`. If your own proxy or load
balancer is in front, add `ScraperCheck:AddressHeader` with the header it writes the visitor's address in, like `X-Forwarded-For`.

Better keep the secret key out of `web.config`: `SCRAPER_CHECK_SECRET_KEY` in the environment, or a file of its own with `<appSettings file="...">`.

With `AutoUpdate` the site downloads the address lists on the first visit, and every week. Until there are keys and lists, nobody is asked anything. To see
who would be asked first, set `ScraperCheck:OnlyWatch` to `true`.

**An API isn't a page.** Programs are supposed to use it, so put it in `ExemptPaths`, or they get the check.

## Who is asked

Programs that say they are scrapers, addresses of known scrapers, rented servers, VPNs and Tor, browsers that don't send what a real one always
sends, whoever asks for hidden files like `/.env`, and anybody who opens more than 60 different pages in a minute.

**Never asked:** people who are signed in, whoever passed, the real crawlers of Google, Bing, Apple and DuckDuckGo, uptime monitors, your own server,
and anything but opening a page. When something breaks (the store, the lists, the provider), the visitor gets through.

## What it does by itself

* **Signed in:** Forms, Windows and OWIN cookie sign-in are known. Whoever is signed in is never asked. A sign-in kept only in `Session` isn't known yet at that
  moment.
* **Files, `.axd`, `.asmx` and `.svc`** are never asked.
* **Content-Security-Policy:** the check's box is let in on the check page, and only there, if your code sets the policy. IIS adds one from
  `<customHeaders>` in `web.config` by itself, later: that one must let the provider in for the whole site.

## Settings and the rest

[Every setting](https://github.com/JDODER260/scraper-check-dotnet#settings), and sharing the counts between servers with Redis, are explained at ScraperCheck, which holds all the rules. Functions are set in `Application_Start`, and get the `HttpContext`:

```csharp
ScraperCheckModule.Configure(options =>
{
    options.OnAsked = (context, reason) => { ... };
});
```

`ScraperCheckModule.Check` is the check itself, for a page of your own: `ExplainAsync("203.0.113.9")` says whether an address would be asked and why,
`TotalsAsync()` who was asked day by day, `KeptAboutAsync("203.0.113.9")` what is kept about somebody, `UpdateListsAsync()` downloads the lists now, and
`RobotsLines()` asks the AI crawlers to stay out, for robots.txt.

* Your server sends nothing about your visitors to anybody. Only who is asked meets the provider, who then sees their address and browser.
* It keeps no log of visits. It counts pages for an hour, and keeps the addresses it caught for `KeepDays`. Say so in your
  [privacy policy](https://jdoder260.github.io/django-scraper-check/legal/).
* **Not in this version**, but in [the one for Django](https://github.com/JDODER260/django-scraper-check): learning from your own visits, and admin pages.
* A scraper that runs a real browser on a home connection and reads slowly gets in. This makes copying a whole site slow and dear, not impossible.
* .NET Framework 4.8, IIS in integrated mode (the usual one).

## Use at your own risk

This comes as it is, with no warranty. You are responsible for your own site and for keeping to the laws that apply to it. As far as the law allows, the
authors aren't liable for anything that comes from using it. [The whole notice](https://github.com/JDODER260/aspnet-scraper-check/blob/main/DISCLAIMER.md).

[MIT](https://github.com/JDODER260/aspnet-scraper-check/blob/main/LICENSE). This project has nothing to do with Cloudflare, hCaptcha, Google, Microsoft or any other company named here.
