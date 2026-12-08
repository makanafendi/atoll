using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Atoll.Controls;
using Atoll.Models;
using Atoll.Services;

namespace Atoll.Views.Widgets;

public partial class VolumeMixerWidget : UserControl, IWidgetEscapeHandler
{
    private static readonly SolidColorBrush ModeIdleBrush = Freeze(Color.FromRgb(138, 138, 152));
    private static readonly SolidColorBrush EmptyAppsBrush = Freeze(Color.FromRgb(146, 146, 158));

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private readonly AudioService _audio;
    private readonly SoundEffectsService _sounds;
    private bool _isMicMode;
    private int _lastDialDetent = -1;

    public VolumeMixerWidget(AudioService audio, SoundEffectsService sounds)
    {
        InitializeComponent();
        _audio = audio;
        _sounds = sounds;

        IslandInteractionGuard.Attach(DevicePopup);

        _audio.MasterVolumeChanged += (_, data) => Dispatcher.BeginInvoke(() =>
        {
            if (IsVisible && !_isMicMode)
            {
                MasterDial.Value = data.Volume;
                MasterDial.IsMuted = data.Muted;
                UpdateMasterReadout(data.Volume, data.Muted);
            }
        });

        _audio.DevicesChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (IsVisible) RefreshMixer();
        });

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) RefreshMixer();
            else DevicePopup.IsOpen = false;
        };
    }

    public bool TryHandleEscape()
    {
        if (DevicePopup.IsOpen)
        {
            DevicePopup.IsOpen = false;
            return true;
        }
        return false;
    }

    public void RefreshMixer()
    {
        var sessions = _audio.GetActiveSessions();
        AutomationProperties.SetName(MasterDial, _isMicMode ? "Microphone volume" : "Master output volume");
        ActiveDeviceText.Text = _isMicMode ? _audio.ActiveMicName : _audio.ActiveOutputName;

        if (_isMicMode)
        {
            MasterDial.Value = _audio.MicVolume;
            MasterDial.IsMuted = _audio.IsMicMuted;
            UpdateMasterReadout(_audio.MicVolume, _audio.IsMicMuted);
        }
        else
        {
            MasterDial.Value = _audio.MasterVolume;
            MasterDial.IsMuted = _audio.IsMasterMuted;
            UpdateMasterReadout(_audio.MasterVolume, _audio.IsMasterMuted);
        }

        OutputModeBtn.Foreground = !_isMicMode ? Brushes.White : ModeIdleBrush;
        MicModeBtn.Foreground = _isMicMode ? Brushes.White : ModeIdleBrush;

        AppFadersPanel.Children.Clear();

        if (sessions.Count == 0)
        {
            AppFadersPanel.Children.Add(new TextBlock
            {
                Text = "No active audio apps",
                Foreground = EmptyAppsBrush,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(16, 0, 0, 0)
            });
            return;
        }

        foreach (var session in sessions)
        {
            var col = new StackPanel
            {
                Width = 60,
                Margin = new Thickness(3, 0, 3, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = $"{session.DisplayName} ({Math.Round(session.Volume * 100)}%)"
            };

            var fader = new StudioFaderSlider
            {
                Width = 28,
                Height = 78,
                Value = session.Volume,
                IsMuted = session.IsMuted,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            AutomationProperties.SetName(fader, $"{session.DisplayName} volume");
            fader.UserValueChanged += (_, val) =>
            {
                session.Volume = (float)val;
                session.IsMuted = false;
                fader.IsMuted = false;
                _audio.SetSessionVolume(session.SessionKey, (float)val);
                col.ToolTip = $"{session.DisplayName} ({Math.Round(val * 100)}%)";
            };

            var iconBtn = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(6),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 6, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Opacity = session.IsMuted ? 0.36 : 1.0,
                ToolTip = $"Click to mute {session.DisplayName}"
            };

            if (session.Icon is not null && !session.IsSystemSounds)
            {
                iconBtn.Child = new Image
                {
                    Source = session.Icon,
                    Width = 18,
                    Height = 18,
                    Stretch = Stretch.Uniform
                };
            }
            else
            {
                iconBtn.Child = SymbolIcon.Create(
                    session.IsSystemSounds ? "\uE767" : "\uE8D6",
                    16,
                    new SolidColorBrush(Color.FromRgb(220, 220, 228)));
            }

            var appLabel = new TextBlock
            {
                Text = FormatShortAppLabel(session.DisplayName, session.IsSystemSounds),
                Foreground = new SolidColorBrush(session.IsMuted ? Color.FromRgb(118, 118, 130) : Color.FromRgb(158, 158, 170)),
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.WordEllipsis,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                MaxWidth = 58,
                MaxHeight = 30,
                Margin = new Thickness(0, 2, 0, 0)
            };

            iconBtn.MouseLeftButtonUp += (_, e) =>
            {
                var muted = _audio.ToggleSessionMute(session.SessionKey);
                session.IsMuted = muted;
                fader.IsMuted = muted;
                iconBtn.Opacity = muted ? 0.36 : 1.0;
                appLabel.Foreground = new SolidColorBrush(muted ? Color.FromRgb(118, 118, 130) : Color.FromRgb(158, 158, 170));
                e.Handled = true;
            };

            col.Children.Add(fader);
            col.Children.Add(iconBtn);
            col.Children.Add(appLabel);
            AppFadersPanel.Children.Add(col);
        }
    }

    private static string FormatShortAppLabel(string displayName, bool isSystem)
    {
        if (isSystem) return "System";
        var name = displayName.Trim();
        if (name.Length == 0) return "App";
        return char.ToUpperInvariant(name[0]) + name[1..];
    }

    private void UpdateMasterReadout(float vol, bool muted)
    {
        if (_isMicMode)
        {
            MasterMuteBtn.Content = muted ? "\uEC54" : "\uE720";
            MasterLevelText.Text = muted ? "Muted" : $"{(int)Math.Round(vol * 100)}";
        }
        else
        {
            MasterMuteBtn.Content = muted || vol < 0.01f ? "\uE74F" : "\uE767";
            MasterLevelText.Text = muted ? "Muted" : $"{(int)Math.Round(vol * 100)}";
        }
    }

    private void OnMasterDialChanged(object? sender, double val)
    {
        int detent = (int)Math.Round(val * 24);
        if (detent != _lastDialDetent)
        {
            _lastDialDetent = detent;
            _sounds.PlayTactileTick();
        }

        if (_isMicMode)
        {
            _audio.SetMicVolume((float)val);
            MasterDial.IsMuted = false;
            UpdateMasterReadout((float)val, false);
        }
        else
        {
            _audio.SetMasterVolume((float)val);
            MasterDial.IsMuted = false;
            UpdateMasterReadout((float)val, false);
        }
    }

    private void OnMasterMuteClick(object sender, RoutedEventArgs e)
    {
        if (_isMicMode)
        {
            _audio.ToggleMicMute();
            MasterDial.IsMuted = _audio.IsMicMuted;
            UpdateMasterReadout(_audio.MicVolume, _audio.IsMicMuted);
        }
        else
        {
            _audio.ToggleMasterMute();
            MasterDial.IsMuted = _audio.IsMasterMuted;
            UpdateMasterReadout(_audio.MasterVolume, _audio.IsMasterMuted);
        }
    }

    private void OnOutputModeClick(object sender, RoutedEventArgs e)
    {
        _isMicMode = false;
        RefreshMixer();
    }

    private void OnMicModeClick(object sender, RoutedEventArgs e)
    {
        if (!_audio.HasMicrophone) return;
        _isMicMode = true;
        RefreshMixer();
    }

    private void OnDeviceDropdownClick(object sender, RoutedEventArgs e)
    {
        DeviceListPanel.Children.Clear();
        var devices = _audio.GetOutputDevices();
        foreach (var dev in devices)
        {
            var btn = new Button
            {
                Style = TryFindResource("IslandGhostButton") as Style,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 6, 10, 6),
                Background = dev.IsDefault ? new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)) : Brushes.Transparent,
                Content = new TextBlock
                {
                    Text = (dev.IsDefault ? "●  " : "    ") + dev.FriendlyName,
                    Foreground = new SolidColorBrush(dev.IsDefault ? Colors.White : Color.FromRgb(192, 192, 204)),
                    FontWeight = dev.IsDefault ? FontWeights.SemiBold : FontWeights.Normal,
                    FontSize = 12
                }
            };
            btn.Click += (_, _) =>
            {
                _audio.SetDefaultOutputDevice(dev.Id);
                DevicePopup.IsOpen = false;
                _isMicMode = false;
                RefreshMixer();
            };
            DeviceListPanel.Children.Add(btn);
        }
        DevicePopup.IsOpen = true;
    }

    private void OnFadersScrollWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer sv && sv.ScrollableWidth > 0)
        {
            sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta * 0.55);
            e.Handled = true;
        }
    }
}
