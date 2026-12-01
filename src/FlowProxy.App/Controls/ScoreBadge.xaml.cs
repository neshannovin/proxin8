using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FlowProxy.App.Controls;

/// <summary>
/// Displays a color-coded 0..100 proxy quality score badge.
/// </summary>
public partial class ScoreBadge : UserControl
{
    /// <summary>Score dependency property.</summary>
    public static readonly DependencyProperty ScoreProperty =
        DependencyProperty.Register(nameof(Score), typeof(int), typeof(ScoreBadge),
            new PropertyMetadata(0, OnScoreChanged));

    /// <summary>Initializes a new <see cref="ScoreBadge"/>.</summary>
    public ScoreBadge()
    {
        InitializeComponent();
        UpdateVisual(0);
    }

    /// <summary>Gets or sets the numeric score (0..100).</summary>
    public int Score
    {
        get => (int)GetValue(ScoreProperty);
        set => SetValue(ScoreProperty, value);
    }

    private static void OnScoreChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ScoreBadge badge)
        {
            badge.UpdateVisual((int)e.NewValue);
        }
    }

    private void UpdateVisual(int score)
    {
        ScoreText.Text = score.ToString();
        Color bg = score >= 70
            ? Color.FromRgb(22, 163, 74)
            : score >= 40
                ? Color.FromRgb(217, 119, 6)
                : Color.FromRgb(220, 38, 38);
        BadgeBorder.Background = new SolidColorBrush(bg);
    }
}
