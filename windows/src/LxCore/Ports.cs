using System.Buffers.Binary;
using System.Net;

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
    /// The listening sockets in a table from <c>GetExtendedTcpTable</c> with
    /// <c>TCP_TABLE_OWNER_PID_LISTENER</c>: a <c>MIB_TCPTABLE_OWNER_PID</c>, or with
    /// <paramref name="ipv6"/> a <c>MIB_TCP6TABLE_OWNER_PID</c>, as the bytes Windows wrote. Each is
    /// its process, its address as <c>lsof</c> prints it (<c>*:3000</c>, <c>127.0.0.1:3000</c>,
    /// <c>[::1]:3000</c>) and its port. Rows past the end of <paramref name="table"/> are ignored.
    /// </summary>
    public static List<(int Pid, string Address, int Port)> ParseTcpTable(ReadOnlySpan<byte> table, bool ipv6)
    {
        var rows = new List<(int, string, int)>();
        if (table.Length < 4) return rows;
        var count = BinaryPrimitives.ReadUInt32LittleEndian(table);
        int size = ipv6 ? 56 : 24;
        for (long i = 0; i < count; i++)
        {
            var offset = 4 + i * size;
            if (offset + size > table.Length) break;
            var row = table.Slice((int)offset, size);
            uint state;
            int pid, port;
            string host;
            if (ipv6)
            {
                var address = new IPAddress(row[..16].ToArray());
                port = row[20] << 8 | row[21];
                state = BinaryPrimitives.ReadUInt32LittleEndian(row[48..]);
                pid = (int)BinaryPrimitives.ReadUInt32LittleEndian(row[52..]);
                host = address.Equals(IPAddress.IPv6Any) ? "*" : $"[{address}]";
            }
            else
            {
                state = BinaryPrimitives.ReadUInt32LittleEndian(row);
                var address = new IPAddress(row[4..8].ToArray());
                port = row[8] << 8 | row[9];
                pid = (int)BinaryPrimitives.ReadUInt32LittleEndian(row[20..]);
                host = address.Equals(IPAddress.Any) ? "*" : address.ToString();
            }
            // MIB_TCP_STATE_LISTEN.
            if (state != 2) continue;
            rows.Add((pid, $"{host}:{port}", port));
        }
        return rows;
    }

    /// <summary>
    /// The processes listening on <paramref name="port"/> among <paramref name="rows"/> (from
    /// <see cref="ParseTcpTable"/>), in the order they first appear, each with its addresses once;
    /// <paramref name="command"/> names a process.
    /// </summary>
    public static List<Listener> Listeners(
        IEnumerable<(int Pid, string Address, int Port)> rows, int port, Func<int, string> command)
    {
        var order = new List<int>();
        var addresses = new Dictionary<int, List<string>>();
        foreach (var (pid, address, rowPort) in rows)
        {
            if (rowPort != port) continue;
            if (!addresses.TryGetValue(pid, out var list))
            {
                list = [];
                addresses[pid] = list;
                order.Add(pid);
            }
            if (!list.Contains(address)) list.Add(address);
        }
        return order.Select(pid => new Listener(pid, command(pid), addresses[pid])).ToList();
    }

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
