using System.IO;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using MpcHcVideoEditor.Dialogs;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.Models;

public enum JobState { Waiting, Running, Done, Failed, Canceled }

public enum StepKind
{
    Cut, Join, RemoveSilences, Crop, Convert, StripAudio, RemoveAudio, Compress, Watermark, Animation
}

/// <summary>A cut as a job stores it: only what decides what gets written.</summary>
public sealed record CutData(int Index, double Start, double End, bool Flipped, double Speed, Rotation Rotation,
                             bool Muted, double FadeIn, double FadeOut,
                             double CropX, double CropY, double CropWidth, double CropHeight, string? Label)
{
    public static CutData From(Bookmark b) => new(b.Index, b.StartSeconds, b.EndSeconds, b.IsFlipped, b.Speed,
        b.Rotation, b.IsMuted, b.FadeInSeconds, b.FadeOutSeconds, b.CropX, b.CropY, b.CropWidth, b.CropHeight, b.Label);

    public Bookmark ToBookmark()
    {
        var b = new Bookmark
        {
            Index = Index, StartSeconds = Start, EndSeconds = End, IsFlipped = Flipped, Speed = Speed,
            Rotation = Rotation, IsMuted = Muted, FadeInSeconds = FadeIn, FadeOutSeconds = FadeOut, Label = Label
        };
        b.SetCrop(CropX, CropY, CropWidth, CropHeight);
        return b;
    }
}

/// <summary>The encoding settings in force when a job was added.</summary>
public sealed record EncoderSnapshot(VideoEncoder Encoder, string QualityArgs, bool PreciseCuts,
                                     bool SmartCuts, bool NormalizeAudio);

/// <summary>One output file: what to read, what to do, what to write.</summary>
public sealed class QueueStep
{
    public StepKind Kind { get; set; }
    public List<string> Inputs { get; set; } = new();
    public string Output { get; set; } = string.Empty;

    /// <summary>The user chose Overwrite, so a file already there is replaced.</summary>
    public bool MayOverwrite { get; set; }

    /// <summary>Written already, so a retry leaves it alone.</summary>
    public bool Finished { get; set; }

    public List<CutData> Cuts { get; set; } = new();
    public string FormatKey { get; set; } = string.Empty;

    public double CropX { get; set; }
    public double CropY { get; set; }
    public double CropWidth { get; set; } = 1;
    public double CropHeight { get; set; } = 1;
    public long TargetBytes { get; set; }
    public FFmpegService.WatermarkSpec? Watermark { get; set; }
    public bool Webp { get; set; }
    public int Fps { get; set; }
    public int Width { get; set; }
    public SilenceSettings? Silence { get; set; }

    /// <summary>A playlist the output is added to once written.</summary>
    public string? PlaylistPath { get; set; }

    /// <summary>A quick save, which puts a check on the row it came from.</summary>
    public bool QuickSave { get; set; }
}

/// <summary>
/// One entry in the queue. Holds everything it needs, so nothing done in the
/// editor after it is added changes what it writes.
/// </summary>
public sealed partial class QueueJob : ObservableObject
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>What it is doing, e.g. "Merging cuts".</summary>
    public string Title { get; set; } = string.Empty;

    public List<QueueStep> Steps { get; set; } = new();

    /// <summary>The job whose output this one reads, if any.</summary>
    public Guid? After { get; set; }

    public EncoderSnapshot Encoder { get; set; } = new(VideoEncoder.Software, "-preset faster -crf 20", true, false, false);

    /// <summary>Originals to delete once every job reading them is done.</summary>
    public List<string> DeleteSources { get; set; } = new();

    /// <summary>A bookmarks file to delete on the same terms.</summary>
    public string? DeleteCsv { get; set; }

    /// <summary>What that file held when the job was added.</summary>
    public string? CsvContent { get; set; }

    [ObservableProperty] private JobState _state;

    /// <summary>Why it failed or was skipped, or something worth saying about it.</summary>
    [ObservableProperty] private string _note = string.Empty;

    /// <summary>Paused with nothing running, and this is the task that would start.</summary>
    [ObservableProperty]
    [property: JsonIgnore]
    private bool _canResume;

    partial void OnStateChanged(JobState value) => OnPropertyChanged(nameof(StateDisplay));
    partial void OnNoteChanged(string value) => OnPropertyChanged(nameof(StateDisplay));

    [JsonIgnore]
    public string StateDisplay => Note.Length == 0 ? State.ToString() : $"{State}: {Note}";

    [JsonIgnore]
    public IEnumerable<string> Inputs => Steps.SelectMany(s => s.Inputs).Distinct(StringComparer.OrdinalIgnoreCase);

    [JsonIgnore]
    public string SourceDisplay => string.Join(", ", Inputs.Select(i => Path.GetFileName(i)));

    /// <summary>
    /// What the task list row names. A merge or a split shows the file it is
    /// writing, so a split moves on as each clip finishes; the rest show what
    /// they read.
    /// </summary>
    [JsonIgnore]
    public string RowDisplay =>
        Title is "Merging cuts" or "Merging files" or "Trimming cut" or "Splitting clips" &&
        (Steps.FirstOrDefault(s => !s.Finished) ?? Steps.LastOrDefault()) is { } step
            ? Path.GetFileName(step.Output)
            : SourceDisplay;

    [JsonIgnore]
    public string RowTip => RowDisplay == SourceDisplay ? SourceDisplay : $"{RowDisplay}\nfrom {SourceDisplay}";

    [JsonIgnore]
    public string OutputDisplay => Steps.Count == 1
        ? Path.GetFileName(Steps[0].Output)
        : $"{Path.GetFileName(Steps.FirstOrDefault()?.Output)} + {Steps.Count - 1} more";

    /// <summary>Tells the list the names it shows have changed.</summary>
    public void NamesChanged()
    {
        OnPropertyChanged(nameof(SourceDisplay));
        OnPropertyChanged(nameof(OutputDisplay));
        OnPropertyChanged(nameof(RowDisplay));
        OnPropertyChanged(nameof(RowTip));
    }
}
