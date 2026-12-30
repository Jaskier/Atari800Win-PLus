using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Atari800.NET.Native;

namespace Atari800.NET;

/// <summary>Modeless disk-drive panel: attach / eject / read-only / boot for
/// D1:-D8:, plus blank-ATR creation (Faza 2).</summary>
public partial class DiskDrivesDialog : Window
{
    internal static readonly string[] DiskPatterns =
        { "*.atr", "*.atx", "*.xfd", "*.pro", "*.imf", "*.dcm" };

    private readonly TextBlock[] _name = new TextBlock[8];
    private readonly TextBlock[] _status = new TextBlock[8];
    private readonly CheckBox[] _ro = new CheckBox[8];
    private readonly Button[] _eject = new Button[8];
    private Button[] _boot = new Button[8];
    private DispatcherTimer? _timer;
    private bool _updating; // suppress RO events while Refresh() sets checkboxes

    public DiskDrivesDialog()
    {
        InitializeComponent();
        BuildRows();
        Refresh();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Closed += (_, _) => _timer?.Stop();
    }

    private void BuildRows()
    {
        for (int i = 0; i < 8; i++)
        {
            int drive = i;
            DriveRows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Add(new TextBlock { Text = $"D{i + 1}:", VerticalAlignment = VerticalAlignment.Center }, i, 0);

            _name[i] = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 3),
            };
            Add(_name[i], i, 1);

            _status[i] = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 11 };
            Add(_status[i], i, 2);

            _ro[i] = new CheckBox { Content = "RO", VerticalAlignment = VerticalAlignment.Center };
            _ro[i].IsCheckedChanged += (_, _) => OnRoToggle(drive, _ro[drive].IsChecked == true);
            Add(_ro[i], i, 3);

            var attach = new Button { Content = "Attach...", Margin = new Thickness(4, 2, 0, 2) };
            attach.Click += async (_, _) =>
            {
                if (Owner is MainWindow mw) { await mw.AttachDiskToDrive(drive); Refresh(); }
            };
            Add(attach, i, 4);

            _boot[i] = new Button { Content = "Boot", Margin = new Thickness(4, 2, 0, 2) };
            ToolTip.SetTip(_boot[i], "Cold restart - the Atari boots from the first drive with a disk");
            _boot[i].Click += (_, _) => { (Owner as MainWindow)?.RequestReboot(cold: true); Close(); };
            Add(_boot[i], i, 5);

            _eject[i] = new Button { Content = "Eject", Margin = new Thickness(4, 2, 0, 2) };
            _eject[i].Click += (_, _) => { A800Native.a800_disk_dismount(drive); Refresh(); };
            Add(_eject[i], i, 6);
        }
    }

    private void Add(Control c, int row, int col)
    {
        Grid.SetRow(c, row);
        Grid.SetColumn(c, col);
        DriveRows.Children.Add(c);
    }

    private void Refresh()
    {
        _updating = true;
        for (int i = 0; i < 8; i++)
        {
            int st = A800Native.a800_get_drive_status(i);
            string path = A800Native.GetDriveFilename(i);
            bool mounted = st >= 2;
            _name[i].Text = mounted ? Path.GetFileName(path) : "";
            ToolTip.SetTip(_name[i], mounted ? path : null);
            _status[i].Text = st switch
            {
                0 => "Off",
                1 => "No disk",
                2 => "Read-only",
                _ => "Read-write",
            };
            _ro[i].IsChecked = st == 2;
            _ro[i].IsEnabled = mounted;
            _eject[i].IsEnabled = mounted;
            _boot[i].IsEnabled = mounted;
        }
        _updating = false;
    }

    private void OnRoToggle(int drive, bool readOnly)
    {
        if (_updating) return;
        string path = A800Native.GetDriveFilename(drive);
        if (path.Length == 0) return;
        // remount the same image with the other write mode
        A800Native.a800_disk_dismount(drive);
        int rc = A800Native.a800_open_file(path, reboot: false, drive + 1, readOnly);
        Refresh();
        int st = A800Native.a800_get_drive_status(drive);
        if (rc <= 0)
            _status[drive].Text = "mount FAILED";
        else if (!readOnly && st == 2)
        {
            _status[drive].Text = "protected";
            ToolTip.SetTip(_status[drive], "The file is read-only on disk or the ATR header is write-protected - the core mounts it read-only");
        }
    }

    private async void OnNewImageClick(object? sender, RoutedEventArgs e)
    {
        var dlg = new NewDiskDialog();
        await dlg.ShowDialog(this);
        Refresh();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
