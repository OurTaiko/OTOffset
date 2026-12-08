using System.Collections.Generic;

namespace OurTaiko.Offset
{
    // The note times OffsetAnalyzer measures, from TJAParser's charts.
    public static class TjaNoteTimes
    {
        // Audio seconds of every note a player strikes on the music: dons, kas, big notes, Kadon,
        // Ad-Lib, and the heads of drumrolls and balloons; mines are left out. Every route of a branch
        // is included (they are all written on the same music; OffsetAnalyzer merges equal times).
        public static List<double> Of(TaikoChart chart)
        {
            var times = new List<double>(chart.Notes.Count);
            foreach (var note in chart.Notes)
                if (!note.IsMine) times.Add(note.Time);
            return times;
        }

        // Every playable course of a TJA file together: OFFSET is one header for all of them, so
        // their notes are measured as one set. The single-player blocks are used when a course has
        // both single and double-play blocks.
        public static List<double> OfSong(string text)
        {
            var info = SongInfo.Read(text);
            var times = new List<double>();
            var seen = new HashSet<Difficulty>();
            foreach (var block in info.Blocks)
            {
                if (!block.HasNotes || block.Difficulty < Difficulty.Easy || block.Side != "single" || !seen.Add(block.Difficulty)) continue;
                times.AddRange(Of(TjaParser.Parse(text, block.Course, block.Side)));
            }
            if (times.Count == 0)
                foreach (var block in info.Blocks)
                    if (block.HasNotes && block.Difficulty >= Difficulty.Easy) { times.AddRange(Of(TjaParser.Parse(text, block.Course, block.Side))); break; }
            return times;
        }
    }
}
