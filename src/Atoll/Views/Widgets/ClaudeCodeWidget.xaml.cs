using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Atoll.Models;
using Atoll.Services;

namespace Atoll.Views.Widgets;

public partial class ClaudeCodeWidget : UserControl, IWidgetEscapeHandler
{
    private readonly ClaudeCodeService _claude;
    private readonly SettingsService _settings;
    private string? _selectedSessionId;

    public event EventHandler? SettingsRequested;

    public ClaudeCodeWidget(ClaudeCodeService claude, SettingsService settings)
    {
        InitializeComponent();
        _claude = claude;
        _settings = settings;

        _claude.SessionsChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible) Render(); });
        _settings.SettingsChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible) Render(); });

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Render();
        };

        Render();
    }

    public bool TryHandleEscape()
    {
        if (_selectedSessionId is not null)
        {
            _selectedSessionId = null;
            Render();
            return true;
        }
        return false;
    }

    public void FocusSession(string sessionId)
    {
        _selectedSessionId = sessionId;
        Render();
    }

    private void Render()
    {
        var sessions = _claude.Sessions;
        var selected = _selectedSessionId is not null
            ? sessions.FirstOrDefault(s => s.Id == _selectedSessionId)
            : null;
        if (selected is null) _selectedSessionId = null;

        if (selected is not null)
        {
            BackToListBtn.Visibility = Visibility.Visible;
            HeaderTitleText.Text = selected.ProjectName;
            SessionsListView.Visibility = Visibility.Collapsed;
            SessionDetailView.Visibility = Visibility.Visible;
            RenderSessionDetail(selected);
            return;
        }

        BackToListBtn.Visibility = Visibility.Collapsed;
        HeaderTitleText.Text = "Agents";
        SessionDetailView.Visibility = Visibility.Collapsed;
        SessionsListView.Visibility = Visibility.Visible;
        RenderSessionsList(sessions);
    }

    private void RenderSessionsList(IReadOnlyList<AgentSession> sessions)
    {
        SessionsStack.Children.Clear();
        var hooksMissing = CodingAgents.All.Any(agent => !_claude.AreHooksInstalled(agent));
        QuickInstallHooksBtn.Visibility = hooksMissing ? Visibility.Visible : Visibility.Collapsed;

        if (sessions.Count == 0)
        {
            NoSessionsPanel.Visibility = Visibility.Visible;
            return;
        }

        NoSessionsPanel.Visibility = Visibility.Collapsed;
        var cardBg = TryFindResource("CardSurfaceBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(24, 24, 28));
        var cardHover = TryFindResource("CardHoverBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(35, 35, 41));
        var cardBorder = TryFindResource("CardBorderBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
        var cardBorderHover = TryFindResource("CardBorderHoverBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));

        foreach (var s in sessions.Take(8))
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = cardBg,
                BorderBrush = cardBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 5),
                Cursor = Cursors.Hand
            };

            var waiting = s.PendingPrompt is not null;
            var restBorder = waiting
                ? new SolidColorBrush(Color.FromArgb(150, 255, 159, 10))
                : cardBorder;
            card.BorderBrush = restBorder;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dot = new Ellipse
            {
                Width = 7.5,
                Height = 7.5,
                Fill = BrushFromHex(s.StateColorHex),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            grid.Children.Add(dot);

            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            mid.Children.Add(new TextBlock
            {
                Text = CodingAgents.Short(s.AgentKind),
                Foreground = Brushes.White,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold
            });
            var where = string.Join(", ", new[] { s.ProjectName, s.GitBranch }.Where(part => !string.IsNullOrWhiteSpace(part)));
            if (!string.IsNullOrWhiteSpace(where))
            {
                mid.Children.Add(new TextBlock
                {
                    Text = where,
                    Foreground = new SolidColorBrush(Color.FromRgb(176, 176, 188)),
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            var sub = waiting
                ? s.PendingPrompt!.Summary
                : (!string.IsNullOrWhiteSpace(s.CurrentActivity) ? s.CurrentActivity : s.LastPrompt);
            mid.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(sub) ? s.StateLabel : sub,
                Foreground = new SolidColorBrush(waiting ? Color.FromRgb(255, 185, 85) : Color.FromRgb(166, 166, 178)),
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 1, 0, 0)
            });
            Grid.SetColumn(mid, 1);
            grid.Children.Add(mid);

            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8, 0, 0, 0) };
            right.Children.Add(new TextBlock
            {
                Text = s.StateLabel,
                Foreground = BrushFromHex(s.StateColorHex),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Right
            });
            right.Children.Add(new TextBlock
            {
                Text = s.RelativeTime,
                Foreground = new SolidColorBrush(Color.FromRgb(140, 140, 152)),
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Right
            });
            if (s.PendingPrompt is not null)
            {
                var dismiss = new Button
                {
                    Style = TryFindResource("IslandGhostButton") as Style,
                    Content = "Dismiss",
                    FontSize = 10.5,
                    Padding = new Thickness(8, 2, 8, 2),
                    Margin = new Thickness(0, 4, 0, 0),
                    Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0x45, 0x3A)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x52, 0xFF, 0x45, 0x3A)),
                    BorderThickness = new Thickness(1),
                    Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x80, 0x78)),
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                var pendingSession = s;
                dismiss.Click += (_, e) =>
                {
                    _claude.DismissApproval(pendingSession);
                    e.Handled = true;
                };
                right.Children.Add(dismiss);
            }
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);

            card.Child = grid;
            var hoverBorder = waiting ? new SolidColorBrush(Color.FromArgb(210, 255, 159, 10)) : cardBorderHover;
            card.MouseEnter += (_, _) => { card.Background = cardHover; card.BorderBrush = hoverBorder; };
            card.MouseLeave += (_, _) => { card.Background = cardBg; card.BorderBrush = restBorder; };
            card.MouseLeftButtonUp += (_, e) =>
            {
                _selectedSessionId = s.Id;
                Render();
                e.Handled = true;
            };
            SessionsStack.Children.Add(card);
        }
    }

    private void RenderSessionDetail(AgentSession s)
    {
        SessionDetailContent.Children.Clear();

        var metaParts = new List<string> { s.AgentKind, s.StateLabel };
        if (!string.IsNullOrWhiteSpace(s.GitBranch)) metaParts.Add(s.GitBranch);
        if (!string.IsNullOrWhiteSpace(s.ModelName)) metaParts.Add(s.ModelName);
        if (s.ContextPercent > 0) metaParts.Add($"{Math.Round(s.ContextPercent)}% ctx");

        SessionDetailContent.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", metaParts),
            Foreground = new SolidColorBrush(Color.FromRgb(156, 156, 168)),
            FontSize = 10.5,
            Margin = new Thickness(0, 0, 0, 3)
        });

        if (!string.IsNullOrWhiteSpace(s.LastPrompt))
        {
            SessionDetailContent.Children.Add(new TextBlock
            {
                Text = $"“{s.LastPrompt}”",
                Foreground = new SolidColorBrush(Color.FromRgb(234, 234, 242)),
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 0, 4)
            });
        }

        if (s.Todos.Count > 0)
        {
            var done = s.Todos.Count(t => t.IsDone);
            var todoPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 5) };
            todoPanel.Children.Add(new TextBlock
            {
                Text = $"Tasks {done}/{s.Todos.Count}",
                Foreground = new SolidColorBrush(Color.FromRgb(158, 158, 170)),
                FontSize = 10,
                Margin = new Thickness(0, 0, 0, 2)
            });
            var barTrack = new Border
            {
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                Background = new SolidColorBrush(Color.FromRgb(46, 46, 54)),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            barTrack.Child = new Border
            {
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                Background = new SolidColorBrush(Color.FromRgb(48, 209, 88)),
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = Math.Max(6, 360.0 * done / s.Todos.Count)
            };
            todoPanel.Children.Add(barTrack);
            SessionDetailContent.Children.Add(todoPanel);
        }

        if (s.PendingPrompt is not null)
        {
            var promptCard = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 159, 10)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(95, 255, 159, 10)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 6, 10, 7),
                Margin = new Thickness(0, 1, 0, 2)
            };

            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(s.PendingPrompt.ToolName)
                    ? "Needs your response"
                    : $"Permission, {s.PendingPrompt.ToolName}",
                Foreground = new SolidColorBrush(Color.FromRgb(255, 184, 77)),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold
            });

            stack.Children.Add(new TextBlock
            {
                Text = s.PendingPrompt.Summary,
                Foreground = Brushes.White,
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 6)
            });

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal };
            var allowBtn = new Button
            {
                Style = TryFindResource("IslandPrimaryButton") as Style,
                Content = "Allow",
                Padding = new Thickness(14, 4, 14, 4),
                Margin = new Thickness(0, 0, 6, 0)
            };
            allowBtn.Click += (_, _) => _claude.SubmitDecision(s, "allow");

            var denyBtn = new Button
            {
                Style = TryFindResource("IslandGhostButton") as Style,
                Background = new SolidColorBrush(Color.FromRgb(38, 38, 46)),
                Foreground = Brushes.White,
                Content = "Deny",
                Padding = new Thickness(12, 4, 12, 4),
                Margin = new Thickness(0, 0, 8, 0)
            };
            denyBtn.Click += (_, _) => _claude.SubmitDecision(s, "deny");

            var dismissBtn = new Button
            {
                Style = TryFindResource("IslandGhostButton") as Style,
                Content = "Dismiss",
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 8, 0),
                Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0x45, 0x3A)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x52, 0xFF, 0x45, 0x3A)),
                BorderThickness = new Thickness(1),
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x80, 0x78))
            };
            dismissBtn.Click += (_, _) => _claude.DismissApproval(s);

            var replyBox = new TextBox
            {
                Style = TryFindResource("IslandSearchBox") as Style,
                Tag = "Or reply…",
                Width = 140,
                Height = 26,
                Padding = new Thickness(8, 2, 8, 2)
            };
            replyBox.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(replyBox.Text))
                {
                    _claude.SubmitDecision(s, "reply", replyBox.Text.Trim());
                    e.Handled = true;
                }
            };

            btnRow.Children.Add(allowBtn);
            btnRow.Children.Add(denyBtn);
            btnRow.Children.Add(dismissBtn);
            btnRow.Children.Add(replyBox);
            stack.Children.Add(btnRow);
            promptCard.Child = stack;
            SessionDetailContent.Children.Add(promptCard);
        }
        else if (!string.IsNullOrWhiteSpace(s.LastSummary) || !string.IsNullOrWhiteSpace(s.CurrentActivity))
        {
            SessionDetailContent.Children.Add(new TextBlock
            {
                Text = !string.IsNullOrWhiteSpace(s.LastSummary) ? s.LastSummary : s.CurrentActivity,
                Foreground = new SolidColorBrush(Color.FromRgb(176, 176, 186)),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 6)
            });
        }
    }

    private static SolidColorBrush BrushFromHex(string hex)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
        catch { return Brushes.White; }
    }

    private void OnBackToListClick(object sender, RoutedEventArgs e)
    {
        _selectedSessionId = null;
        Render();
    }

    private void OnInstallHooksClick(object sender, RoutedEventArgs e)
    {
        var (ok, msg) = _claude.InstallMissingHooks();
        HookFeedbackText.Text = msg;
        HookFeedbackText.Foreground = new SolidColorBrush(ok ? Color.FromRgb(48, 209, 88) : Color.FromRgb(255, 69, 58));
        HookFeedbackText.Visibility = Visibility.Visible;
        Render();
    }

    private void OnSimulateClick(object sender, RoutedEventArgs e)
    {
        var demo = _claude.TriggerDemoSession();
        _selectedSessionId = demo.Id;
        Render();
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);
}
