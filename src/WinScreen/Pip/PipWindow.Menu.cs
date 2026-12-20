using static WinScreen.Localization.UiText;
using System.Diagnostics.CodeAnalysis;
using WinScreen.Native;
using WinScreen.Settings;
using WinScreen.Tray;
using WinScreen.Windows;

namespace WinScreen.Pip;

public sealed partial class PipWindow
{
    [MemberNotNull(nameof(_hideItem), nameof(_awayItem), nameof(_goToItem), nameof(_muteItem), nameof(_anchorItem), nameof(_autoMoveItem), nameof(_removeCropItem), nameof(_viewOnlyItem),
        nameof(_helpItem), nameof(_originalSeparator), nameof(_useSeparator), nameof(_retryItem), nameof(_interactiveItem), nameof(_middleScrollItem),
        nameof(_enhancedHoverItem), nameof(_freezeItem), nameof(_turnItem), nameof(_uprightItem))]
    private void BuildMenu()
    {
        _hideItem = new ToolStripMenuItem(T("menu.original.keepHidden"), null,
            (_, _) => SetOriginalHidden(!_keptHidden));
        _autoMoveItem = new ToolStripMenuItem(T("pip.autoMove"), null,
            (_, _) => SetAutoMove(!_autoMoveItem!.Checked));
        _interactiveItem = new ToolStripMenuItem(T("menu.view.interactive"), null,
            (_, _) => SetInteractive(!_interactive));
        _interactiveItem.OneOf();
        _middleScrollItem = new ToolStripMenuItem(T("menu.view.middleScroll"), null,
            (_, _) => SetMiddleClickScroll(!_middleScrollItem!.Checked));
        _enhancedHoverItem = new ToolStripMenuItem(T("menu.view.hover"), null,
            (_, _) => ChooseHover(!_enhancedHoverItem!.Checked))
            { Checked = PipEnhancedHover.StartsOn(_source) };
        _viewOnlyItem = new ToolStripMenuItem(T("menu.view.watch"), MenuParts.Icon(MenuParts.Monitor), (_, _) => SetInteractive(false)) { Name = "viewOnly" }.OneOf();
        _interactiveItem.Image = MenuParts.Icon(MenuParts.Pointer);
        // Kept here and put back each time Options is filled.
        StayingOpen.Keep(_autoMoveItem);
        _helpItem = new ToolStripMenuItem(T("menu.help"));
        _helpItem.DropDownItems.Add(new ToolStripSeparator());
        _helpItem.DropDownItems.Add(T("pip.diagnostics.title"), MenuParts.Icon(MenuParts.Diagnostic), (_, _) => ShowDiagnostics());
        var options = new ToolStripMenuItem(T("menu.picture.options")).WithIcon(MenuParts.Sliders);
        options.DropDownItems.AddRange(Kept); // Windows only draws the arrow with something inside.
        options.DropDownOpening += (_, _) => FillOptions(options);
        var presets = new ToolStripMenuItem(T("pip.presets")).WithIcon(MenuParts.Star);
        presets.DropDownItems.Add(new ToolStripSeparator());
        presets.DropDownOpening += (_, _) => FillPresets(presets);
        _menu.Items.Add(new ToolStripMenuItem { Name = "inputStatus", Enabled = false });
        _menu.Items.Add(new ToolStripSeparator());
        // On top while it applies: the view fell back to the compositor's picture.
        _retryItem = new ToolStripMenuItem(T("pip.backend.retry"), MenuParts.Icon(MenuParts.Sync), (_, _) => RetryCapture());
        _menu.Items.Add(_retryItem);

        _menu.Items.Add(_useSeparator = new ToolStripSeparator());
        _menu.Items.Add(_viewOnlyItem);
        _menu.Items.Add(_interactiveItem);

        _menu.Items.Add(_originalSeparator = new ToolStripSeparator());
        _awayItem = new ToolStripMenuItem(T("menu.original.awayHidden"), MenuParts.Icon(MenuParts.View)) { Enabled = false };
        _menu.Items.Add(_awayItem);
        // Kept hidden, it is used and hidden again once left; otherwise it is shown for good.
        _goToItem = _menu.Items.Add(T("menu.original.goTo"), MenuParts.Icon(MenuParts.NewWindow), (_, _) =>
        {
            if (_keptHidden) UseOriginal();
            else GoToSource();
        });
        _muteItem = new ToolStripMenuItem(T("menu.original.mute"), MenuParts.Icon(MenuParts.Volume), (_, _) => ChooseMute(!_muteItem!.Checked));
        _menu.Items.Add(_muteItem);
        _anchorItem = new ToolStripMenuItem(T("anchor.toggle"), MenuParts.Icon(MenuParts.Pinned),
            (_, _) => SourceCommand?.Invoke(AppCommand.ToggleAnchor));
        _menu.Items.Add(_anchorItem);

        // The one-click actions stay on the menu itself; the rest of the picture and recording go one level down.
        _menu.Items.Add(_quickSeparator = new ToolStripSeparator());
        _removeCropItem = new ToolStripMenuItem(T("pip.zoom.reset"), MenuParts.Icon(MenuParts.Crop),
            (_, _) => { ResetZoom(); SetCrop(Rectangle.Empty); });
        _freezeItem = new ToolStripMenuItem(T("pip.freeze"), MenuParts.Icon(MenuParts.Pause), (_, _) => SetFrozen(!Frozen));
        _copyPictureItem = new ToolStripMenuItem(T("pip.picture.copy"), MenuParts.Icon(MenuParts.Copy), (_, _) => CopyPicture());
        _freezeCopyItem = new ToolStripMenuItem(T("pip.picture.freezeCopy"), MenuParts.Icon(MenuParts.Picture), (_, _) => FreezeCopy());
        _menu.Items.AddRange([_copyPictureItem, _freezeItem]);

        _menu.Items.Add(new ToolStripSeparator());
        var picture = new ToolStripMenuItem(T("menu.group.picture")).WithIcon(MenuParts.Palette);
        _turnItem = new ToolStripMenuItem(T("pip.turn")).WithIcon(MenuParts.Rotate);
        foreach ((string text, AppCommand command, Func<ViewTurn, ViewTurn> next) in new (string, AppCommand, Func<ViewTurn, ViewTurn>)[]
        {
            (T("pip.turn.right"), AppCommand.ViewRotateRight, turn => turn.RotatedRight),
            (T("pip.turn.left"), AppCommand.ViewRotateLeft, turn => turn.RotatedLeft),
            (T("pip.turn.across"), AppCommand.ViewMirrorAcross, turn => turn.FlippedAcross),
            (T("pip.turn.down"), AppCommand.ViewMirrorDown, turn => turn.FlippedDown),
        })
            _turnItem.DropDownItems.Add(_keyed[command] = StayingOpen.Keep(new ToolStripMenuItem(text, null, (_, _) => SetTurn(next(_turn)))));
        _uprightItem = StayingOpen.Keep(new ToolStripMenuItem(T("pip.turn.upright"), null, (_, _) => SetTurn(ViewTurn.Upright)));
        _turnItem.DropDownItems.Add(_uprightItem);
        _turnItem.DropDownOpening += (_, _) => RefreshTurnItems();
        _areasItem = new ToolStripMenuItem(T("pip.areas"), MenuParts.Icon(MenuParts.Tiles), (_, _) => ChooseAreas());
        _areasNote = new NoteRow(T("pip.areas.watchOnly"));
        _pictureNote = new NoteRow(T("pip.record.noCapture"));
        picture.DropDownItems.AddRange([_turnItem, BuildLookItem(), BuildAlertItem(), _areasItem, _areasNote, _pictureNote, _removeCropItem, _freezeCopyItem]);
        _menu.Items.Add(picture);

        var recordAndCover = new ToolStripMenuItem(T("menu.group.recordAndCover").Replace("&", "&&")).WithIcon(MenuParts.Record);
        _copyTextItem = new ToolStripMenuItem(T("pip.picture.copyText"), MenuParts.Icon(MenuParts.Text), (_, _) => CopyText());
        _coverItem = new ToolStripMenuItem(T("pip.picture.cover"), MenuParts.Icon(MenuParts.Hide), (_, _) => EditCovers());
        _uncoverItem = new ToolStripMenuItem(T("pip.picture.uncover"), MenuParts.Icon(MenuParts.View), (_, _) => RemoveAllCovers());
        // The window's own cover, as in its window menu: the view shows it, so it can be taken away here too.
        _coverWindowItem = new ToolStripMenuItem(CommandCatalog.Name(AppCommand.CoverWindow), MenuParts.Icon(MenuParts.Hide),
            (_, _) => { if (_origin.IsWindow) CoverWindow?.Invoke(_source); });
        _recordItem = new ToolStripMenuItem(T("pip.picture.record"), MenuParts.Icon(MenuParts.Record), (_, _) => ToggleRecording());
        _recordNote = new NoteRow(T("pip.record.noCapture"));
        _coverNote = new NoteRow(T("pip.picture.noCapture"));
        recordAndCover.DropDownItems.AddRange([_copyTextItem, _recordItem, _recordNote, BuildReplayItem(), _coverItem, _coverNote, _coverWindowItem, _uncoverItem]);
        _menu.Items.Add(recordAndCover);

        var size = new ToolStripMenuItem(T("pip.size")).WithIcon(ColorIcons.WindowSize);
        size.DropDownItems.Add(T("pip.size.small"), null, (_, _) => ResizeTo(Dpi.Scale(SmallLongSide, DeviceDpi)));
        size.DropDownItems.Add(T("pip.size.medium"), null, (_, _) => ResizeTo(Dpi.Scale(MediumLongSide, DeviceDpi)));
        size.DropDownItems.Add(T("pip.size.large"), null, (_, _) => ResizeTo(Dpi.Scale(LargeLongSide, DeviceDpi)));
        _fitItem = (ToolStripMenuItem)size.DropDownItems.Add(T("pip.size.fitSource"), null, (_, _) => FitToSourceSize());
        _menu.Items.Add(size);
        _menu.Items.Add(options);
        _menu.Items.Add(presets);

        _menu.Items.Add(new ToolStripSeparator());
        var minimize = (ToolStripMenuItem)_menu.Items.Add(T("pip.minimize"), MenuParts.Icon(MenuParts.Minimize), (_, _) => SuspendView());
        _menu.Items.Add(T("pip.close"), MenuParts.Icon(MenuParts.Close), (_, _) => Close());
        _keyed[AppCommand.ViewKeepHidden] = _hideItem;
        _keyed[AppCommand.ViewInteractive] = _interactiveItem;
        _keyed[AppCommand.ViewGoToOriginal] = (ToolStripMenuItem)_goToItem;
        _keyed[AppCommand.ViewMute] = _muteItem;
        _keyed[AppCommand.ViewFreeze] = _freezeItem;
        _keyed[AppCommand.ViewUpright] = _uprightItem;
        _keyed[AppCommand.ViewResetZoom] = _removeCropItem;
        _keyed[AppCommand.ViewMinimize] = minimize;
        _keyed[AppCommand.ViewCopyPicture] = _copyPictureItem;
        _keyed[AppCommand.ViewFreezeCopy] = _freezeCopyItem;
        _keyed[AppCommand.ViewCopyText] = _copyTextItem;
        _keyed[AppCommand.ViewCover] = _coverItem;
        _keyed[AppCommand.ViewRecord] = _recordItem;
        _keyed[AppCommand.ViewSaveReplay] = _saveReplayItem;
        _menu.Opening += (_, _) =>
        {
            PauseInput(true, keepTitleBar: true);
            _titleBar?.HoldVisible();
            RefreshMenuItems();
            // A menu only closes on an outside click while its program has the focus.
            _foregroundBeforeMenu = User32.GetForegroundWindow();
            User32.SetForegroundWindow(Handle);
        };
        MenuRenderer.Apply(_menu);
        foreach (ToolStripItem item in new ToolStripItem[] { _hideItem, _muteItem, _interactiveItem, _viewOnlyItem, _middleScrollItem, _enhancedHoverItem, _freezeItem })
            StayingOpen.Keep(item);
        StayingOpen.Follow(_menu, RefreshMenuItems);
        _menu.Closed += (_, _) => { ReturnFocusAfterMenu(); PauseInput(TopLayer.InputBlocked); };
        ContextMenuStrip = _menu;
    }

