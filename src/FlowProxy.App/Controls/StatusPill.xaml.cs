using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FlowProxy.App.Controls;

/// <summary>
/// Displays a color-coded status pill for proxy or run states.
/// </summary>
public partial class StatusPill : UserControl
{
    /// <summary>Status dependency property accepting string or enum values.</summary>
    public static readonly DependencyProperty StatusProperty =
        DependencyProperty.Register(nameof(Status), typeof(object), typeof(StatusPill),
            new PropertyMetadata("New", OnStatusChanged));

    /// <summary>Initializes a new <see cref="StatusPill"/>.</summary>
    public StatusPill()
    {
        InitializeComponent();
        UpdateVisual("New");
    }

    /// <summary>Gets or sets the status value.</summary>
    public object? Status
    {
        get => GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    private static void OnStatusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is StatusPill pill)
        {
            pill.UpdateVisual(e.NewValue?.ToString() ?? string.Empty);
        }
    }

    private void UpdateVisual(string status)
    {
        StatusText.Text = status;
        Color bg = status.ToLowerInvariant() switch
        {
            "ready" or "succeeded" => Color.FromRgb(22, 163, 74),
            "cooling" or "testing" or "running" or "paused" => Color.FromRgb(37, 99, 235),
            "burned" or "dead" or "failed" => Color.FromRgb(220, 38, 38),
            _ => Color.FromRgb(107, 114, 128)
        };
        PillBorder.Background = new SolidColorBrush(bg);
    }
}
