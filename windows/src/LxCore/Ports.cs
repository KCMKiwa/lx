namespace Lx.Core;

/// <summary>A process listening on a TCP port, as <c>lsof</c> reports it.</summary>
/// <param name="Addresses">The addresses it listens on, like <c>*:3000</c> or <c>127.0.0.1:3000</c>, without duplicates.</param>
public sealed record Listener(int Pid, string Command, IReadOnlyList<string> Addresses)
{
    public bool Equals(Listener? other) =>
        other != null && Pid == other.Pid && Command == other.Command && Addresses.SequenceEqual(other.Addresses);

    public override int GetHashCode() => HashCode.Combine(Pid, Command);
}

/// <summary>
/// Lists the processes listening on a TCP port: <c>lsof</c> (<see cref="Ports.LsofArguments"/>,
/// <see cref="Ports.Parse"/>) on the Mac. The Windows app plugs in its own, like the TCP table.
/// </summary>
public interface IPortListenerSource
{
    Task<IReadOnlyList<Listener>> ListenersAsync(int port, CancellationToken cancellationToken = default);
}

public static class Ports
{
    /// <summary>The port a <c>kill</c> query asks for: <c>:3000</c> or a bare <c>3000</c>, within 1–65535.</summary>
    public static int? Port(string query)
    {
        var text = SwiftText.Trim(query);
        if (text.StartsWith(':')) text = text[1..];
        if (text.Length == 0 || !text.All(char.IsAsciiDigit)) return null;
        if (!int.TryParse(text, out var port) || port is < 1 or > 65535) return null;
        return port;
    }

    /// <summary>The arguments for <c>lsof</c> to list the listeners on <paramref name="port"/> in its field format.</summary>
    public static string[] LsofArguments(int port) =>
        ["lsof", "-nP", $"-iTCP:{port}", "-sTCP:LISTEN", "-F", "pcn"];

    /// <summary>
    /// Parses <c>lsof -F pcn</c> output: a <c>p</c> line starts a process, <c>c</c> names it, <c>n</c>
    /// lines are its addresses; other fields, like the <c>f</c> file descriptors, are skipped.
    /// </summary>
    public static List<Listener> Parse(string output)
    {
        var listeners = new List<Listener>();
        int? pid = null;
        var command = "";
        var addresses = new List<string>();
        void Flush()
        {
            if (pid is { } p) listeners.Add(new Listener(p, command, addresses));
        }
        foreach (var line in SwiftText.Lines(output))
        {
            var value = line[1..];
            switch (line[0])
            {
                case 'p':
                    Flush();
                    pid = int.TryParse(value, System.Globalization.NumberStyles.AllowLeadingSign,
                        System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
                    command = "";
                    addresses = [];
                    break;
                case 'c': command = value; break;
                case 'n':
                    if (!addresses.Contains(value)) addresses.Add(value);
                    break;
            }
        }
        Flush();
        return listeners;
    }
}