    internal void ChooseHover(bool on)
    {
        if (!on || !PipEnhancedHover.AsksFirst(_source))
        {
            RememberHover(on);
            return;
        }
        // Otherwise a click on this item leaves the menu open, over the question.
        _menu.Close();
        BeginInvokeIfAlive(() =>
        {
            bool yes = ThemedMessage.Show(this, T("pip.enhancedHover.question"), T("menu.view.hover"), okCancel: true) == DialogResult.OK;
            if (yes && !_cleaned && _origin.IsAvailable) RememberHover(true);
        });
    }

    private void RememberHover(bool on)
    {
        Diagnostics.Log.Event("hover.chosen", ("on", on), ("program", Diagnostics.LogValue.ProgramOf(_source)));
        if (_program.Length > 0) HoverChosen?.Invoke(_program, on);
        if (_enhancedHoverItem.Checked != on) SetEnhancedHover(on);
    }

    private Bitmap? _titleIcon;

    // The shown window's app, or a display for a display or an area.
    private void ShowTitleIcon(ToolStripItem title)
    {
        Bitmap? icon = _origin.IsWindow && User32.IsWindow(_source) ? WindowIcons.Of(_source, MenuParts.Scale(16)) : null;
        title.Image = icon ?? MenuParts.Icon(_origin.IsWindow ? MenuParts.Page : MenuParts.Monitor);
        _titleIcon?.Dispose();
        _titleIcon = icon;
    }

