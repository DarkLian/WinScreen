using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WinScreen.SettingsApp.Pages;

// A level set with a slider and its number beside it, as the old window's sliders showed it. Changed comes from the
// person only, not from Value being set.
public sealed partial class Level : StackPanel
{
    private readonly Slider _slider = new() { Width = 200, VerticalAlignment = VerticalAlignment.Center, IsThumbToolTipEnabled = false, SmallChange = 1, LargeChange = 10 };
    private readonly TextBlock _number = new() { MinWidth = 36, VerticalAlignment = VerticalAlignment.Center };
    private bool _setting;

    public Level()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 12;
        Children.Add(_slider);
        Children.Add(_number);
        _slider.ValueChanged += (_, args) =>
        {
            _number.Text = Text((int)Math.Round(args.NewValue));
            if (!_setting) Changed?.Invoke((int)Math.Round(args.NewValue));
        };
    }

    public double Minimum { get => _slider.Minimum; set => _slider.Minimum = value; }

    public double Maximum { get => _slider.Maximum; set => _slider.Maximum = value; }

    public double Step
    {
        get => _slider.StepFrequency;
        set => _slider.StepFrequency = _slider.SmallChange = value;
    }

    internal Slider Slider => _slider;

    // What the number beside the slider says. It must fit the number's width, or the slider moves off the others' line.
    internal Func<int, string>? Format
    {
        get;
        set
        {
            field = value;
            _number.Text = Text(Value);
        }
    }

    private string Text(int value) => Format?.Invoke(value) ?? value.ToString(System.Globalization.CultureInfo.CurrentCulture);

    internal int Value
    {
        get => (int)Math.Round(_slider.Value);
        set
        {
            _setting = true;
            try
            {
                _slider.Value = value;
                _number.Text = Text((int)Math.Round(_slider.Value));
            }
            finally { _setting = false; }
        }
    }

    internal event Action<int>? Changed;
}
