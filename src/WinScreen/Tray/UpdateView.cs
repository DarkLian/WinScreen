namespace WinScreen.Settings;

// Where a check the person asked for shows its steps: the Settings program's update window.
internal interface IUpdateView
{
    // How far is unknown.
    const int Busy = -1;

    bool IsDisposed { get; }

    // Percent from 0 to 100, Busy, or null for no bar.
    void Say(string text, int? percent = null);

    void Offer(string text, string action, Action run);

    void BringForward();
}