    // The menu shows the modes; _interactive and _keptHidden hold them (InvariantTests: read nowhere else).
    private void DrawModeItems()
    {
        _interactiveItem.Checked = _interactive;
        _viewOnlyItem.Checked = !_interactive;
        _hideItem.Checked = _keptHidden;
        _hideItem.Enabled = !_interactive;
    }

    private void RefreshMenuItems()
    {
        ToolStripItem title = _menu.Items["inputStatus"]!;
        title.Text = MenuTitle;
        ShowTitleIcon(title);
        FillHelp();
        _retryItem.Available = CanRetryCapture;
        bool canInteract = CanInteract;
        _viewOnlyItem.Available = _interactiveItem.Available = canInteract;
        _useSeparator.Available = _retryItem.Available && canInteract;
        DrawModeItems();
        // Available is what is asked for; Visible would also say whether the menu is open, and it isn't yet.
        bool showInteractionOptions = canInteract && _interactive;
        _enhancedHoverItem.Available = showInteractionOptions && !ShowsOriginalOnly && PipEnhancedHover.CanOffer(_source);
        // With Enhanced hover on, a browser's own middle-click scrolling works and is the better one.
        _middleScrollItem.Available = showInteractionOptions && !(_enhancedHoverItem.Checked && AppScrollsWithHover);
        _hideItem.Available = _goToItem.Available = _origin.IsWindow;
        _originalSeparator.Available = _origin.IsWindow && (_retryItem.Available || canInteract);
        _awayItem.Available = _origin.IsWindow && _awayFrom != Guid.Empty;
        _quickSeparator.Available = _retryItem.Available || canInteract || _origin.IsWindow;
        bool? muted = _origin.IsWindow ? SoundState?.Invoke() : null;
        _muteItem.Available = muted is not null;
        _muteItem.Checked = muted == true;
        _anchorItem.Available = _origin.IsWindow && SourceCommand is not null;
        _anchorItem.Enabled = _origin.IsAvailable;
        _anchorItem.Checked = _anchorItem.Available && SourceCommandOn?.Invoke(AppCommand.ToggleAnchor) == true;
        if (_recording is { } recording && muted is not null) recording.Muted = muted == true;
        if (_replayPart is { } part && muted is not null) part.Muted = muted == true;
        if (muted is not null)
            _muteItem.Text = PipEnhancedHover.Describe(_source).App is PipHoverApp.Browser or PipHoverApp.Firefox
                ? T("menu.original.muteBrowser") : T("menu.original.mute");
        // The view closes soon after its window does; until then nothing offers to act on a window that is gone.
        bool there = _origin.IsAvailable;
        _goToItem.Enabled = _interactiveItem.Enabled = there;
        if (!there) _hideItem.Enabled = false;
        _removeCropItem.Enabled = !_crop.IsEmpty || _zoom != PipGeometry.WholeView;
        // The compositor's picture can't be held, only a captured one.
        _freezeItem.Checked = Frozen;
        _freezeItem.Enabled = Frozen || _thumbnail?.CanFreeze == true;
        bool picture = _thumbnail is not null;
        _copyPictureItem.Enabled = _freezeCopyItem.Enabled = _copyTextItem.Enabled = picture;
        string? coverRefused = picture ? CoverRefusedBecause() : null;
        _coverItem.Enabled = picture && coverRefused is null && !HasAreas;
        _coverNote.Text = coverRefused ?? "";
        _coverNote.Available = coverRefused is not null;
        bool windowCovered = _origin.IsWindow && WindowCovered?.Invoke(_source) == true;
        _uncoverItem.Available = _covers.Count > 0 || windowCovered && UncoverWindow is not null;
        _coverWindowItem.Available = _origin.IsWindow && CoverWindow is not null;
        _coverWindowItem.Checked = _origin.IsWindow && WindowCoveredWhole?.Invoke(_source) == true;
        // Taken off always; put on only where the window menu's Blur window would.
        _coverWindowItem.Enabled = windowCovered || _origin.IsAvailable && Glass.ContentOverlay.GraphicsCardPresent;
        // A minimized view has no picture to measure.
        _fitItem.Enabled = picture;
        // Greyed with the reason beneath it, never in a tooltip.
        string? refused = _recording is null && picture ? RecordingRefusedBecause() : null;
        _recordItem.Text = _recording is null ? T("pip.picture.record") : T("pip.picture.stopRecording");
        _recordItem.Enabled = picture && refused is null;
        _recordNote.Text = refused ?? "";
        _recordNote.Available = refused is not null;
        _replayItem.Enabled = picture && refused is null || _replayOn;
        // The length can change in Settings.
        _replayItem.Text = ReplayText(T("pip.replay"));
        // Only a captured picture can be turned.
        _turnItem.Enabled = CanTurnNow || !_turn.IsUpright;
        // Capture draws the parts side by side, as it turns the picture.
        _areasItem.Enabled = CanTurn && !Picking;
        _areasNote.Available = HasAreas;
        _coverItem.Enabled &= !HasAreas;
        _lookItem.Enabled = CanTurn || !_look.IsPlain;
        // Turning, looks and areas need capture: greyed for want of it, they say why, as Record does.
        string? noCapture = CanTurn ? null : PictureRefusedBecause();
        _pictureNote.Text = noCapture ?? "";
        _pictureNote.Available = noCapture is not null;
        RefreshTurnItems();
        foreach ((AppCommand command, ToolStripMenuItem item) in _keyed) MenuParts.ShowKeys(item, Hotkey?.Invoke(command));
        // Kept hidden, Go to it does what Use it, then hide again's key does: that key is shown.
        if (_keptHidden) MenuParts.ShowKeys((ToolStripMenuItem)_goToItem, Hotkey?.Invoke(AppCommand.ViewUseOriginal));
    }

