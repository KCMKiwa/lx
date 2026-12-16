using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary><c>search the web for swift</c>: opens the config's <c>search_url</c> with "swift" in it.</summary>
public sealed class WebSearchCommand : Command
{
    private readonly string template;

    public WebSearchCommand(string template)
    {
        this.template = template;
    }

    public override string Id => "web-search";
    public override string Name => "search the web for";
    public override string Hint => "search";
    public override bool TakesArgument => true;
    public override ImageSource? Icon => Lx.Icon.Symbol("globe");

    public Uri? Url(string query) => Quicklink.Expand(template, query);

    public override Action Run(string argument) =>
        Url(argument) is { } url ? new Action.Open(url) : new Action.Stay();
}
