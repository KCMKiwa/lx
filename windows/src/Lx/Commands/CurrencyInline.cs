using System.Net.Http;
using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary>
/// <c>100 usd to chf</c> (or <c>$20 in €</c>) in the launcher shows the amount at the ECB's latest
/// rates; Enter copies it. Rates are cached on disk and fetched again when six hours old.
/// </summary>
public sealed class CurrencyInline : Inline
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(6);
    /// <summary>After a failed fetch, e.g. offline.</summary>
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(300);
    private static readonly HttpClient Http = new();

    private readonly Lazy<ImageSource> icon = new(() => Icon.Symbol("dollarsign.arrow.circlepath"));
    private readonly string cache = System.IO.Path.Combine(AppPaths.Support, "currency-rates.xml");
    private CurrencyConverter.Rates? rates;
    private DateTime nextFetch = DateTime.MinValue;
    private bool fetching;

    public CurrencyInline()
    {
        try
        {
            if (File.Exists(cache))
            {
                rates = CurrencyConverter.Parse(File.ReadAllText(cache));
                if (rates != null) nextFetch = File.GetLastWriteTimeUtc(cache) + MaxAge;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        FetchIfStale();
    }

    public InlineResult? Match(string query)
    {
        FetchIfStale();
        if (rates == null)
        {
            if (CurrencyConverter.Convert(query, CurrencyConverter.Rates.Placeholder) == null) return null;
            var text = fetching ? "fetching currency rates" : "no currency rates, fetching failed";
            return new InlineResult(new PanelRow($"! {text}", dim: true, icon: icon.Value), new Action.Stay());
        }
        if (CurrencyConverter.Convert(query, rates) is not { } conversion) return null;
        var result = CurrencyConverter.Format(conversion.Value);
        var hint = rates.IsStale() ? $"! stale rates of {rates.Date}" : $"ECB {rates.Date}";
        return new InlineResult(
            new PanelRow($"= {result} {conversion.Currency}", hint: hint, icon: icon.Value), new Action.Copy(result));
    }

    private void FetchIfStale()
    {
        if (fetching || DateTime.UtcNow < nextFetch) return;
        fetching = true;
        _ = Fetch();
    }

    /// <summary>Started on the UI thread, so its continuations set the rates there.</summary>
    private async Task Fetch()
    {
        try
        {
            // Off the UI thread: a keystroke starts it, and finding the proxy and connecting can
            // block the thread they start on for seconds.
            rates = await Task.Run(Download);
            nextFetch = DateTime.UtcNow + MaxAge;
        }
        catch (Exception e)
        {
            nextFetch = DateTime.UtcNow + RetryAfter;
            Log.Error($"fetching currency rates failed: {e.Message}");
        }
        finally
        {
            fetching = false;
        }
    }

    /// <summary>The ECB's rates, saved to the cache file on the way; on the thread pool.</summary>
    private async Task<CurrencyConverter.Rates> Download()
    {
        using var response = await Http.GetAsync(CurrencyConverter.Source);
        var data = await response.Content.ReadAsByteArrayAsync();
        var fresh = response.StatusCode == System.Net.HttpStatusCode.OK
            ? CurrencyConverter.Parse(System.Text.Encoding.UTF8.GetString(data))
            : null;
        if (fresh == null) throw new InvalidDataException("cannot parse response");
        try
        {
            Directory.CreateDirectory(AppPaths.Support);
            var temporary = cache + ".tmp";
            await File.WriteAllBytesAsync(temporary, data);
            File.Move(temporary, cache, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return fresh;
    }
}
