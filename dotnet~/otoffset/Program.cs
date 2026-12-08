using System.Diagnostics;
using System.Globalization;
using System.Text;
using OurTaiko;
using OurTaiko.Offset;

// otoffset <song.tja>... [--audio <file>] [--per-course] [--tsv] [--max-window <ms>]
// Measures how far each TJA's OFFSET is from its audio (WAVE, decoded by ffmpeg to 16 kHz mono).
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

var files = new List<string>();
string audioOverride = null;
bool perCourse = false, tsv = false;
var options = new OffsetOptions();
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--audio" && i + 1 < args.Length) audioOverride = args[++i];
    else if (args[i] == "--per-course") perCourse = true;
    else if (args[i] == "--tsv") tsv = true;
    else if (args[i] == "--max-window" && i + 1 < args.Length) options.MaxWindowMs = double.Parse(args[++i], CultureInfo.InvariantCulture);
    else if (args[i] is "-h" or "--help") { Usage(); return 0; }
    else files.Add(args[i]);
}
if (files.Count == 0 || (audioOverride != null && files.Count > 1)) { Usage(); return 2; }

int failures = 0;
foreach (string file in files)
{
    try { Measure(file); }
    catch (Exception e)
    {
        if (tsv) Console.WriteLine($"{file}\terror\t{e.Message.Replace('\t', ' ').Replace('\n', ' ')}");
        else Console.Error.WriteLine($"{file}: {e.Message}");
        failures++;
    }
}
return failures == 0 ? 0 : 1;

void Measure(string file)
{
    string text = ReadTja(file);
    var info = SongInfo.Read(text);
    string audio = audioOverride ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file)), info.Wave);
    if (!File.Exists(audio)) throw new FileNotFoundException($"audio not found: {audio}");
    var clock = Stopwatch.StartNew();
    var envelope = OnsetEnvelope.Build(Decode(audio));
    var song = OffsetAnalyzer.Measure(envelope, TjaNoteTimes.OfSong(text), options);
    if (tsv) { Console.WriteLine(Row(file, text, info, envelope, song, options)); return; }
    Console.WriteLine($"{file}");
    Console.WriteLine($"  song    {song}");
    if (!double.IsNaN(song.DeltaMs))
        Console.WriteLine($"          OFFSET:{info.Offset.ToString("0.###", CultureInfo.InvariantCulture)} -> OFFSET:{song.TjaOffset(info.Offset).ToString("0.###", CultureInfo.InvariantCulture)}");
    if (perCourse)
        foreach (var block in info.Blocks)
        {
            if (!block.HasNotes || block.Difficulty < Difficulty.Easy) continue;
            var chart = TjaParser.Parse(text, block.Course, block.Side);
            var r = OffsetAnalyzer.Measure(envelope, TjaNoteTimes.Of(chart), options);
            Console.WriteLine($"  {(block.Course + (block.Side == "single" ? "" : " " + block.Side)),-7} {r}");
        }
    Console.WriteLine($"  ({clock.ElapsedMilliseconds} ms)");
}

// One line per song: the song measurement, then the spread of the courses that measured
// High or Medium on their own (course:Δ pairs in the last column).
static string Row(string file, string text, SongInfo info, OnsetEnvelope envelope, OffsetResult song, OffsetOptions options)
{
    var courses = new List<string>();
    double min = double.MaxValue, max = double.MinValue;
    foreach (var block in info.Blocks)
    {
        if (!block.HasNotes || block.Difficulty < Difficulty.Easy || block.Side != "single") continue;
        var r = OffsetAnalyzer.Measure(envelope, TjaNoteTimes.Of(TjaParser.Parse(text, block.Course, block.Side)), options);
        courses.Add($"{block.Course}:{F(r.DeltaMs)}:{r.Confidence.ToString()[0]}");
        if (r.Confidence != OffsetConfidence.Unreliable) { min = Math.Min(min, r.DeltaMs); max = Math.Max(max, r.DeltaMs); }
    }
    string rival = song.Candidates.Length > 1 ? F(song.Candidates[1].DeltaMs) + "@" + song.Candidates[1].RelativeScore.ToString("0.00") : "";
    return string.Join("\t", file, song.Confidence, F(song.DeltaMs), F(song.Contrast, "0.00"), F(song.ScatterMs), F(song.DriftMs),
        F(song.WindowMs, "0"), song.NoteCount, song.BeyondWindow ? 1 : 0, rival, info.Offset.ToString("0.###"),
        max >= min ? F(max - min) : "", song.Reason, string.Join(" ", courses));
}

static string F(double v, string format = "0.0") => double.IsNaN(v) ? "" : v.ToString(format, CultureInfo.InvariantCulture);

static string ReadTja(string file)
{
    byte[] bytes = File.ReadAllBytes(file);
    try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('﻿'); }
    catch (DecoderFallbackException) { return Encoding.GetEncoding(932).GetString(bytes); }
}

// ffmpeg's decode, resampled to the analyser's rate. The game decodes with BASS; for MP3 without
// gapless metadata the two may differ by the decoder delay (about 26 ms at 44.1 kHz).
static float[] Decode(string path)
{
    var start = new ProcessStartInfo("ffmpeg") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
    foreach (string a in new[] { "-v", "error", "-i", path, "-ac", "1", "-ar", OnsetEnvelope.SampleRate.ToString(), "-f", "f32le", "-" })
        start.ArgumentList.Add(a);
    using var process = Process.Start(start) ?? throw new InvalidOperationException("cannot start ffmpeg");
    var errors = process.StandardError.ReadToEndAsync();
    using var buffer = new MemoryStream();
    process.StandardOutput.BaseStream.CopyTo(buffer);
    process.WaitForExit();
    if (process.ExitCode != 0) throw new InvalidOperationException("ffmpeg: " + errors.Result.Trim());
    var bytes = buffer.GetBuffer();
    var samples = new float[buffer.Length / 4];
    Buffer.BlockCopy(bytes, 0, samples, 0, samples.Length * 4);
    return samples;
}

static void Usage() => Console.Error.WriteLine("usage: otoffset <song.tja>... [--audio <file>] [--per-course] [--tsv] [--max-window <ms>]");
