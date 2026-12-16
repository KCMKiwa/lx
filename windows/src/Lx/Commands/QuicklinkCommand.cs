using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary>A <c>[quicklinks]</c> entry: <c>gh swift</c> opens its URL with "swift" in place of <c>{query}</c>.</summary>
public sealed class QuicklinkCommand : Command
{
    private readonly Quicklink link;

    public QuicklinkCommand(Quicklink link)
    {
        this.link = link;
        Id = $"quicklink:{link.Keyword}";
        Name = link.Keyword;
        Hint = HostOf(link.UrlFor("")) ?? "quicklink";
    }

    public override string Id { get; }
    public override string Name { get; }
    public override string Hint { get; }
    public override bool TakesArgument => true;
    public override ImageSource? Icon => Lx.Icon.Symbol("link");

    public override Action Run(string argument) =>
        link.UrlFor(argument) is { } url ? new Action.Open(url) : new Action.Stay();

    /// <summary>Foundation's <c>URL.host()</c>: null when the URL has none.</summary>
    internal static string? HostOf(Uri? url) =>
        url == null || !url.IsAbsoluteUri || string.IsNullOrEmpty(url.Host) ? null : url.Host;
}
