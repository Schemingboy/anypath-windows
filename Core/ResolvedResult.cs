using System.IO;

namespace AnyPath.Core;

public sealed class ResolvedResult
{
    public List<string> Paths { get; init; } = [];
    public string Source { get; init; } = "file";
    public string FormattedText { get; init; } = "";
    public string DisplayLabel { get; init; } = "";
    public string Context { get; init; } = "";
    public List<string> CardPaths { get; init; } = [];
    public List<string> OriginalPaths { get; init; } = [];

    public string Summary => !string.IsNullOrWhiteSpace(DisplayLabel) ? DisplayLabel
        : Paths.Count == 1 ? PathUtil.SafeName(Paths[0]) : $"{Paths.Count} 个路径";

    public static ResolvedResult FromPaths(List<string> paths, string source, bool quoteSpaces, string? label = null) => new()
    {
        Paths = paths, Source = source,
        FormattedText = PathUtil.FormatPaths(paths, quoteSpaces),
        DisplayLabel = label ?? (paths.Count == 1 ? PathUtil.SafeName(paths[0]) : $"{paths.Count} 个文件"),
        CardPaths = paths, OriginalPaths = paths
    };

    public static ResolvedResult FromCapture(string savedPath, string source, string label, int maxLabel = 36) => new()
    {
        Paths = [savedPath], Source = source, FormattedText = savedPath,
        DisplayLabel = string.IsNullOrWhiteSpace(label)
            ? Path.GetFileName(savedPath)
            : PathUtil.Shorten(label, maxLabel),
        CardPaths = [savedPath], OriginalPaths = [savedPath]
    };
}

public sealed class CaptureResult
{
    public List<ResolvedResult> Choices { get; init; } = [];
    public string Evidence { get; init; } = "";
    public ClipboardService.ClipboardSnapshot? ClipboardBefore { get; set; }
    public IntPtr SourceHwnd { get; set; }
    public static CaptureResult Decide(List<ResolvedResult> options, string evidence, bool confirm = false)
        => options.Count == 1 && !confirm
            ? new() { Result = options[0], Evidence = evidence }
            : new() { Choices = options, Evidence = evidence };
    public ResolvedResult? Result { get; init; }
    public bool StartedPicker { get; init; }
    public string? Error { get; init; }

    public static CaptureResult Success(ResolvedResult result) => new() { Result = result };
    public static CaptureResult PickerStarted() => new() { StartedPicker = true };
    public static CaptureResult Fail(string error) => new() { Error = error };
}
