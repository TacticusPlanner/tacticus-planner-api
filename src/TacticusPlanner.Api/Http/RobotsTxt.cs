namespace TacticusPlanner.Api.Http;

/// <summary>Serves <c>/robots.txt</c> so search engines and AI crawlers leave the API host alone. Without it the
/// path fell through to the authenticated fallback policy and answered 401, which crawlers read as "no rules".
/// The public pages live on the web app, which has its own robots.txt and sitemap.</summary>
public static class RobotsTxt
{
    public const string Path = "/robots.txt";

    public const string Content = "User-agent: *\nDisallow: /\n";

    public static WebApplication MapRobotsTxt(this WebApplication app)
    {
        app.MapGet(Path, () => Results.Text(Content, "text/plain; charset=utf-8"))
            .AllowAnonymous()
            .ExcludeFromDescription();

        return app;
    }
}
