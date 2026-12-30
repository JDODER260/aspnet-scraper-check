<%@ WebHandler Language="C#" Class="Hook" %>
public class Hook : System.Web.IHttpHandler { public bool IsReusable { get { return true; } } public void ProcessRequest(System.Web.HttpContext c) { c.Response.Write("hook"); } }