    private readonly Dictionary<AppCommand, ToolStripMenuItem> _keyed = [];
    private ToolStripMenuItem _copyPictureItem = null!, _freezeCopyItem = null!, _copyTextItem = null!, _coverItem = null!, _uncoverItem = null!,
        _recordItem = null!, _coverWindowItem = null!, _fitItem = null!;

    // The view's covers and its window's.
    internal void RemoveAllCovers()
    {
        SetCovers([]);
        if (_origin.IsWindow && WindowCovered?.Invoke(_source) == true) UncoverWindow?.Invoke(_source);
    }
    private NoteRow _recordNote = null!, _coverNote = null!, _areasNote = null!, _pictureNote = null!;

    // What the Picture submenu says beneath its greyed items, as it would show now.
    internal string? PictureNote
    {
        get
        {
            RefreshMenuItems();
            return _pictureNote.Available ? _pictureNote.Text : null;
        }
    }
    private ToolStripSeparator _quickSeparator = null!;
    private ToolStripMenuItem _areasItem = null!;

    // The keys set for the view commands, shown beside the items they do.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<AppCommand, string?>? Hotkey { get; set; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<AppCommand>? SourceCommand { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<AppCommand, bool>? SourceCommandOn { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<AppCommand, bool>? SourceCommandCanRun { get; set; }

