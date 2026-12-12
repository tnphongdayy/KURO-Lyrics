using Kuro.NativeHost;

static class SearchMatcherTests
{
    private static int failures;
    private static void Check(string name, bool passed)
    {
        Console.WriteLine((passed ? "PASS " : "FAIL ") + name);
        if (!passed) failures++;
    }

    public static int Main()
    {
        var score = LyricsClient.CandidateScore(
            "HÀO QUANG (feat. RHYDER, Dương Domic & Pháp Kiều)",
            "ANH TRAI \"SAY HI\"",
            "ANH TRAI SAY HI, Tập 5",
            245000,
            "HÀO QUANG",
            "RHYDER, Dương Domic & Pháp Kiều",
            "ANH TRAI SAY HI, Tập 5",
            245);
        Check("featured title and compilation artist matched by album and duration", score > 0);

        var exactArtist = LyricsClient.CandidateScore("Vùng An Toàn", "B Ray", "", 263444,
            "Vùng An Toàn", "B Ray", "", 263);
        Check("exact Vietnamese title and artist", exactArtist > 0);

        var liveVersion = LyricsClient.CandidateScore("HÀO QUANG (feat. RHYDER)", "ANH TRAI SAY HI",
            "ANH TRAI SAY HI, Tập 5", 214000,
            "HÀO QUANG", "RHYDER", "ANH TRAI SAY HI, Tập 5", 245);
        Check("different-length live version is rejected", liveVersion == -1);

        var otherTitle = LyricsClient.CandidateScore("HÀO QUANG", "ANH TRAI SAY HI", "", 245000,
            "Không Thể Say", "HIEUTHUHAI", "", 245);
        Check("unrelated title is rejected", otherTitle == -1);

        var cover = LyricsClient.CandidateScore("Vùng An Toàn", "B Ray", "", 263000,
            "Vùng An Toàn", "Random Artist", "", 268);
        Check("unrelated cover is rejected unless time agrees very closely", cover == -1);

        var unknownDuration = LyricsClient.CandidateScore("Vùng An Toàn", "B Ray", "", 0,
            "Vùng An Toàn", "B Ray", "", 263);
        Check("known artist works without duration", unknownDuration > 0);

        Console.WriteLine(failures == 0 ? "All candidate matching regression tests passed." :
            $"{failures} tests failed.");
        return failures == 0 ? 0 : 1;
    }
}
