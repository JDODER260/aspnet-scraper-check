using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web;
using System.Web.Hosting;
using ScraperCheck.AspNet;

[assembly: PreApplicationStartMethod(typeof(ScraperCheckModule), nameof(ScraperCheckModule.Register))]

namespace ScraperCheck.AspNet;

/// <summary>Sends the check in place of the page, to who gets it. It puts itself in your site: there is nothing to add to web.config
/// but your settings (appSettings, "ScraperCheck:SiteKey"...).</summary>
public sealed class ScraperCheckModule : IHttpModule
{
    private static readonly string[] Pages = { "", ".aspx", ".html", ".htm", ".cshtml", ".vbhtml", ".asp", ".php" };
    private static readonly string[] Services = { ".axd", ".asmx", ".svc" }; // scripts from an assembly, and what programs call
    private static readonly string[] Policies = { "Content-Security-Policy", "Content-Security-Policy-Report-Only" };
    private static readonly Lazy<HumanCheck> Made = new(Make);
    private static Action<ScraperCheckOptions>? configure;
    private static HumanCheckParts? parts;

    /// <summary>The check of this site.</summary>
    public static HumanCheck Check => Made.Value;

    /// <summary>For settings that aren't text, like SignedIn. Call it in Application_Start. The functions get the HttpContext: use that
    /// one, not HttpContext.Current.</summary>
    public static void Configure(Action<ScraperCheckOptions> change, HumanCheckParts? forTests = null)
    {
        if (Made.IsValueCreated) throw new InvalidOperationException("Call this in Application_Start: the check is running already.");
        configure += change;
        parts = forTests ?? parts;
    }

    /// <summary>ASP.NET calls this as the site starts.</summary>
    public static void Register() => HttpApplication.RegisterModule(typeof(ScraperCheckModule));

    private static HumanCheck Make()
    {
        var options = new ScraperCheckOptions
        {
            Warn = text => Trace.TraceWarning(text),
            Error = (text, error) => Trace.TraceError(error is null ? text : $"{text}\n{error}"),
            SignedIn = context => Task.FromResult(((HttpContext)context!).User?.Identity?.IsAuthenticated == true),
        };
        AppSettings.Read(ConfigurationManager.AppSettings, options);
        configure?.Invoke(options);
        if (options.ListsFile.StartsWith("~", StringComparison.Ordinal)) options.ListsFile = HostingEnvironment.MapPath(options.ListsFile);
        return new HumanCheck(options, parts);
    }

    /// <inheritdoc/>
    public void Init(HttpApplication context)
    {
        // By now it is known who is signed in, and nothing of the page has run.
        var handler = new EventHandlerTaskAsyncHelper((sender, _) => Handle(((HttpApplication)sender).Context));
        context.AddOnPostAuthenticateRequestAsync(handler.BeginEventHandler, handler.EndEventHandler);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        // Nothing is kept here.
    }

    private static async Task Handle(HttpContext context)
    {
        if (IsForPrograms(context) || await Check.CheckAsync(VisitOf(context)) is not { } answer) return;
        Send(context, answer);
        context.ApplicationInstance.CompleteRequest();
    }

    /// <summary>What isn't a page, as far as ASP.NET can tell.</summary>
    private static bool IsForPrograms(HttpContext context)
    {
        if (context.IsWebSocketRequest) return true;
        var ending = VirtualPathUtility.GetExtension(context.Request.FilePath)?.ToLowerInvariant() ?? "";
        return Services.Contains(ending) || (!Pages.Contains(ending) && File.Exists(context.Request.PhysicalPath));
    }

    private static Visit VisitOf(HttpContext context)
    {
        var request = context.Request;
        return new Visit
        {
            Method = request.HttpMethod,
            Target = request.RawUrl,
            IsHttps = request.IsSecureConnection,
            RemoteAddress = request.UserHostAddress ?? "",
            Headers = request.Headers.AllKeys.SelectMany(name => request.Headers.GetValues(name)!.Select(value => new KeyValuePair<string, string>(name, value))).ToList(),
            Prefix = request.ApplicationPath ?? "",
            ReadBody = most => Task.FromResult(Body(request.InputStream, most)),
            Native = context,
            Nonce = Regex.Match(context.Response.Headers[Policies[0]] ?? "", "'nonce-([A-Za-z0-9+/_=-]+)'").Groups[1].Value,
        };
    }

    private static byte[] Body(Stream stream, int most)
    {
        var bytes = new byte[Math.Min(most, stream.Length)];
        stream.Position = 0;
        var read = 0;
        while (read < bytes.Length && stream.Read(bytes, read, bytes.Length - read) is var n and > 0) read += n;
        stream.Position = 0;
        return bytes;
    }

    private static void Send(HttpContext context, Answer answer)
    {
        var response = context.Response;
        response.StatusCode = answer.Status;
        response.TrySkipIisCustomErrors = true; // or IIS shows its own page for a 403
        response.ContentEncoding = new UTF8Encoding(false);
        foreach (var header in answer.Headers)
        {
            if (header.Key == "Content-Type") response.ContentType = header.Value;
            else if (header.Key == "Cache-Control") KeepOrNot(response.Cache, header.Value);
            else if (header.Key != "Content-Length") response.AppendHeader(header.Key, header.Value); // that one is IIS's
        }
        if (answer.IsAsking)
        {
            LetTheBoxIn(response);
            response.AddOnSendingHeaders(late => LetTheBoxIn(late.Response)); // for a policy that is only added at the end
        }
        response.Write(answer.Body);
    }

    private static void KeepOrNot(HttpCachePolicy cache, string said)
    {
        cache.SetAllowResponseInBrowserHistory(false);
        if (said.StartsWith("public", StringComparison.Ordinal))
        {
            cache.SetCacheability(HttpCacheability.Public);
            cache.SetMaxAge(TimeSpan.FromDays(1));
            return;
        }
        cache.SetCacheability(HttpCacheability.NoCache);
        cache.SetNoStore();
    }

    private static void LetTheBoxIn(HttpResponse response)
    {
        foreach (var name in Policies)
        {
            if (response.Headers[name] is { Length: > 0 } policy) response.Headers[name] = Check.ContentSecurityPolicy(policy);
        }
    }
}
