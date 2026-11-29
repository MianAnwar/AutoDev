using System.Text;
using AutoDev.Activities.GitHubWriter.Changesets;

namespace AutoDev.Activities.Tests.GitHub;

/// <summary>The strict patch applier behind "head tree = base tree + changeset" (spec Sections 9.1 and 10.4).</summary>
public sealed class UnifiedDiffTests
{
    private static byte[] B(string s) => Encoding.UTF8.GetBytes(s);
    private static string S(byte[]? b) => b is null ? "<deleted>" : Encoding.UTF8.GetString(b);

    [Fact]
    public void ModifiesAddsAndDeletes()
    {
        IReadOnlyList<FilePatch> patches = UnifiedDiff.Parse("""
            diff --git a/a.txt b/a.txt
            index 1..2 100644
            --- a/a.txt
            +++ b/a.txt
            @@ -1,3 +1,3 @@
             one
            -two
            +TWO
             three
            diff --git a/new.txt b/new.txt
            new file mode 100755
            --- /dev/null
            +++ b/new.txt
            @@ -0,0 +1,2 @@
            +x
            +y
            diff --git a/old.txt b/old.txt
            deleted file mode 100644
            --- a/old.txt
            +++ /dev/null
            @@ -1 +0,0 @@
            -gone
            """ + "\n");
        Assert.Equal("one\nTWO\nthree\n", S(UnifiedDiff.Apply(patches[0], B("one\ntwo\nthree\n"))));
        Assert.Equal(("x\ny\n", "100755"), (S(UnifiedDiff.Apply(patches[1], null)), patches[1].Mode));
        Assert.Null(UnifiedDiff.Apply(patches[2], B("gone\n")));
    }

    [Fact]
    public void KeepsUnchangedLinesAndHandlesMissingFinalNewline()
    {
        FilePatch patch = UnifiedDiff.Parse("diff --git a/f b/f\n--- a/f\n+++ b/f\n@@ -3,1 +3,1 @@\n-c\n\\ No newline at end of file\n+C\n\\ No newline at end of file\n")[0];
        Assert.Equal("a\nb\nC", S(UnifiedDiff.Apply(patch, B("a\nb\nc"))));
    }

    [Theory]
    [InlineData("one\nchanged\nthree\n", "context_mismatch")]
    [InlineData("one\ntwo\n", "context_mismatch")]
    public void RefusesAPatchThatDoesNotMatchTheParent(string parent, string reason)
    {
        FilePatch patch = UnifiedDiff.Parse("diff --git a/a b/a\n--- a/a\n+++ b/a\n@@ -1,3 +1,3 @@\n one\n-two\n+TWO\n three\n")[0];
        Assert.Equal(reason, Assert.Throws<ChangesetException>(() => UnifiedDiff.Apply(patch, B(parent))).ReasonCode);
    }

    [Theory]
    [InlineData("diff --git a/a b/b\nsimilarity index 100%\nrename from a\nrename to b\n")]
    [InlineData("diff --git a/a b/a\nold mode 100644\nnew mode 100755\n")]
    [InlineData("diff --git a/a.png b/a.png\nindex 1..2 100644\nBinary files a/a.png and b/a.png differ\n")]
    [InlineData("diff --git a/sub b/sub\nnew file mode 160000\n--- /dev/null\n+++ b/sub\n@@ -0,0 +1 @@\n+Subproject commit 1\n")]
    [InlineData("diff --git a/../etc/passwd b/../etc/passwd\n--- a/x\n+++ b/x\n@@ -1 +1 @@\n-a\n+b\n")]
    public void RefusesUnsupportedChanges(string diff) => Assert.Throws<ChangesetException>(() => UnifiedDiff.Parse(diff));

    [Fact]
    public void RefusesAddingAFileThatExists()
    {
        FilePatch add = UnifiedDiff.Parse("diff --git a/n b/n\nnew file mode 100644\n--- /dev/null\n+++ b/n\n@@ -0,0 +1 @@\n+x\n")[0];
        Assert.Equal("file_exists", Assert.Throws<ChangesetException>(() => UnifiedDiff.Apply(add, B("x\n"))).ReasonCode);
    }
}
