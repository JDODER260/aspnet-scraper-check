<%@ Application Language="C#" %>
<script runat="server">
    void Application_Start(object sender, EventArgs e)
    {
        ScraperCheck.AspNet.ScraperCheckModule.Configure(options => ScraperCheck.Testing.TestVisitors.SetUp(options), ScraperCheck.Testing.TestVisitors.Parts);
    }

    void Application_BeginRequest(object sender, EventArgs e)
    {
        if (Request.QueryString["policy"] != null) Response.AppendHeader("Content-Security-Policy", "default-src 'self'; script-src 'self' 'nonce-abc123'");
    }
</script>
