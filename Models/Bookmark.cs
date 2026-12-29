using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MpcHcVideoEditor.Models;

/// <summary>
/// A quarter-turn applied to a clip when it is written.
/// </summary>
/// <remarks>
/// Quarter turns only. Anything else has to pad or crop to fit a rectangle,
/// which is a different feature with its own questions — and the reason to
/// rotate here is almost always footage that arrived a quarter turn out.
///
/// Serialized by name, so the order of these members is not load-bearing.
/// </remarks>
public enum Rotation
{
    /// <summary>Written as recorded.</summary>
    None,

    /// <summary>A quarter turn clockwise.</summary>
    Clockwise,

    /// <summary>A quarter turn anticlockwise.</summary>
    Counterclockwise,

    /// <summary>A half turn. Direction does not apply.</summary>
    UpsideDown
}

/// <summary>
/// One mark in a clip's row of effect glyphs.
/// </summary>
/// <param name="Glyph">The character, or short text where no character will do.</param>
/// <param name="Alert">
/// Whether it is drawn in the warning colour rather than the ordinary one.
/// For mute alone: every other mark changes how a clip looks, and looking
/// wrong is obvious the moment it is played. Silence is not — a muted clip
/// plays perfectly and simply has nothing in it, which is the one of these
/// worth noticing before the merge rather than after.
/// </param>
public readonly record struct EffectMark(string Glyph, bool Alert);

public class Bookmark : INotifyPropertyChanged
{
    private int _index;
    private double _startSeconds;
    private double _endSeconds;
    private bool _isSelected;
    private bool _quickSaved;
    private bool _isCurrentStep;
    private bool _isHighlighted;
    private bool _isFlipped;
    private double _speed = 1.0;
    private Rotation _rotation;
    private bool _isMuted;
    private double _fadeInSeconds;
    private double _fadeOutSeconds;
    private string? _label;

    /// <summary>
    /// A copy for an operation to work from, so that editing, reloading or
    /// switching videos while it runs cannot change what it writes.
    /// </summary>
    public Bookmark Snapshot()
    {
        var copy = (Bookmark)MemberwiseClone();
        copy.PropertyChanged = null;
        return copy;
    }

    public int Index
    {
        get => _index;
        set { _index = value; OnPropertyChanged(); }
    }

    public double StartSeconds
    {
        get => _startSeconds;
        set
        {
            _startSeconds = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StartDisplay));
            OnPropertyChanged(nameof(DurationSeconds));
            OnPropertyChanged(nameof(DurationDisplay));

            // The saved mark described the range as it stood when it was
            // written; see QuickSaved.
            QuickSaved = false;