    // A view command from a key does what its menu item does, and only when the menu would offer it.
    internal void Run(AppCommand command)
    {
        bool there = _origin.IsWindow && _origin.IsAvailable;
        // Minimized, the view has no picture to hide its original behind: the key brings it back first.
        if (command is AppCommand.ViewKeepHidden or AppCommand.ViewInteractive && _suspended && there)
        {
            ResumeView();
            if (_suspended) return;
        }
        // A minimized view shows no picture to copy, read or cover: the key brings it back first, as its menu would.
        if (command is AppCommand.ViewCopyPicture or AppCommand.ViewFreezeCopy or AppCommand.ViewCopyText or AppCommand.ViewCover or AppCommand.ViewRecord && _suspended)
        {
            ResumeView();
            if (_suspended) return;
        }
        switch (command)
        {
            case AppCommand.ViewCopyPicture when _thumbnail is not null: CopyPicture(); break;
            case AppCommand.ViewFreezeCopy when _thumbnail is not null: FreezeCopy(); break;
            case AppCommand.ViewCopyText when _thumbnail is not null: CopyText(); break;
            case AppCommand.ViewCover when _thumbnail is not null && !HasAreas && CoverRefusedBecause() is null: EditCovers(); break;
            case AppCommand.ViewRecord when _thumbnail is not null: ToggleRecording(); break;
            case AppCommand.ViewSaveReplay when _replayOn: SaveReplay(); break;
            case AppCommand.ViewKeepHidden when there && !_interactive: SetOriginalHidden(!_keptHidden); break;
            case AppCommand.ViewInteractive when there && CanInteract: SetInteractive(!_interactive); break;
            case AppCommand.ViewUseOriginal when there && _keptHidden: UseOriginal(); break;
            case AppCommand.ViewGoToOriginal when there: GoToSource(); break;
            case AppCommand.ViewMute when _origin.IsWindow && SoundState?.Invoke() is bool muted: ChooseMute(!muted); break;
            case AppCommand.ViewFreeze when Frozen || _thumbnail?.CanFreeze == true: SetFrozen(!Frozen); break;
            case AppCommand.ViewRotateRight when CanTurnNow: SetTurn(_turn.RotatedRight); break;
            case AppCommand.ViewRotateLeft when CanTurnNow: SetTurn(_turn.RotatedLeft); break;
            case AppCommand.ViewMirrorAcross when CanTurnNow: SetTurn(_turn.FlippedAcross); break;
            case AppCommand.ViewMirrorDown when CanTurnNow: SetTurn(_turn.FlippedDown); break;
            case AppCommand.ViewUpright when !_turn.IsUpright: SetTurn(ViewTurn.Upright); break;
            case AppCommand.ViewResetZoom when !_crop.IsEmpty || _zoom != PipGeometry.WholeView: ResetZoom(); SetCrop(Rectangle.Empty); break;
            case AppCommand.ViewMinimize when _suspended: ResumeView(); break;
            case AppCommand.ViewMinimize: SuspendView(); break;
        }
    }

