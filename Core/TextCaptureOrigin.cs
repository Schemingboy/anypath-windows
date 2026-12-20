namespace AnyPath.Core;

public sealed record TextCaptureOrigin(string Method, string Locator, string ContextQuality)
{
    public static TextCaptureOrigin FromUiAutomation(bool hasNearbyContext) =>
        new("uia-selection", "window-title", hasNearbyContext ? "nearby-context" : "selected-only");

    public static TextCaptureOrigin FromClipboard() =>
        new("clipboard-selection", "unresolved", "selected-only");
}
