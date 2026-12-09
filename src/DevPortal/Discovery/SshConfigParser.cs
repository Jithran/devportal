using System.Text;

namespace DevPortal.Discovery;

public sealed record SshHost(IReadOnlyList<string> Names, string HostName, string? User, int Port, string? IdentityFile);

/// <summary>
/// Reads only Host, HostName, User, Port, IdentityFile (the file name, never the file) and Include from an OpenSSH client config.
/// </summary>
public static class SshConfigParser
{
    private const int MaxIncludeDepth = 5;
    private static readonly char[] Wildcards = ['*', '?'];

    /// <returns>Null when the file does not exist.</returns>
    public static IReadOnlyList<SshHost>? Parse(string path)
    {
        if (!File.Exists(path))
            return null;
        var hosts = new List<SshHost>();
        ParseFile(path, Path.GetDirectoryName(Path.GetFullPath(path))!, 0, hosts);
        return hosts;
    }

    private static void ParseFile(string path, string baseDirectory, int depth, List<SshHost> hosts)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        List<string>? names = null;
        string? hostName = null, user = null, identity = null;
        int? port = null;

        void Flush()
        {
            if (names is { Count: > 0 })
                hosts.Add(new SshHost(names, (hostName ?? names[0]).Replace("%h", names[0]), user, port ?? 22, identity));
            names = null;
            hostName = user = identity = null;
            port = null;
        }

        foreach (var line in lines)
        {
            var tokens = Tokenize(line);
            if (tokens.Count < 2)
                continue;
            var value = tokens[1];
            switch (tokens[0].ToLowerInvariant())
            {
                case "host":
                    Flush();
                    // Patterns match many hosts rather than name one, so they are not aliases to list.
                    names = tokens.Skip(1).Where(t => t.IndexOfAny(Wildcards) < 0 && !t.StartsWith('!')).ToList();
                    break;
                case "match":
                    Flush();
                    break;
                case "hostname" when names is not null:
                    hostName ??= value;
                    break;
                case "user" when names is not null:
                    user ??= value;
                    break;
                case "port" when names is not null && int.TryParse(value, out var parsed):
                    port ??= parsed;
                    break;
                case "identityfile" when names is not null:
                    identity ??= Path.GetFileName(value.Replace('\\', '/'));
                    break;
                case "include" when depth < MaxIncludeDepth:
                    foreach (var target in tokens.Skip(1).SelectMany(t => Expand(t, baseDirectory)))
                        ParseFile(target, baseDirectory, depth + 1, hosts);
                    break;
            }
        }
        Flush();
    }

    // shortcut: a wildcard is honoured in the last path segment only, upgrade when a config globs directories.
    private static IEnumerable<string> Expand(string pattern, string baseDirectory)
    {
        if (pattern.StartsWith("~/"))
            pattern = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), pattern[2..]);
        var full = Path.GetFullPath(pattern, baseDirectory);
        if (full.IndexOfAny(Wildcards) < 0)
            return [full];
        var directory = Path.GetDirectoryName(full)!;
        return Directory.Exists(directory)
            ? Directory.GetFiles(directory, Path.GetFileName(full)).OrderBy(f => f, StringComparer.Ordinal)
            : [];
    }

    // Keyword and value split on whitespace or the first '=', quotes group a value, '#' outside quotes starts a comment.
    private static List<string> Tokenize(string line)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        var started = false;
        foreach (var c in line)
        {
            if (c == '"')
            {
                quoted = !quoted;
                started = true;
            }
            else if (c == '#' && !quoted)
                break;
            else if (!quoted && (char.IsWhiteSpace(c) || (c == '=' && (tokens.Count == 0 || (tokens.Count == 1 && !started)))))
            {
                if (started)
                    tokens.Add(current.ToString());
                current.Clear();
                started = false;
            }
            else
            {
                current.Append(c);
                started = true;
            }
        }
        if (started)
            tokens.Add(current.ToString());
        return tokens;
    }
}
