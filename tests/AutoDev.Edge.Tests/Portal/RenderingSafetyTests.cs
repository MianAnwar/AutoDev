using System.Reflection;
using AutoDev.Portal;
using AutoDev.Portal.Components;
using AutoDev.Portal.Security;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoDev.Edge.Tests.Portal;

/// <summary>
/// The portal's stored-XSS rules (spec Sections 3.1 and 9.1) without bUnit: model text renders encoded through the framework's
/// <see cref="HtmlRenderer"/>, no component exposes a <see cref="MarkupString"/>, and the CSP allows scripts from 'self' only.
/// </summary>
public sealed class RenderingSafetyTests
{
    [Fact]
    public async Task Model_text_is_rendered_html_encoded()
    {
        const string hostile = "<script>alert(1)</script><img src=x onerror=alert(2)> & \"quoted\"";
        await using var services = new ServiceCollection().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);

        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            HtmlRootComponent root = await renderer.RenderComponentAsync<ModelText>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(ModelText.Text)] = hostile }));
            return root.ToHtmlString();
        });

        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;", html, StringComparison.Ordinal);
        Assert.Contains("class=\"model-text\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void No_portal_component_holds_a_markup_string()
    {
        Type[] components = typeof(PortalApp).Assembly.GetTypes().Where(t => typeof(IComponent).IsAssignableFrom(t)).ToArray();
        Assert.NotEmpty(components);
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        IEnumerable<string> offenders = components.SelectMany(t =>
            t.GetFields(all).Where(f => f.FieldType == typeof(MarkupString)).Select(f => $"{t.Name}.{f.Name}")
                .Concat(t.GetProperties(all).Where(p => p.PropertyType == typeof(MarkupString)).Select(p => $"{t.Name}.{p.Name}")));
        Assert.Empty(offenders);
    }

    [Fact]
    public void The_csp_allows_scripts_from_self_only()
    {
        Assert.Contains("script-src 'self';", SecurityHeaders.ContentSecurityPolicy, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-inline", SecurityHeaders.ContentSecurityPolicy, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-eval", SecurityHeaders.ContentSecurityPolicy, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", SecurityHeaders.ContentSecurityPolicy, StringComparison.Ordinal);
    }
}
