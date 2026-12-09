using DevPortal.Discovery;

namespace DevPortal.Tests;

public sealed class SshConfigParserTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("devportal-ssh-").FullName;

    [Fact]
    public void Parses_aliases_follows_includes_and_skips_wildcards()
    {
        Directory.CreateDirectory(Path.Combine(root, "conf.d"));
        File.WriteAllText(Path.Combine(root, "conf.d", "extra"), "Host venus\n  HostName 10.0.0.9\n  Port=2222\n");
        File.WriteAllText(Path.Combine(root, "config"), """
            # comment
            Include conf.d/*
            Host mars mars-alt
              hostname "mars.example.com"
              USER deploy
              IdentityFile ~/.ssh/id_mars   # trailing comment
            Host *
              User ignored
            Host *.corp !skipped
              HostName ignored.example.com
            Host depot
              Port 22
              Port 99
            """);

        var hosts = SshConfigParser.Parse(Path.Combine(root, "config"))!;

        Assert.Equal(
        [
            new SshHost(["venus"], "10.0.0.9", null, 2222, null),
            new SshHost(["mars", "mars-alt"], "mars.example.com", "deploy", 22, "id_mars"),
            new SshHost(["depot"], "depot", null, 22, null),
        ], hosts, new SshHostComparer());
    }

    [Fact]
    public void Missing_config_is_null()
    {
        Assert.Null(SshConfigParser.Parse(Path.Combine(root, "nope")));
    }

    public void Dispose() => Directory.Delete(root, true);

    private sealed class SshHostComparer : IEqualityComparer<SshHost>
    {
        public bool Equals(SshHost? a, SshHost? b) =>
            a!.Names.SequenceEqual(b!.Names) && (a.HostName, a.User, a.Port, a.IdentityFile) == (b.HostName, b.User, b.Port, b.IdentityFile);

        public int GetHashCode(SshHost host) => host.HostName.GetHashCode();
    }
}
