using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlowProxy.App.Controls;

/// <summary>
/// Composite control combining a selector input box with an in-app browser picker button.
/// </summary>
public partial class SelectorPickerControl : UserControl
{
    /// <summary>SelectorText dependency property.</summary>
    public static readonly DependencyProperty SelectorTextProperty =
        DependencyProperty.Register(nameof(SelectorText), typeof(string), typeof(SelectorPickerControl),
            new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>TargetUrl dependency property.</summary>
    public static readonly DependencyProperty TargetUrlProperty =
        DependencyProperty.Register(nameof(TargetUrl), typeof(string), typeof(SelectorPickerControl),
            new PropertyMetadata(string.Empty));

    /// <summary>PickCommand dependency property.</summary>
    public static readonly DependencyProperty PickCommandProperty =
        DependencyProperty.Register(nameof(PickCommand), typeof(ICommand), typeof(SelectorPickerControl),
            new PropertyMetadata(null));

    /// <summary>Initializes a new <see cref="SelectorPickerControl"/>.</summary>
    public SelectorPickerControl()
    {
        InitializeComponent();
    }

    /// <summary>Gets or sets the bound selector string.</summary>
    public string SelectorText
    {
        get => (string)GetValue(SelectorTextProperty);
        set => SetValue(SelectorTextProperty, value);
    }

    /// <summary>Gets or sets the target URL passed to the picker.</summary>
    public string TargetUrl
    {
        get => (string)GetValue(TargetUrlProperty);
        set => SetValue(TargetUrlProperty, value);
    }

    /// <summary>Gets or sets the command invoked when clicking the picker button.</summary>
    public ICommand? PickCommand
    {
        get => (ICommand?)GetValue(PickCommandProperty);
        set => SetValue(PickCommandProperty, value);
    }
}