    internal bool IsOn(AppCommand command) => command switch
    {
        AppCommand.ViewKeepHidden => _keptHidden,
        AppCommand.ViewInteractive => _interactive,
        AppCommand.ViewMute => _origin.IsWindow && SoundState?.Invoke() == true,
        AppCommand.ViewFreeze => Frozen,
        AppCommand.ViewMinimize => _suspended,
        AppCommand.ViewCover => _covers.Count > 0,
        AppCommand.ViewRecord => _recording is not null,
        _ => false,
    };

    private void RefreshTurnItems()
    {
        foreach (ToolStripItem item in _turnItem.DropDownItems)
            item.Enabled = item == _uprightItem ? !_turn.IsUpright : CanTurnNow;
    }

    private void ChooseMute(bool on)
    {
        if (SetSound?.Invoke(on) == false) Problem?.Invoke(T("errors.sound.failed"));
        _muteItem.Checked = SoundState?.Invoke() == true;
        if (_recording is { } recording) recording.Muted = _muteItem.Checked;
        if (_replayPart is { } part) part.Muted = _muteItem.Checked;
    }

    private void FillHelp()
    {
        foreach (NoteRow old in _helpItem.DropDownItems.OfType<NoteRow>().ToArray())
        {
            _helpItem.DropDownItems.Remove(old);
            old.Dispose();
        }
        int at = 0;
        foreach (NoteRow line in MenuParts.Notes(_interactive ? T("pip.controls.directHelp") : T("pip.controls.help")))
            _helpItem.DropDownItems.Insert(at++, line);
    }

    private void FillOptions(ToolStripMenuItem options)
    {
        // Clear doesn't dispose: the old rows go, all but the view's own items, which go back in each time.
        ToolStripItem[] kept = Kept;
        foreach (ToolStripItem old in options.DropDownItems.Cast<ToolStripItem>().ToArray())
            if (!kept.Contains(old)) old.Dispose();
        options.DropDownItems.Clear();
        options.DropDownItems.AddRange(kept[..4]);
        _keptSeparator.Available = _hideItem.Available || _enhancedHoverItem.Available || _middleScrollItem.Available;
        options.DropDownItems.Add(_autoMoveItem);
        options.DropDownItems.Add(Toggle(T("pip.lockPosition"), () => _overrides.PositionLocked,
            () => Overrides = _overrides with { PositionLocked = !_overrides.PositionLocked }));
        options.DropDownItems.Add(Toggle(T("pip.keepAspectRatio"), () => _overrides.KeepAspectRatio,
            () => Overrides = _overrides with { KeepAspectRatio = !_overrides.KeepAspectRatio }));
        options.DropDownItems.Add(Toggle(T("pip.titleBarAlways"), () => TitleBarAlways,
            () => Overrides = _overrides with { TitleBarAlways = !TitleBarAlways }));
        options.DropDownItems.Add(new ToolStripMenuItem(T("pip.clickThrough"), null,
            (_, _) => Overrides = _overrides with { ClickThrough = true }));
        options.DropDownItems.Add(Toggle(T("pip.hideFromSharing"), () => HiddenFromSharing, () => SetHiddenFromSharing(!HiddenFromSharing)));
        if (!HiddenFromSharing && HiddenFromSharingBecause is { } why) options.DropDownItems.Add(new NoteRow(why));
        options.DropDownItems.Add(new ToolStripSeparator());
        options.DropDownItems.Add(new NoteRow(
            _overrides.FrameRate is null && _overrides.Scaling is null && _overrides.OpacityPercent is null
                ? T("pip.defaults.inherited") : T("pip.defaults.overridden")));
        bool capture = BackendKind != PipBackendKind.DwmThumbnail;
        ToolStripMenuItem rate = Choices(T("pip.frameRate"), _overrides.FrameRate,
            [(T("pip.useSettings"), null), (T("pip.frameRate.matchMonitor"), 0), ("15 FPS", 15), ("30 FPS", 30), ("60 FPS", 60), ("120 FPS", 120)],
            value => Overrides = _overrides with { FrameRate = value });
        ToolStripMenuItem scaling = Choices(T("pip.scaling"), _overrides.Scaling,
            [(T("pip.useSettings"), null), (T("pip.scaling.auto"), PipScaling.Auto), (T("pip.scaling.crisp"), PipScaling.Crisp),
                (T("pip.scaling.smooth"), PipScaling.Smooth)],
            value => Overrides = _overrides with { Scaling = value });
        rate.Enabled = scaling.Enabled = capture;
        options.DropDownItems.Add(rate);
        options.DropDownItems.Add(scaling);
        options.DropDownItems.Add(OpacityChoice());
        options.DropDownItems.AddRange(kept[^2..]);
    }