            // The row shows the length the saved clip will have, which is this
            // range divided by the speed. Moving either end changes it just as
            // surely as moving the slider does.
            OnPropertyChanged(nameof(EffectiveDurationDisplay));
            AnnounceOpenState();
        }
    }

    /// <summary>
    /// The closing time. Zero — or anything not after <see cref="StartSeconds"/>
    /// — means the bookmark is still open.
    /// </summary>
    /// <remarks>
    /// This is the single fact that decides whether a bookmark is open, and
    /// therefore whether the next timestamp opens a new one or closes this
    /// one. Setting it is the only way to close a bookmark, and zeroing it is
    /// the only way to reopen one.
    /// </remarks>
    public double EndSeconds
    {
        get => _endSeconds;
        set
        {
            _endSeconds = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(EndDisplay));
            OnPropertyChanged(nameof(DurationSeconds));
            OnPropertyChanged(nameof(DurationDisplay));

            // As in StartSeconds: a moved end is a different clip.
            QuickSaved = false;

            // The row shows the length the saved clip will have, which is this
            // range divided by the speed. Moving either end changes it just as
            // surely as moving the slider does.
            OnPropertyChanged(nameof(EffectiveDurationDisplay));
            AnnounceOpenState();
        }
    }

    /// <summary>
    /// Raises the notifications for everything derived from whether this
    /// bookmark is open, and drops the selection if it no longer has a range.
    /// </summary>
    private void AnnounceOpenState()
    {
        // The check survives a bookmark being reopened. It used to be cleared
        // here, on the reasoning that an open bookmark has no range to act on —
        // but that conflated "cannot be cut" with "cannot be checked", and the
        // check is the user's mark on a row, not a claim about what can be done
        // to it. Removing a closing timestamp to move it now leaves the row
        // checked, where before the check had to be found and restored.
        OnPropertyChanged(nameof(IsIncomplete));
        OnPropertyChanged(nameof(IsValid));
        OnPropertyChanged(nameof(ShowsHighlight));
        OnPropertyChanged(nameof(DisplayText));
    }

    /// <summary>
    /// Whether the user has checked this bookmark for the actions that work
    /// on a selection (merge, split, play selected, delete, edit times).
    /// </summary>
    /// <remarks>
    /// Any bookmark can be checked, including one with only an opening
    /// timestamp. This used to refuse to be set on an incomplete bookmark, and
    /// the checkbox was disabled to match — but that left a lone opening
    /// timestamp as the one row in the list the user could not mark, and so
    /// could not reach with "delete selected" either.
    ///
    /// Nothing downstream had to relax for this. The commands that cut, merge,
    /// play or flip already filter the checked rows to the complete ones
    /// (<see cref="IsValid"/>) rather than trusting the check alone, so an
    /// incomplete bookmark being checked is simply invisible to them.
    /// </remarks>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Whether this bookmark has been written out by the row's quick save
    /// button since its times were last changed.
    /// </summary>
    /// <remarks>
    /// Only the quick save button sets this, and only on a write that
    /// finished. It is the row's own memory of "I did that one" — the list of
    /// what has and has not been saved yet is otherwise only in the user's
    /// head, and on a long list that is where clips get saved twice and
    /// missed entirely.
    ///
    /// Deliberately not serialized. The claim is about a file that exists
    /// right now, and a mark restored from a bookmark file would be asserting
    /// something about a clip that might have been moved, renamed or deleted
    /// in between — a quiet lie is worse here than no answer at all.
    ///
    /// Moving either end clears it, in the setters above: a clip saved from
    /// 5s–12s is not the clip 5s–20s names, so the mark would be pointing at
    /// the wrong range the moment a nudge arrow is pressed.
    /// </remarks>
    public bool QuickSaved
    {
        get => _quickSaved;
        set
        {
            if (_quickSaved == value) return;
            _quickSaved = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Whether an operation is working on this bookmark at this moment.
    /// </summary>
    /// <remarks>
    /// Exactly one bookmark carries this at a time, and none between runs —
    /// the ViewModel clears the list before setting the next, so the mark
    /// cannot be left behind by a run that ended badly.
    ///
    /// Not serialized, and not undoable. It describes what the program is
    /// doing rather than anything about the cut, and a moment later it
    /// describes a different row.
    /// </remarks>
    public bool IsCurrentStep
    {
        get => _isCurrentStep;
        set
        {
            if (_isCurrentStep == value) return;
            _isCurrentStep = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Whether the user picked this pair out with the overlay's bullseye.
    /// A yellow box in every view; it changes nothing about the output.
    /// </summary>
    public bool IsHighlighted
    {
        get => _isHighlighted;
        set
        {
            if (_isHighlighted == value) return;
            _isHighlighted = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowsHighlight));
        }
    }

    /// <summary>Highlighted and still a pair: an open bookmark has no box.</summary>
    public bool ShowsHighlight => IsHighlighted && IsValid;

    public bool IsFlipped
    {
        get => _isFlipped;
        set
        {
            _isFlipped = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Prefix));
            OnPropertyChanged(nameof(EffectGlyphs));
            OnPropertyChanged(nameof(EffectMarks));
            OnPropertyChanged(nameof(ShowsRotationMark));
            OnPropertyChanged(nameof(HasEffects));
            OnPropertyChanged(nameof(FlipDisplay));
            OnPropertyChanged(nameof(RowMarkers));
        }
    }

    public double Speed
    {
        get => _speed;
        set
        {
            _speed = Math.Clamp(value, 0.25, 2.0);
            OnPropertyChanged();
            OnPropertyChanged(nameof(SpeedDisplay));
            OnPropertyChanged(nameof(SpeedShortDisplay));
            OnPropertyChanged(nameof(Prefix));
            OnPropertyChanged(nameof(EffectGlyphs));
            OnPropertyChanged(nameof(EffectMarks));
            OnPropertyChanged(nameof(ShowsRotationMark));
            OnPropertyChanged(nameof(HasEffects));
            OnPropertyChanged(nameof(EffectiveDurationDisplay));
            OnPropertyChanged(nameof(DurationDisplay)); // in case UI binds to it
        }
    }

    /// <summary>Quarter turn applied when this clip is written.</summary>
    public Rotation Rotation
    {
        get => _rotation;
        set
        {
            if (_rotation == value) return;
            _rotation = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(RotationDisplay));
            OnPropertyChanged(nameof(Prefix));
            OnPropertyChanged(nameof(EffectGlyphs));
            OnPropertyChanged(nameof(EffectMarks));
            OnPropertyChanged(nameof(ShowsRotationMark));
            OnPropertyChanged(nameof(HasEffects));
            OnPropertyChanged(nameof(RowMarkers));
        }
    }

    /// <summary>
    /// Whether this clip is silent in the output.
    /// </summary>
    /// <remarks>
    /// Silenced, not stripped. The audio stream stays in place carrying
    /// nothing — see the note in <c>FFmpegService.CreateSegmentAsync</c> for
    /// why dropping it outright would break a merge.
    /// </remarks>
    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (_isMuted == value) return;
            _isMuted = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MuteDisplay));
            OnPropertyChanged(nameof(Prefix));
            OnPropertyChanged(nameof(EffectGlyphs));
            OnPropertyChanged(nameof(EffectMarks));
            OnPropertyChanged(nameof(ShowsRotationMark));
            OnPropertyChanged(nameof(HasEffects));
            OnPropertyChanged(nameof(RowMarkers));
        }
    }

    /// <summary>
    /// Seconds of fade up from black and silence at the start of this clip.
    /// Zero for a hard start, which is the default.
    /// </summary>
    /// <remarks>
    /// Stored in seconds of the clip as written, so a fade on a half-speed cut
    /// lasts as long as it says it does rather than twice that.
    ///
    /// Not clamped against the clip's length here — a bookmark's times can move
    /// after a fade is set, and a fade that quietly shrank when a cut was
    /// shortened could not be restored by lengthening it again. The value is
    /// capped where it is used, in <c>FFmpegService.CreateSegmentAsync</c>.
    /// </remarks>
    public double FadeInSeconds
    {
        get => _fadeInSeconds;
        set
        {
            var clamped = Math.Max(0, value);
            if (Math.Abs(_fadeInSeconds - clamped) < 1e-6) return;
            _fadeInSeconds = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasFade));
            OnPropertyChanged(nameof(FadeDisplay));
            OnPropertyChanged(nameof(Prefix));
            OnPropertyChanged(nameof(EffectGlyphs));
            OnPropertyChanged(nameof(EffectMarks));
            OnPropertyChanged(nameof(ShowsRotationMark));
            OnPropertyChanged(nameof(HasEffects));
            OnPropertyChanged(nameof(RowMarkers));
        }
    }

    /// <inheritdoc cref="FadeInSeconds"/>
    /// <summary>
    /// Seconds of fade down to black and silence at the end of this clip.
    /// </summary>
    public double FadeOutSeconds
    {
        get => _fadeOutSeconds;
        set
        {
            var clamped = Math.Max(0, value);
            if (Math.Abs(_fadeOutSeconds - clamped) < 1e-6) return;
            _fadeOutSeconds = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasFade));
            OnPropertyChanged(nameof(FadeDisplay));
            OnPropertyChanged(nameof(Prefix));
            OnPropertyChanged(nameof(EffectGlyphs));
            OnPropertyChanged(nameof(EffectMarks));
            OnPropertyChanged(nameof(ShowsRotationMark));
            OnPropertyChanged(nameof(HasEffects));
            OnPropertyChanged(nameof(RowMarkers));
        }
    }

    /// <summary>Whether either end of this clip fades.</summary>
    public bool HasFade => FadeInSeconds > 0 || FadeOutSeconds > 0;

    // ------------------------------------------------------------------
    // Crop
    // ------------------------------------------------------------------

    /// <summary>
    /// The part of the frame this clip keeps, as fractions of the whole: left
    /// edge, top edge, width and height. The default is the whole frame.
    /// </summary>
    /// <remarks>
    /// Fractions rather than pixels, for two reasons. A cut list outlives the
    /// file it was made against — the same marks are used on a re-encode at a
    /// different size — and fractions survive that where 1920-wide pixel
    /// numbers would silently mean something else. And the crop is drawn on a
    /// preview a few hundred pixels across, so the number the user produces is
    /// a proportion no matter what is behind it.
    ///
    /// Measured on the frame <em>after</em> any flip and rotation, because that
    /// is the picture the box was drawn on. The filter chain puts crop after
    /// those two for the same reason.
    /// </remarks>
    public double CropX
    {
        get => _cropX;
        set => SetCropPart(ref _cropX, value);
    }

    /// <inheritdoc cref="CropX"/>
    public double CropY
    {
        get => _cropY;
        set => SetCropPart(ref _cropY, value);
    }

    /// <inheritdoc cref="CropX"/>
    public double CropWidth
    {
        get => _cropWidth;
        set => SetCropPart(ref _cropWidth, value);
    }

    /// <inheritdoc cref="CropX"/>
    public double CropHeight
    {
        get => _cropHeight;
        set => SetCropPart(ref _cropHeight, value);
    }

    private double _cropX;
    private double _cropY;
    private double _cropWidth = 1;
    private double _cropHeight = 1;

    private void SetCropPart(ref double field, double value, [CallerMemberName] string? name = null)
    {
        var clamped = Math.Clamp(value, 0, 1);
        if (Math.Abs(field - clamped) < 1e-6) return;

        field = clamped;
        OnPropertyChanged(name);
        OnPropertyChanged(nameof(HasCrop));
        OnPropertyChanged(nameof(CropDisplay));
        OnPropertyChanged(nameof(Prefix));
        OnPropertyChanged(nameof(EffectGlyphs));
        OnPropertyChanged(nameof(EffectMarks));
        OnPropertyChanged(nameof(ShowsRotationMark));
        OnPropertyChanged(nameof(HasEffects));
        OnPropertyChanged(nameof(RowMarkers));
    }

    /// <summary>Sets the whole rectangle at once.</summary>
    /// <remarks>
    /// One call rather than four assignments, so a rectangle never passes
    /// through a half-applied state — four separate sets would raise four
    /// rounds of notifications, and anything redrawing from them would see
    /// a box that was briefly the new width at the old position.
    /// </remarks>
    public void SetCrop(double x, double y, double width, double height)
    {
        _cropX = Math.Clamp(x, 0, 1);
        _cropY = Math.Clamp(y, 0, 1);
        _cropWidth = Math.Clamp(width, 0, 1 - _cropX);
        _cropHeight = Math.Clamp(height, 0, 1 - _cropY);

        OnPropertyChanged(nameof(CropX));
        OnPropertyChanged(nameof(CropY));
        OnPropertyChanged(nameof(CropWidth));
        OnPropertyChanged(nameof(CropHeight));
        OnPropertyChanged(nameof(HasCrop));
        OnPropertyChanged(nameof(CropDisplay));
        OnPropertyChanged(nameof(Prefix));
        OnPropertyChanged(nameof(EffectGlyphs));
        OnPropertyChanged(nameof(EffectMarks));
        OnPropertyChanged(nameof(ShowsRotationMark));
        OnPropertyChanged(nameof(HasEffects));
        OnPropertyChanged(nameof(RowMarkers));
    }

    /// <summary>Puts the whole frame back.</summary>
    public void ClearCrop() => SetCrop(0, 0, 1, 1);

    /// <summary>
    /// Whether anything is actually trimmed off.
    /// </summary>
    /// <remarks>
    /// A tolerance rather than an equality test: the rectangle comes from a
    /// pointer dragged over a preview, so "the whole frame" arrives as
    /// 0.9998 as often as it arrives as 1. Half a percent of a 1920-wide frame
    /// is nine pixels, which is below what anyone is aiming at.
    /// </remarks>
    public bool HasCrop =>
        CropX > 0.005 || CropY > 0.005 || CropWidth < 0.995 || CropHeight < 0.995;

    /// <summary>How much of the frame is kept, in the row's voice.</summary>
    public string CropDisplay => HasCrop ? "cropped" : string.Empty;

    /// <summary>
    /// This clip's name — a chapter title, and something to tell twenty cuts
    /// apart by. Null or empty when the range is unnamed, which is the state
    /// the whole list is in while "use chapter names" is off.
    /// </summary>
    public string? Label
    {
        get => _label;
        set
        {
            var trimmed = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (_label == trimmed) return;
            _label = trimmed;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasLabel));
            OnPropertyChanged(nameof(DisplayText));
        }
    }

    /// <summary>
    /// Whether each of the four frame-nudge arrows has anywhere left to go.
    /// </summary>
    /// <remarks>
    /// Set by the view model, not worked out here: the limits depend on the
    /// row above and on the video's length, and a bookmark knows about neither.
    /// The arrows bind their visibility to these, so one that would refuse the
    /// click is simply not offered — a live arrow that does nothing reads as a
    /// broken button rather than as a limit being enforced.
    /// </remarks>
    public bool CanNudgeStartBack
    {
        get => _canNudgeStartBack;
        set { if (_canNudgeStartBack == value) return; _canNudgeStartBack = value; OnPropertyChanged(); }
    }

    /// <inheritdoc cref="CanNudgeStartBack"/>
    public bool CanNudgeStartForward
    {
        get => _canNudgeStartForward;
        set { if (_canNudgeStartForward == value) return; _canNudgeStartForward = value; OnPropertyChanged(); }
    }

    /// <inheritdoc cref="CanNudgeStartBack"/>
    public bool CanNudgeEndBack
    {
        get => _canNudgeEndBack;
        set { if (_canNudgeEndBack == value) return; _canNudgeEndBack = value; OnPropertyChanged(); }
    }

    /// <inheritdoc cref="CanNudgeStartBack"/>
    public bool CanNudgeEndForward
    {
        get => _canNudgeEndForward;
        set { if (_canNudgeEndForward == value) return; _canNudgeEndForward = value; OnPropertyChanged(); }
    }

    private bool _canNudgeStartBack;
    private bool _canNudgeStartForward;
    private bool _canNudgeEndBack;
    private bool _canNudgeEndForward;

    /// <summary>Whether this bookmark carries a name.</summary>
    public bool HasLabel => !string.IsNullOrWhiteSpace(_label);

    private object? _thumbnail;

    /// <summary>
    /// A frame from the start of this cut, for the storyboard's card. Null
    /// until something asks for it.
    /// </summary>
    /// <remarks>
    /// Filled in by the view model, and only while the storyboard is the view
    /// being shown — a frame per cut is an ffmpeg call per cut, which is not
    /// worth paying for a list of rows that would never draw them.
    ///
    /// Held as <c>object</c> rather than a BitmapSource so this file does not
    /// have to know what a bitmap is; binding neither knows nor cares.
    /// </remarks>
    public object? Thumbnail
    {
        get => _thumbnail;
        set { _thumbnail = value; OnPropertyChanged(); }
    }

    private object? _thumbnailEnd;

    /// <summary>
    /// A frame from the end of this cut, for the filmstrip layout's second
    /// picture. Null until something asks for it.
    /// </summary>
    /// <remarks>
    /// Fetched only by the one layout that shows it. It is the second ffmpeg
    /// call per cut that makes the filmstrip twice the wait of the others, so
    /// the other three never pay for it.
    /// </remarks>
    public object? ThumbnailEnd
    {
        get => _thumbnailEnd;
        set { _thumbnailEnd = value; OnPropertyChanged(); }
    }

    /// <summary>
    /// True while this bookmark is still waiting for its closing timestamp.
    /// </summary>
    /// <remarks>
    /// Derived, not stored. It used to be an independently settable flag,
    /// which meant a bookmark could claim to be complete while holding an end
    /// time of zero — and it did: the row rendered as "6:11 → 0:00 (0s)" and
    /// the app, asking the flag rather than the data, decided the next
    /// timestamp should open a new bookmark instead of closing that one.
    ///
    /// A flag that can contradict the data it describes will eventually
    /// contradict it. Computing the answer from <see cref="EndSeconds"/>
    /// leaves nothing to keep in sync: it is right after a CSV reload, after
    /// an undo, after a hand-edit of the file, and after any code path nobody
    /// remembered to update — because there is nothing to update.
    /// </remarks>
    public bool IsIncomplete => EndSeconds <= StartSeconds;

    // Computed properties
    public string StartDisplay => FormatTime(StartSeconds);
    public string EndDisplay => FormatTime(EndSeconds);
    public double DurationSeconds => Math.Max(0, EndSeconds - StartSeconds);
    public string DurationDisplay => FormatDuration(DurationSeconds);
    public string EffectiveDurationDisplay => FormatDuration(DurationSeconds / Speed);

    /// <summary>
    /// What the speed slider will do to this clip, in words — "half speed",
    /// "double speed", "normal".
    /// </summary>
    /// <remarks>
    /// This used to read "0.5x", and the row marker "[S0.5]", which say what
    /// the number is rather than what it does to the clip. The quarter points
    /// the slider snaps to have ordinary names, so they get them; anything else
    /// falls back to the multiplier with the direction spelled out, because
    /// "1.25x" alone leaves the reader to work out which way it goes.
    /// </remarks>
    public string SpeedDisplay => DescribeSpeed(Speed);

    /// <summary>
    /// The same thing in as few characters as it can be said in — "normal",
    /// "0.75x", "1.5x" — for the reading beside the row's slider.
    /// </summary>
    /// <remarks>
    /// Not <see cref="SpeedDisplay"/>, which spells the direction out for
    /// places with room for a sentence. Beside the slider there is no such
    /// room, and none is needed: the slider's own position already says which
    /// way the number goes, so the number alone is enough.
    /// </remarks>
    public string SpeedShortDisplay =>
        Is(Speed, 1.0) ? "normal" : $"{Speed:0.##}x";

    /// <summary>Whether the clip will be inverted, in the same voice.</summary>
    public string FlipDisplay => IsFlipped ? "flipped" : string.Empty;

    /// <summary>Which way the clip will be turned, or nothing at all.</summary>
    public string RotationDisplay => DescribeRotation(Rotation);

    /// <summary>
    /// The row's marker column: everything that will be done to the clip
    /// except the speed, which has a slider and a reading of its own two
    /// columns further along and would otherwise be stated twice.
    /// </summary>
    public string RowMarkers
    {
        get
        {
            var parts = new List<string>(5);
            parts.AddRange(OrientationWords());
            if (HasCrop) parts.Add("cropped");
            if (IsMuted) parts.Add("muted");
            if (HasFade) parts.Add(FadeDisplay);
            return string.Join(" · ", parts);
        }
    }

    /// <summary>
    /// How this clip has been turned about, in as few words as it takes.
    /// Empty when it is written as it was recorded.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Flip is a vertical one — <c>vflip</c>, top swapped for bottom — and a
    /// half turn is <c>transpose=1,transpose=1</c>. Composing those two gives
    /// <c>hflip</c> exactly: the clip comes back the right way up, but mirrored
    /// left for right. Reporting that as "flipped · turned 180°" describes the
    /// two button presses rather than the one thing they did, and reads as two
    /// transforms fighting each other when it is really a mirror.
    /// </para>
    /// <para>
    /// The pair is not redundant and must not be collapsed away: a horizontal
    /// mirror has no setting of its own here, so those two together are the
    /// only way to ask for one. Flip against each of the four rotations gives
    /// eight arrangements and no two of them look alike, so nothing in this
    /// set ever cancels out — it only ever adds up to something with a shorter
    /// name.
    /// </para>
    /// </remarks>
    private IEnumerable<string> OrientationWords()
    {
        if (IsFlipped && Rotation == Rotation.UpsideDown)
        {
            yield return "mirrored";
            yield break;
        }

        if (IsFlipped) yield return "flipped";
        if (Rotation != Rotation.None) yield return DescribeRotation(Rotation);
    }

    /// <summary>
    /// Everything being done to this clip, as the smallest row of marks that
    /// can say it. Empty when the clip is written as it was recorded.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For the views where a cut is a picture and little else. The words in
    /// <see cref="Prefix"/> need a line of their own; these fit in a corner,
    /// which is the difference between a thumbnail that reports what will
    /// happen to it and one that has no room to.
    /// </para>
    /// <para>
    /// The marks are the toolbar's own — ↕ is the Flip button, ⟳ the Rotate
    /// button, 🔇 Mute, ◐ Fade, ⬚ Crop — so the row is read with something
    /// already learned rather than a key invented for it. The two that have no
    /// button to borrow from say themselves instead: a half turn is "180°",
    /// and a speed is its own multiplier, because no arrow means "half speed"
    /// to anyone.
    /// </para>
    /// <para>
    /// Whatever is lost in compressing words to marks is in the tooltip, which
    /// carries <see cref="Prefix"/> in full.
    /// </para>
    /// </remarks>
    public string EffectGlyphs
    {
        get
        {
            var parts = new List<string>(6);

            // Same pairing <see cref="OrientationWords"/> makes: a vertical
            // flip and a half turn are a horizontal mirror, and ↔ says that
            // where a flip mark beside a turn mark would describe the two
            // button presses instead.
            if (IsFlipped && Rotation == Rotation.UpsideDown) parts.Add("↔");
            else if (IsFlipped) parts.Add("↕");

            // The turn itself is not here: it is drawn, not typed — see
            // ShowsRotationMark.
            if (HasCrop) parts.Add("⬚");
            if (IsMuted) parts.Add("🔇");
            if (HasFade) parts.Add("◐");
            if (!Is(Speed, 1.0)) parts.Add($"{Speed:0.##}x");

            return string.Join(" ", parts);
        }
    }

    /// <summary>
    /// The same marks as <see cref="EffectGlyphs"/>, one at a time, so each
    /// can be coloured on its own.
    /// </summary>
    /// <remarks>
    /// A single string can only be one colour. Mute earns a colour of its own
    /// — see <see cref="EffectMark.Alert"/> — so the row has to be a list of
    /// marks rather than a line of text.
    /// </remarks>
    public IReadOnlyList<EffectMark> EffectMarks
    {
        get
        {
            var marks = new List<EffectMark>(6);

            if (IsFlipped && Rotation == Rotation.UpsideDown) marks.Add(new("↔", false));
            else if (IsFlipped) marks.Add(new("↕", false));

            if (HasCrop) marks.Add(new("⬚", false));
            if (IsMuted) marks.Add(new("🔇", true));
            if (HasFade) marks.Add(new("◐", false));
            if (!Is(Speed, 1.0)) marks.Add(new($"{Speed:0.##}x", false));

            return marks;
        }
    }

    /// <summary>
    /// Whether the turn is drawn as an arc beside <see cref="EffectGlyphs"/>.
    /// </summary>
    /// <remarks>
    /// False for a clip that is not turned, and false for the flip-and-half-
    /// turn pair, which is a mirror and says so with ↔ rather than with a
    /// turn mark that would be only half the story.
    /// </remarks>
    public bool ShowsRotationMark =>
        Rotation != Rotation.None && !(IsFlipped && Rotation == Rotation.UpsideDown);

    /// <summary>
    /// Whether anything at all is being done to this clip — the test for
    /// whether the marks are worth making room for.
    /// </summary>
    public bool HasEffects => ShowsRotationMark || EffectGlyphs.Length > 0;

    /// <summary>Whether the clip will be silent.</summary>
    public string MuteDisplay => IsMuted ? "muted" : string.Empty;

    /// <summary>
    /// Which ends of the clip fade, and for how long. Named by end rather than
    /// by number when both match, since "fades 1s" covers the common case in
    /// fewer words than "fade in 1s · fade out 1s".
    /// </summary>
    public string FadeDisplay
    {
        get
        {
            if (!HasFade) return string.Empty;

            var inLen = FormatFadeLength(FadeInSeconds);
            var outLen = FormatFadeLength(FadeOutSeconds);

            if (FadeInSeconds > 0 && FadeOutSeconds > 0)
                return inLen == outLen ? $"fades {inLen}" : $"fade in {inLen} · fade out {outLen}";

            return FadeInSeconds > 0 ? $"fade in {inLen}" : $"fade out {outLen}";
        }
    }

    /// <summary>
    /// A fade length. Fractions of a second are the normal case here, so this
    /// is not <see cref="FormatDuration"/> — that rounds to whole seconds and
    /// would report every fade shorter than half a second as "0s".
    /// </summary>
    private static string FormatFadeLength(double seconds) => $"{seconds:0.##}s";

    public static string DescribeRotation(Rotation rotation) => rotation switch
    {
        Rotation.Clockwise => "turned right",
        Rotation.Counterclockwise => "turned left",
        Rotation.UpsideDown => "upside down",
        _ => string.Empty
    };

    /// <summary>
    /// The next rotation in the cycle, so one button can reach all four
    /// states in the order someone correcting footage would try them.
    /// </summary>
    public static Rotation NextRotation(Rotation current) => current switch
    {
        Rotation.None => Rotation.Clockwise,
        Rotation.Clockwise => Rotation.UpsideDown,
        Rotation.UpsideDown => Rotation.Counterclockwise,
        _ => Rotation.None
    };

    private static bool Is(double speed, double value) => Math.Abs(speed - value) < 0.01;

    private static string DescribeSpeed(double speed) =>
        Is(speed, 1.0)  ? "normal"
      : Is(speed, 0.25) ? "quarter speed"
      : Is(speed, 0.5)  ? "half speed"
      : Is(speed, 2.0)  ? "double speed"
      : speed < 1.0     ? $"{speed:0.##}× (slower)"
                        : $"{speed:0.##}× (faster)";

    /// <summary>
    /// True when this bookmark describes a real range. The exact complement of
    /// <see cref="IsIncomplete"/> — the two cannot disagree.
    /// </summary>
    public bool IsValid => EndSeconds > StartSeconds;

    /// <summary>
    /// Everything that will be done to this clip beyond cutting it, as one
    /// phrase. Empty when it will be cut as-is, which is the usual case.
    /// </summary>
    /// <remarks>
    /// Read by the compact overlay, where there is no slider to look at and the
    /// row has to speak for itself. The main window shows the two halves in
    /// their own columns instead — see <see cref="FlipDisplay"/> and
    /// <see cref="SpeedDisplay"/> — so it does not repeat the speed twice.
    /// </remarks>
    /// <remarks>
    /// Joined rather than special-cased per combination: with flip, rotation,
    /// mute and speed there are sixteen of them, and a sentence built from a
    /// list reads the same as the hand-written pairs did without anyone having
    /// to enumerate the cases.
    /// </remarks>
    public string Prefix
    {
        get
        {
            var parts = new List<string>(6);

            parts.AddRange(OrientationWords());
            if (HasCrop) parts.Add("cropped");
            if (IsMuted) parts.Add("muted");
            if (!Is(Speed, 1.0)) parts.Add(DescribeSpeed(Speed));
            if (HasFade) parts.Add(FadeDisplay);

            return string.Join(" + ", parts);
        }
    }

    /// <summary>
    /// The row as one line. The name leads when there is one: with twenty cuts
    /// open, "Chapter 7" identifies a clip in a way two timestamps cannot.
    /// </summary>
    public string DisplayText
    {
        get
        {
            var name = HasLabel ? $" {Label}" : string.Empty;

            return IsIncomplete
                ? $"[{Index}]{name} {StartDisplay}  (incomplete)"
                : $"[{Index}]{name} {StartDisplay} - {EndDisplay}  ({DurationDisplay})";
        }
    }

    // ---- Time formatting -------------------------------------------------
    //
    // Three styles, and one rule for choosing between them, so that a time
    // written in one corner of the app reads the same as the same time written
    // in another:
    //
    //   spoken   4s · 1m 35s · 4hr 25m 30s   how long something lasts
    //   clock    45s · 2:05 · 1:22:05        where you are in the video
    //   precise  00:00:05 · 01:15:30         fixed width, for editing and logs
    //
    // The clock style has one rule about zeros: a zero may follow a figure
    // greater than zero (5:00) or sit between two of them (1:00:04), but a
    // clock reading never opens with one. So there is no 0:04 and no 0:45 —
    // below a minute there is no minutes figure to lead with, and the reading
    // is simply "4s", "45s". Nor is there 01:45; the leading figure is not
    // padded, so a minute and three quarters is "1:45".
    //
    // That is why the sub-minute fallback lives in FormatClock rather than in
    // its callers: a caller that forgot the rule would print "0:04", and every
    // caller has to remember it for the app to read consistently. Past a
    // minute the clock form is the shorter of the two and no less clear, so
    // that is where it takes over.

    /// <summary>
    /// Hours, minutes and seconds of a length in seconds, with hours allowed
    /// to run past 24 — <see cref="TimeSpan.Hours"/> rolls over into Days,
    /// which would report a 25-hour recording as one hour in.
    /// </summary>
    /// <remarks>
    /// Rounded to the nearest second, not truncated. Every reading in the
    /// program comes through here, so this is the one place the rule has to
    /// hold: 16.67s is 17s and 1.3s is 1s, wherever it is printed.
    ///
    /// Truncating made two parts of the same window disagree about one number —
    /// the panel's edit length rounded to 17s while the output warning about the
    /// same 16.67 truncated to 16s — and made a mark sitting a fraction past a
    /// second read as the second below it.
    /// </remarks>
    private static (int Hours, int Minutes, int Seconds) Split(double totalSeconds)
    {
        if (totalSeconds < 0) totalSeconds = 0;
        var whole = (long)Math.Round(totalSeconds, MidpointRounding.AwayFromZero);
        return ((int)(whole / 3600), (int)(whole / 60 % 60), (int)(whole % 60));
    }

    /// <summary>
    /// A length in words — <c>4s</c>, <c>1m 35s</c>, <c>4hr 25m 30s</c>.
    /// Empty parts are left out, so an hour and five seconds is
    /// <c>1hr 5s</c> rather than <c>1hr 0m 5s</c>.
    /// </summary>
    public static string FormatSpoken(double totalSeconds)
    {
        var (h, m, s) = Split(totalSeconds);

        var parts = new List<string>(3);
        if (h > 0) parts.Add($"{h}hr");
        if (m > 0) parts.Add($"{m}m");
        if (s > 0 || parts.Count == 0) parts.Add($"{s}s");
        return string.Join(" ", parts);
    }

    /// <summary>
    /// A position on the clock — <c>45s</c>, <c>1:45</c>, <c>5:00</c>,
    /// <c>1:22:05</c>. The leading figure is never padded and never zero:
    /// below a minute the reading falls back to the spoken style, because
    /// <c>0:45</c> would lead with a zero and <c>01:45</c> would pad the
    /// figure that leads.
    /// </summary>
    public static string FormatClock(double totalSeconds)
    {
        var (h, m, s) = Split(totalSeconds);

        if (h > 0) return $"{h}:{m:D2}:{s:D2}";
        if (m > 0) return $"{m}:{s:D2}";
        return FormatSpoken(totalSeconds);
    }

    /// <summary>
    /// Fixed width, every field padded — <c>00:00:05</c>, <c>01:15:30</c>.
    /// For places that are read a column at a time or typed back in, where a
    /// value that changes length between readings is the wrong shape.
    /// </summary>
    public static string FormatPrecise(double totalSeconds)
    {
        var (h, m, s) = Split(totalSeconds);
        return $"{h:D2}:{m:D2}:{s:D2}";
    }

    /// <summary>
    /// A timestamp: where this is in the video. The clock style, under the
    /// name the rest of the app already calls it by.
    /// </summary>
    public static string FormatTime(double totalSeconds) => FormatClock(totalSeconds);

    /// <summary>How long something runs, always in the spoken style.</summary>
    /// <remarks>
    /// The rounding this used to do itself now happens in <see cref="Split"/>,
    /// where every other reading gets it too. It was here alone, which is why a
    /// duration and a timestamp could disagree about the same number.
    /// </remarks>
    public static string FormatDuration(double totalSeconds) => FormatSpoken(totalSeconds);

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
