using System.Text;

namespace Kitte.Tests;

public sealed class UpdatesTests
{
    private static readonly string Sum = "sha256:" + string.Concat(Enumerable.Repeat("Ab", 32));

    // The version is not in the installer's name, so a file of another version
    // cannot be told by it: the version comes from the tag alone.
    private static byte[] Answer(string tag = "v1.2.0", string name = AppRelease.Installer, string? digest = "", string host = "api.github.com", bool draft = false)
    {
        var d = digest == "" ? $"\"{Sum}\"" : digest is null ? "null" : $"\"{digest}\"";
        return Encoding.UTF8.GetBytes($$"""
        {"tag_name":"{{tag}}","body":"חדש","draft":{{(draft ? "true" : "false")}},"prerelease":false,
         "assets":[{"name":"Kitte-1.2.0.dmg","url":"https://api.github.com/a/1","size":5,"digest":null},
                   {"name":"{{name}}","url":"https://{{host}}/a/2","size":7,"digest":{{d}}}]}
        """);
    }

    [Test] public void VersionsCompareByNumber()
    {
        static AppVersion V(string s) => Require(AppVersion.From(s));
        Expect(V("1.9.0") < V("1.10.0"));
        Expect(V("v1.0") == V("1.0.0") && V("v1.0").GetHashCode() == V("1.0.0").GetHashCode());
        Expect(!(V("1.1.0") < V("1.1.0")));
        Expect(V("1.1.1") > V("1.1"));
        foreach (var bad in new[] { "", "1..2", "abc", "1.0-beta", "1.-2", "1.2.3.4.5" }) Expect(AppVersion.From(bad) is null, bad);
    }

    [Test] public void ReadsTheUpdateFileOnly()
    {
        var r = Require(AppRelease.From(Answer()));
        Same(r.Version.ToString(), "1.2.0");
        Same(r.File.AbsolutePath, "/a/2");
        Same(r.Sha256, string.Concat(Enumerable.Repeat("ab", 32)));
        Expect(r.Size == 7 && r.Notes == "חדש");
    }

    [Test] public void RefusesWhatCannotBeChecked()
    {
        Expect(AppRelease.From(Answer(digest: null)) is null);
        Expect(AppRelease.From(Answer(digest: "sha256:12")) is null);
        Expect(AppRelease.From(Answer(host: "example.com")) is null);
        Expect(AppRelease.From(Answer(tag: "soon")) is null);
        // The Mac's own file is not for a PC.
        Expect(AppRelease.From(Answer(name: "Kitte-1.2.0-update.zip")) is null);
        Expect(AppRelease.From(Answer(draft: true)) is null);
        Expect(AppRelease.From(Encoding.UTF8.GetBytes("{\"message\":\"Not Found\"}")) is null);
    }
}