    private readonly ToolStripSeparator _keptSeparator = new(), _helpSeparator = new();

    // In Options and made once, as the menu's refresh and shortcuts reach them: the view's own items, then Help last.
    private ToolStripItem[] Kept => [_hideItem, _enhancedHoverItem, _middleScrollItem, _keptSeparator, _autoMoveItem, _helpSeparator, _helpItem];

    // This view's own opacity; Use settings follows Settings → Picture-in-Picture again.
    internal ToolStripMenuItem OpacityChoice()
    {
        var menu = new ToolStripMenuItem(T("pip.opacity"));
        var useSettings = StayingOpen.Keep(new ToolStripMenuItem(T("pip.useSettings")) { Checked = _overrides.OpacityPercent is null });
        var row = new OpacityRow(T("pip.opacity"), percent =>
        {
            Overrides = _overrides with { OpacityPercent = percent };
            useSettings.Checked = false;
        }) { Value = _preferences.OpacityPercent };
        useSettings.Click += (_, _) =>
        {
            Overrides = _overrides with { OpacityPercent = null };
            useSettings.Checked = true;
            row.Value = _preferences.OpacityPercent;
        };
        menu.DropDownItems.Add(row);
        menu.DropDownItems.Add(useSettings);
        return menu;
    }

    private void FillPresets(ToolStripMenuItem presets)
    {
        foreach (ToolStripItem old in presets.DropDownItems.Cast<ToolStripItem>().ToArray()) old.Dispose();
        presets.DropDownItems.Clear();
        IReadOnlyList<PipPreset> saved = Presets?.Invoke() ?? [];
        foreach (PipPreset preset in saved)
        {
            var entry = new ToolStripMenuItem(preset.Name.Replace("&", "&&"));
            entry.DropDownItems.Add(new NoteRow(PresetChanges(preset)));
            entry.DropDownItems.Add(new ToolStripSeparator());
            entry.DropDownItems.Add(T("common.apply"), null, (_, _) => ApplyPreset(preset));
            presets.DropDownItems.Add(entry);
        }
        if (saved.Count > 0)
            presets.DropDownItems.Add(new ToolStripSeparator());
        presets.DropDownItems.Add(T("pip.presets.save"), null, (_, _) => SavePreset());
        // A display or region: what it shows, and the view as it is, to open again from Saved sources.
        if (_origin is ScreenPipSource)
            presets.DropDownItems.Add(T("pip.bookmarks.save"), null, (_, _) => SaveSourceBookmark());
        if (saved.Count > 0)
        {
            var remove = new ToolStripMenuItem(T("pip.presets.remove"));
            foreach (PipPreset preset in saved)
                remove.DropDownItems.Add(preset.Name.Replace("&", "&&"), null, (_, _) => PresetRemoved?.Invoke(preset.Name));
            presets.DropDownItems.Add(remove);
        }
    }

    private void SaveSourceBookmark()
    {
        if (_origin is not ScreenPipSource) return;
        if (ViewNameDialog.Ask(this, T("pip.bookmarks.save"), T("pip.bookmarks.includeLayout")) is not { } named) return;
        Attempt(() =>
        {
            if (SourceBookmark(named.Name, named.Option) is { } bookmark) SourceBookmarkSaved?.Invoke(bookmark);
        });
    }

