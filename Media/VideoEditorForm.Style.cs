namespace UtilMaster3000;

// ======================================================
// VIDEO EDITOR - THE STYLE WINDOW
// The Style button opens EditorStyleWindow, where the editor's own look is set (colours, font, shape, background,
// pictures, panel layout); every change shows in the editor at once.
// ======================================================

internal sealed partial class VideoEditorForm
{
    private EditorStyleWindow? styleWindow;

    private void OpenStyle()
    {
        if (styleWindow is { IsDisposed: false })
        {
            styleWindow.Activate();
            return;
        }

        styleWindow = new EditorStyleWindow(this, settings, save, ffmpeg);
        styleWindow.Show(this);
    }
}
