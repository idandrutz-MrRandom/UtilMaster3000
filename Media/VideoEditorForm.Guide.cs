namespace UtilMaster3000;

// ======================================================
// VIDEO EDITOR - THE GUIDE
// The Guide button (and F1) opens EditorGuideWindow, a short manual in the menu's style.
// ======================================================

internal sealed partial class VideoEditorForm
{
    private EditorGuideWindow? guideWindow;

    private void OpenGuide()
    {
        if (guideWindow is { IsDisposed: false })
        {
            guideWindow.Activate();
            return;
        }

        guideWindow = new EditorGuideWindow(this);
        guideWindow.Show(this);
    }
}
