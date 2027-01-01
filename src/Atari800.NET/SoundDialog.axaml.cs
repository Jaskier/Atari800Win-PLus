using System;
using Atari800.NET.Emulator;
using Atari800.NET.Emulator.Native;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Atari800.NET;

/// <summary>
/// Sound dialog — enable/mute/volume/playback rate, POKEY synthesis quality
/// (1 = classic, 2..4 = mzpokeysnd filter), two-Pokey stereo and digitized
/// effects. Mirrors the original Win+ "Sound options" dialog, minus the
/// DirectSound-era knobs (latency/divisor/resolution) that the portable core
/// never reads. Enable/mute/volume/rate/stereo/quality are shim-level;
/// digitized maps to g_Sound.nDigitized, which the core honours. Everything
/// applies live.
/// </summary>
public partial class SoundDialog : Window
{
    /// <summary>Playback rates offered by the original dialog (Hz).</summary>
    private static readonly int[] Rates = { 8000, 11025, 21280, 22050, 31920, 44100, 48000 };

    private bool _loading; // suppress change handlers while populating controls

    public SoundDialog()
    {
        InitializeComponent();
        Loaded += OnLoaded;

        SoundEnabledCheck.IsCheckedChanged += (_, _) => { if (!_loading) A800Native.a800_set_sound_enabled(SoundEnabledCheck.IsChecked == true); };
        MutedCheck.IsCheckedChanged       += (_, _) => { if (!_loading) A800Native.a800_set_sound_muted(MutedCheck.IsChecked == true); };
        VolumeSlider.ValueChanged         += (_, _) => ApplyVolume();
        RateCombo.SelectionChanged        += (_, _) => ApplyRate();
        QualityCombo.SelectionChanged     += (_, _) => { if (!_loading) A800Native.a800_set_sound_quality(QualityCombo.SelectedIndex + 1); };
        StereoCheck.IsCheckedChanged      += (_, _) => { if (!_loading) A800Native.a800_set_sound_stereo(StereoCheck.IsChecked == true); };
        DigitizedCheck.IsCheckedChanged   += (_, _) => { if (!_loading) A800Native.a800_set_sound_digitized(DigitizedCheck.IsChecked == true); };

        // Closing (X or Close) persists the live core values.
        Closed += (_, _) =>
        {
            var s = SettingsService.Current;
            s.SoundEnabled = A800Native.a800_get_sound_enabled();
            s.SoundMuted = A800Native.a800_get_sound_muted();
            s.SoundVolume = A800Native.a800_get_sound_volume();
            s.SoundRate = A800Native.a800_get_sound_rate();
            s.SoundStereo = A800Native.a800_get_sound_stereo();
            s.SoundQuality = A800Native.a800_get_sound_quality();
            s.SoundDigitized = A800Native.a800_get_sound_digitized();
            SettingsService.Save();
        };
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        _loading = true;

        SoundEnabledCheck.IsChecked = A800Native.a800_get_sound_enabled();
        MutedCheck.IsChecked        = A800Native.a800_get_sound_muted();
        int vol = Math.Clamp(A800Native.a800_get_sound_volume(), 0, 100);
        VolumeSlider.Value = vol;
        VolumeValue.Text = $"{vol}%";
        int rate = A800Native.a800_get_sound_rate();
        RateCombo.SelectedIndex = Math.Max(0, Array.IndexOf(Rates, rate));
        QualityCombo.SelectedIndex = Math.Clamp(A800Native.a800_get_sound_quality(), 1, 4) - 1;
        StereoCheck.IsChecked    = A800Native.a800_get_sound_stereo();
        DigitizedCheck.IsChecked = A800Native.a800_get_sound_digitized();

        _loading = false;
    }

    private void ApplyVolume()
    {
        if (_loading) return;
        int vol = (int)VolumeSlider.Value;
        VolumeValue.Text = $"{vol}%";
        A800Native.a800_set_sound_volume(vol);
    }

    private void ApplyRate()
    {
        if (_loading) return;
        A800Native.a800_set_sound_rate(Rates[RateCombo.SelectedIndex]);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
