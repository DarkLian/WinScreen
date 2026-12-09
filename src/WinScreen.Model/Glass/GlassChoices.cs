namespace WinScreen.Glass;

public enum BackdropFit { Fill = 0, Fit = 1, Stretch = 2, Tile = 3, Center = 4 }

public enum BackdropOrder { InOrder = 0, Shuffle = 1 }

// When a set goes on to its next: as a media player does, or after the minutes chosen.
public enum BackdropSwitch { VideoEnds = 0, Timed = 1 }

// Light or Dark flips a page that is the other way, as Dark mode does, before Glass.
public enum GlassText { AsItIs, Light, Dark }
