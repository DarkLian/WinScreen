using static WinScreen.Localization.UiText;
using WinScreen.Windows;

namespace WinScreen.Pip;

// Several parts of the window in one view, side by side (ViewAreas). The first is the crop; the rest are kept here,
// in the same pixels. Drawn by capture only, upright, watch-only: what is under the pointer is no longer one place in
// the window, so visits, drops, the hover preview, turning, zoom and panning wait until one part is left.
public sealed partial class PipWindow
{
    private List<Rectangle> _areas = [];

    internal bool HasAreas => _areas.Count > 0;

    // The crop first, then the rest.
    internal IReadOnlyList<Rectangle> Areas => _crop.IsEmpty ? [] : [_crop, .. _areas];

    internal KeptAreaOverlay? AreaEditor { get; private set; }

    // Drawn by capture only: once the view is held to Windows' own picture (a parked original's fallback) it shows the
    // first part. While capture is only starting, the parts already count, so a recording starts at their shape.
    private bool ShowsAreas => HasAreas && _thumbnail?.CanCapture == true;
    private bool _showedAreas;

    // Capture held back or come back: the shape and the parts follow.
    private void FollowAreas()
    {
        if (ShowsAreas == _showedAreas) return;
        _showedAreas = ShowsAreas;
        PushCovers();
        Attempt(() => FitToSource());
    }

    // In the source's surface pixels, as the backends take them; empty for one part.
    private Rectangle[] SurfaceAreas()
    {
        if (!ShowsAreas || _whole.IsEmpty) return [];
        return [.. Areas.Select(area => Rectangle.Intersect(area with { X = area.X + _whole.X, Y = area.Y + _whole.Y }, _whole))
            .Where(area => area.Width > 0 && area.Height > 0)];
    }

    // What the view shows, for its shape: the crop, or the parts side by side (placed at the crop's corner).
    private Rectangle FittedPart(Size sourceSize)
    {
        Rectangle cropped = CroppedPart(sourceSize);
        if (!ShowsAreas) return cropped;
        Size whole = ViewAreas.Layout([.. SurfaceAreas().Select(area => area.Size)]).Whole;
        return whole.IsEmpty ? cropped : new Rectangle(cropped.Location, whole);
    }

    // parts in the window's visible pixels, as the crop: the first becomes the crop, up to ViewAreas.Most in all.
    internal void SetAreas(IReadOnlyList<Rectangle> parts)
    {
        Rectangle[] kept = [.. parts.Where(part => part.Width > 0 && part.Height > 0).Distinct().Take(ViewAreas.Most)];
        _crop = kept.Length > 0 ? kept[0] : Rectangle.Empty;
        _areas = [.. kept.Skip(1)];
        _zoom = PipGeometry.WholeView;
        if (HasAreas)
        {
            if (_interactive) SetInteractive(false);
            EndLive(VisitEnd.Areas);
            DropHoverPreview();
        }
        // Only capture draws them.
        _thumbnail?.Configure(BackendPreferences());
        FollowTurn();
        Attempt(() => FitToSource());
        Diagnostics.Log.Event("view.areas", ("count", kept.Length));
    }

    // The whole window, upright and unzoomed, to mark the parts on; Esc leaves the view as it was.
    internal void ChooseAreas()
    {
        if (_thumbnail is null || Picking) return;
        EndLive(VisitEnd.Areas);
        CancelPress();
        Rectangle[] before = [.. Areas];
        (Rectangle crop, List<Rectangle> areas, RectangleF zoom) kept = (_crop, _areas, _zoom);
        _crop = Rectangle.Empty;
        _areas = [];
        _zoom = PipGeometry.WholeView;
        FollowTurn();
        Attempt(() => FitToSource());
        if (_thumbnail is null || _lastShown.IsEmpty) return;
        Rectangle area = PictureArea;
        var mapping = new PipMapping(area, _lastShown, _appliedTurn);
        IEnumerable<Rectangle> marks = before.Select(part => mapping.ToView(part with { X = part.X + _whole.X, Y = part.Y + _whole.Y }))
            .Select(inView => inView with { X = inView.X - area.X, Y = inView.Y - area.Y });
        var editor = new KeptAreaOverlay(RectangleToScreen(area), marks, ViewAreas.Most, T("pip.areas.title"), T("pip.areas.instructions"),
            Color.FromArgb(79, 140, 255));
        bool done = false;
        editor.Done += marked =>
        {
            done = true;
            if (IsDisposed || _thumbnail is null) return;
            SetAreas([.. marked.Select(part => mapping.SelectionToSource(part with { X = part.X + area.X, Y = part.Y + area.Y }))
                .Select(inSource => inSource with { X = inSource.X - _whole.X, Y = inSource.Y - _whole.Y })]);
        };
        editor.FormClosed += (_, _) =>
        {
            if (AreaEditor == editor) { AreaEditor = null; _pickerWindows = []; }
            if (done || IsDisposed || _cleaned) return;
            (_crop, _areas, _zoom) = kept;
            FollowTurn();
            Attempt(() => FitToSource());
        };
        AreaEditor = editor;
        editor.ShowOnTop();
        Picked(editor);
    }

    // A picture of each part, side by side as the view shows them.
    private static Bitmap? ComposeAreas(Bitmap whole, Point origin, Rectangle[] areas, Rectangle[] covers, Settings.CoverLook coverLook)
    {
        var parts = new List<Bitmap>();
        try
        {
            foreach (Rectangle area in areas)
                if (ViewPicture.Compose(whole, origin, area, covers, ViewTurn.Upright, coverLook) is { } part) parts.Add(part);
            return parts.Count == 0 ? null : ViewAreas.Compose(parts);
        }
        finally
        {
            foreach (Bitmap part in parts) part.Dispose();
        }
    }
}