    // With the view, everything about it comes back: crop, options, turn, and its exact place and size in pixels.
    internal PipSourceBookmark? SourceBookmark(string name, bool withView)
    {
        if (_origin is not ScreenPipSource source) return null;
        source.Require();
        Rectangle display = source.Screen.Bounds;
        PipPreset? view = null;
        if (withView)
        {
            view = CurrentPreset(name);
            view.ViewX = Bounds.X;
            view.ViewY = Bounds.Y;
            view.ViewWidth = Bounds.Width;
            view.ViewHeight = Bounds.Height;
        }
        return new PipSourceBookmark
        {
            Name = name, Device = source.Device,
            DisplayX = display.X, DisplayY = display.Y, DisplayWidth = display.Width, DisplayHeight = display.Height,
            Region = source.Region is { } region ? PipCropShares.Of(region, display.Size) : null,
            View = view,
        };
    }

    private string PresetChanges(PipPreset preset)
    {
        PipPreset current = CurrentPreset(preset.Name);
        var changes = new List<string>();
        if (preset.CropFor(WholeSize()) != Crop || _zoom != PipGeometry.WholeView) changes.Add(T("window.crop"));
        if (preset.LongSide > 0 && preset.LongSide != current.LongSide) changes.Add(T("pip.size") + $": {preset.LongSide} px");
        if (preset.Device is not null && (preset.Device != current.Device || preset.Left != current.Left || preset.Top != current.Top))
            changes.Add(T("pip.presets.position"));
        if (preset.FrameRate != current.FrameRate) changes.Add(T("pip.frameRate") + ": " + (preset.FrameRate is 0
            ? T("pip.frameRate.matchMonitor") : preset.FrameRate?.ToString() ?? T("pip.useSettings")));
        if (preset.OpacityPercent != current.OpacityPercent) changes.Add(T("pip.opacity") + ": " + (preset.OpacityPercent?.ToString() ?? T("pip.useSettings")));
        if (preset.Scaling != current.Scaling) changes.Add(T("pip.scaling"));
        if (preset.PositionLocked is { } locked && locked != current.PositionLocked) changes.Add(T("pip.lockPosition") + ": " + (locked ? T("common.yes") : T("common.no")));
        if (preset.TitleBarAlways is { } always && always != TitleBarAlways) changes.Add(T("pip.titleBarAlways") + ": " + (always ? T("common.yes") : T("common.no")));
        if (preset.KeepAspectRatio is { } keep && keep != _overrides.KeepAspectRatio) changes.Add(T("pip.keepAspectRatio") + ": " + (keep ? T("common.yes") : T("common.no")));
        if (preset.Turn != _turn) changes.Add(T("pip.turn"));
        if (preset.Look != _look) changes.Add(T("pip.look"));
        if (!(preset.Areas ?? []).SequenceEqual(current.Areas ?? [])) changes.Add(T("pip.areas.preset"));
        if (preset.HiddenFromSharing is { } hidden && hidden != HiddenFromSharing) changes.Add(T("pip.hideFromSharing") + ": " + (hidden ? T("common.yes") : T("common.no")));
        if (preset.Covers is { } covers && !covers.SequenceEqual(current.Covers ?? [])) changes.Add(T("pip.covers.preset"));
        return changes.Count == 0 ? T("pip.presets.noChanges") : string.Join("; ", changes);
    }

    private static ToolStripMenuItem Choices<T1>(string title, T1 current, (string Label, T1 Value)[] choices, Action<T1> choose)
    {
        var menu = new ToolStripMenuItem(title);
        foreach ((string label, T1 value) in choices)
            menu.DropDownItems.Add(StayingOpen.Keep(new ToolStripMenuItem(label, null, (sender, _) =>
            {
                choose(value);
                foreach (ToolStripMenuItem other in menu.DropDownItems.OfType<ToolStripMenuItem>()) other.Checked = other == sender;
            }) { Checked = EqualityComparer<T1>.Default.Equals(value, current) }.OneOf()));
        return menu;
    }

    // Ticked from what the view then has, not flipped: a change the view turns down leaves it as it was.
    private static ToolStripMenuItem Toggle(string text, Func<bool> on, Action flip) =>
        StayingOpen.Keep(new ToolStripMenuItem(text, null, (sender, _) =>
        {
            try { flip(); }
            finally { ((ToolStripMenuItem)sender!).Checked = on(); }
        }) { Checked = on() });

    private void ReturnFocusAfterMenu()
    {
        if (!IsHandleCreated || IsDisposed || User32.GetForegroundWindow() != Handle)
            return;
        bool hiddenSource = _foregroundBeforeMenu == _source && _keptHidden;
        if (_foregroundBeforeMenu != 0 && !hiddenSource)
            User32.SetForegroundWindow(_foregroundBeforeMenu);
    }
}
