using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace DualSyncAudio
{
    internal sealed class MainForm : Form
    {
        private readonly AudioSyncEngine _engine;
        private readonly AppSettings _settings;

        private ComboBox _cmbBluetooth;
        private ComboBox _cmbLaptop;
        private Button _btnRefresh;
        private CheckBox _chkAutoDefault;
        private Label _lblWarning;

        private TrackBar _trkDelay;
        private Label _lblDelayValue;
        private Label _lblDelayDirection;
        private Button _btnMinus10;
        private Button _btnMinus1;
        private Button _btnZero;
        private Button _btnPlus1;
        private Button _btnPlus10;

        private TrackBar _trkLaptopGain;
        private Label _lblLaptopGainVal;
        private TrackBar _trkBtVol;
        private Label _lblBtVolVal;

        private Button _btnStartStop;
        private Button _btnTestClick;
        private CheckBox _chkMinimizeToTray;
        private Label _lblStatus;
        private Label _lblTelemetry;
        private Panel _meterBg;
        private Panel _meterFill;

        private NotifyIcon _trayIcon;
        private ToolStripMenuItem _trayToggleItem;
        private Icon _appIcon;

        private bool _updatingUi;
        private bool _allowClose;
        private bool _shownTrayTip;
        private Timer _deviceRefreshDebounce;
        private Timer _flipDebounce;

        public MainForm(AudioSyncEngine engine, AppSettings settings)
        {
            _engine = engine;
            _settings = settings;

            InitializeComponent();
            HookEngineEvents();
            LoadSettingsIntoUi();
            RefreshDeviceLists();
        }

        private void InitializeComponent()
        {
            SuspendLayout();

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            Text = "DualSync Audio — Surround Sound";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(244, 246, 250);
            ForeColor = Color.FromArgb(28, 32, 38);

            _appIcon = LoadAppIcon(new Size(32, 32));
            Icon = _appIcon;

            var root = new TableLayoutPanel
            {
                Location = new Point(0, 0),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 5,
                Margin = new Padding(0),
                Padding = new Padding(0, 0, 0, 10)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 600));

            // Header Banner
            var pnlHeader = new Panel
            {
                Dock = DockStyle.Fill,
                Height = 54,
                Margin = new Padding(0, 0, 0, 8),
                Padding = new Padding(16, 8, 16, 8),
                BackColor = Color.FromArgb(24, 34, 53)
            };
            var lblTitle = new Label
            {
                Text = "DualSync Audio — Surround Sound",
                Font = new Font("Segoe UI", 13f, FontStyle.Bold),
                ForeColor = Color.White,
                AutoSize = true,
                Location = new Point(16, 7)
            };
            var lblSub = new Label
            {
                Text = "Play synchronized audio through your Bluetooth speaker and laptop speakers",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                ForeColor = Color.FromArgb(185, 198, 218),
                AutoSize = true,
                Location = new Point(17, 32)
            };
            pnlHeader.Controls.Add(lblTitle);
            pnlHeader.Controls.Add(lblSub);
            root.Controls.Add(pnlHeader, 0, 0);

            // Card 1: Speakers
            var grpDevices = CreateCard("1. Speakers");
            var tblDev = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                Padding = new Padding(6, 4, 6, 4)
            };
            tblDev.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            tblDev.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var lblBt = new Label { Text = "Bluetooth Speaker:", AutoSize = true, Margin = new Padding(2, 2, 2, 2) };
            tblDev.Controls.Add(lblBt, 0, 0);
            tblDev.SetColumnSpan(lblBt, 2);

            _cmbBluetooth = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Dock = DockStyle.Fill,
                Margin = new Padding(2, 2, 6, 6)
            };
            _cmbBluetooth.SelectedIndexChanged += (s, e) => OnBluetoothSelectionChanged();

            _btnRefresh = new Button
            {
                Text = "Refresh",
                AutoSize = true,
                Padding = new Padding(8, 2, 8, 2),
                Margin = new Padding(0, 1, 2, 6),
                FlatStyle = FlatStyle.System
            };
            _btnRefresh.Click += (s, e) => RefreshDeviceLists();

            tblDev.Controls.Add(_cmbBluetooth, 0, 1);
            tblDev.Controls.Add(_btnRefresh, 1, 1);

            var lblLap = new Label { Text = "Laptop / Wired Speaker:", AutoSize = true, Margin = new Padding(2, 2, 2, 2) };
            tblDev.Controls.Add(lblLap, 0, 2);
            tblDev.SetColumnSpan(lblLap, 2);

            _cmbLaptop = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Dock = DockStyle.Fill,
                Margin = new Padding(2, 2, 2, 6)
            };
            _cmbLaptop.SelectedIndexChanged += (s, e) => SavePreferredNames();
            tblDev.Controls.Add(_cmbLaptop, 0, 3);
            tblDev.SetColumnSpan(_cmbLaptop, 2);

            _chkAutoDefault = new CheckBox
            {
                Text = "Auto-manage Windows Default speaker while syncing (restores on Stop)",
                AutoSize = true,
                Checked = true,
                Margin = new Padding(2, 2, 2, 2)
            };
            tblDev.Controls.Add(_chkAutoDefault, 0, 4);
            tblDev.SetColumnSpan(_chkAutoDefault, 2);

            grpDevices.Controls.Add(tblDev);
            root.Controls.Add(grpDevices, 0, 1);

            // Warning bar
            _lblWarning = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(552, 0),
                ForeColor = Color.FromArgb(180, 83, 9),
                Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
                Margin = new Padding(16, 2, 16, 4),
                Text = string.Empty,
                Visible = false
            };
            root.Controls.Add(_lblWarning, 0, 2);

            // Card 2: Sync & Volume
            var grpSync = CreateCard("2. Sync Offset & Volume");
            var tblSync = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                Padding = new Padding(6, 4, 6, 4)
            };
            tblSync.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            // Row 0: Big Readout (left) + Nudge buttons (right), Row 1: Direction subtitle (full width)
            var tblReadout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 2,
                Margin = new Padding(0, 0, 0, 2)
            };
            tblReadout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            tblReadout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _lblDelayValue = new Label
            {
                Text = "+150 ms",
                Font = new Font("Segoe UI", 15f, FontStyle.Bold),
                ForeColor = Color.FromArgb(20, 86, 175),
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 6, 0)
            };
            _lblDelayDirection = new Label
            {
                Text = "Delaying Laptop speaker (use + if Bluetooth lags behind)",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                ForeColor = Color.FromArgb(71, 85, 105),
                AutoSize = true,
                Margin = new Padding(2, 2, 0, 2)
            };

            var pnlButtons = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.LeftToRight,
                AutoSize = true,
                WrapContents = false,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0)
            };
            _btnMinus10 = CreateSmallBtn("-10");
            _btnMinus1 = CreateSmallBtn("-1");
            _btnZero = CreateSmallBtn("0");
            _btnPlus1 = CreateSmallBtn("+1");
            _btnPlus10 = CreateSmallBtn("+10");
            _btnMinus10.Click += (s, e) => NudgeDelay(-10);
            _btnMinus1.Click += (s, e) => NudgeDelay(-1);
            _btnZero.Click += (s, e) => SetDelayImmediate(0);
            _btnPlus1.Click += (s, e) => NudgeDelay(1);
            _btnPlus10.Click += (s, e) => NudgeDelay(10);
            pnlButtons.Controls.AddRange(new Control[] { _btnMinus10, _btnMinus1, _btnZero, _btnPlus1, _btnPlus10 });

            tblReadout.Controls.Add(_lblDelayValue, 0, 0);
            tblReadout.Controls.Add(pnlButtons, 1, 0);
            tblReadout.Controls.Add(_lblDelayDirection, 0, 1);
            tblReadout.SetColumnSpan(_lblDelayDirection, 2);
            tblSync.Controls.Add(tblReadout, 0, 0);

            // Row 1: Bidirectional Slider (-350 to +450)
            _trkDelay = new TrackBar
            {
                Minimum = -350,
                Maximum = 450,
                TickFrequency = 50,
                LargeChange = 15,
                SmallChange = 1,
                Dock = DockStyle.Fill,
                AutoSize = false,
                Height = 32,
                Margin = new Padding(0, 0, 0, 0)
            };
            _trkDelay.ValueChanged += (s, e) => OnDelaySliderChanged();
            tblSync.Controls.Add(_trkDelay, 0, 1);

            // Row 2: Scale labels
            var tblScale = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 3,
                Margin = new Padding(2, 0, 2, 6)
            };
            tblScale.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            tblScale.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16));
            tblScale.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            tblScale.Controls.Add(new Label
            {
                Text = "← -350 ms (Delay Bluetooth)",
                Font = new Font("Segoe UI", 8f),
                ForeColor = Color.FromArgb(100, 116, 139),
                AutoSize = true,
                Anchor = AnchorStyles.Left
            }, 0, 0);
            tblScale.Controls.Add(new Label
            {
                Text = "0 ms",
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                ForeColor = Color.FromArgb(100, 116, 139),
                AutoSize = true,
                Anchor = AnchorStyles.None
            }, 1, 0);
            tblScale.Controls.Add(new Label
            {
                Text = "+450 ms (Delay Laptop) →",
                Font = new Font("Segoe UI", 8f),
                ForeColor = Color.FromArgb(100, 116, 139),
                AutoSize = true,
                Anchor = AnchorStyles.Right
            }, 2, 0);
            tblSync.Controls.Add(tblScale, 0, 2);

            // Row 3: Volumes
            var tblVol = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 6,
                Margin = new Padding(0, 2, 0, 4)
            };
            tblVol.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblVol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            tblVol.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblVol.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblVol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            tblVol.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var lblLapVol = new Label { Text = "Laptop Vol:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(2, 4, 4, 0) };
            _trkLaptopGain = new TrackBar
            {
                Minimum = 0,
                Maximum = 200,
                TickFrequency = 25,
                AutoSize = false,
                Height = 28,
                Dock = DockStyle.Fill
            };
            _trkLaptopGain.ValueChanged += (s, e) => OnLaptopGainChanged();
            _lblLaptopGainVal = new Label { Text = "100%", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(2, 4, 10, 0) };

            var lblBtVol = new Label { Text = "BT Vol:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(4, 4, 4, 0) };
            _trkBtVol = new TrackBar
            {
                Minimum = 0,
                Maximum = 100,
                TickFrequency = 10,
                AutoSize = false,
                Height = 28,
                Dock = DockStyle.Fill
            };
            _trkBtVol.ValueChanged += (s, e) => OnBluetoothVolumeChanged();
            _lblBtVolVal = new Label { Text = "--%", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(2, 4, 2, 0) };

            tblVol.Controls.Add(lblLapVol, 0, 0);
            tblVol.Controls.Add(_trkLaptopGain, 1, 0);
            tblVol.Controls.Add(_lblLaptopGainVal, 2, 0);
            tblVol.Controls.Add(lblBtVol, 3, 0);
            tblVol.Controls.Add(_trkBtVol, 4, 0);
            tblVol.Controls.Add(_lblBtVolVal, 5, 0);
            tblSync.Controls.Add(tblVol, 0, 3);

            // Row 4: Audio meter
            var tblMeter = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 2,
                Margin = new Padding(0, 2, 0, 0)
            };
            tblMeter.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblMeter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var lblMeter = new Label
            {
                Text = "Audio Signal:",
                Font = new Font("Segoe UI", 8.25f),
                ForeColor = Color.FromArgb(95, 105, 120),
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(2, 0, 6, 0)
            };
            _meterBg = new Panel
            {
                Height = 10,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 3, 2, 2),
                BackColor = Color.FromArgb(222, 227, 236)
            };
            _meterFill = new Panel
            {
                Location = new Point(0, 0),
                Size = new Size(0, 10),
                BackColor = Color.FromArgb(22, 163, 74)
            };
            _meterBg.Controls.Add(_meterFill);
            tblMeter.Controls.Add(lblMeter, 0, 0);
            tblMeter.Controls.Add(_meterBg, 1, 0);
            tblSync.Controls.Add(tblMeter, 0, 4);

            grpSync.Controls.Add(tblSync);
            root.Controls.Add(grpSync, 0, 3);

            // Bottom Controls & Telemetry
            var tblBottom = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                Margin = new Padding(14, 6, 14, 4)
            };
            tblBottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var tblActions = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 3,
                Margin = new Padding(0, 0, 0, 8)
            };
            tblActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            tblActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
            tblActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24));

            _btnStartStop = new Button
            {
                Text = "Start Sync",
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                BackColor = Color.FromArgb(22, 119, 255),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Height = 38,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 8, 0)
            };
            _btnStartStop.FlatAppearance.BorderSize = 0;
            _btnStartStop.Click += (s, e) => ToggleStartStop();

            _btnTestClick = new Button
            {
                Text = "Test Sync Click: OFF",
                Height = 38,
                Dock = DockStyle.Fill,
                Enabled = false,
                Margin = new Padding(0, 0, 8, 0),
                FlatStyle = FlatStyle.System
            };
            _btnTestClick.Click += (s, e) => ToggleTestClick();

            _chkMinimizeToTray = new CheckBox
            {
                Text = "Minimize to tray",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Checked = true
            };
            _chkMinimizeToTray.CheckedChanged += (s, e) =>
            {
                if (!_updatingUi)
                {
                    _settings.MinimizeToTray = _chkMinimizeToTray.Checked;
                    SettingsStore.Save(_settings);
                }
            };

            tblActions.Controls.Add(_btnStartStop, 0, 0);
            tblActions.Controls.Add(_btnTestClick, 1, 0);
            tblActions.Controls.Add(_chkMinimizeToTray, 2, 0);
            tblBottom.Controls.Add(tblActions, 0, 0);

            _lblStatus = new Label
            {
                Text = "Ready — connect your Bluetooth speaker and press Start Sync.",
                AutoSize = true,
                MaximumSize = new Size(550, 0),
                ForeColor = Color.FromArgb(55, 65, 81),
                Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
                Margin = new Padding(0, 0, 0, 2)
            };
            _lblTelemetry = new Label
            {
                Text = "Buffer: -- ms | Ready",
                AutoSize = true,
                MaximumSize = new Size(550, 0),
                ForeColor = Color.FromArgb(100, 116, 139),
                Font = new Font("Segoe UI", 8.25f)
            };
            tblBottom.Controls.Add(_lblStatus, 0, 1);
            tblBottom.Controls.Add(_lblTelemetry, 0, 2);
            root.Controls.Add(tblBottom, 0, 4);

            Controls.Add(root);

            // System Tray Icon
            var trayMenu = new ContextMenuStrip();
            _trayToggleItem = new ToolStripMenuItem("Start Sync", null, (s, e) => ToggleStartStop());
            var openItem = new ToolStripMenuItem("Open Window", null, (s, e) => RestoreFromTray());
            var restoreDefaultItem = new ToolStripMenuItem("Set Selected Laptop Speaker as Windows Default", null, (s, e) => ForceRestoreLaptopDefault());
            var exitItem = new ToolStripMenuItem("Stop && Exit", null, (s, e) => ExitCleanly());
            trayMenu.Items.Add(_trayToggleItem);
            trayMenu.Items.Add(openItem);
            trayMenu.Items.Add(restoreDefaultItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(exitItem);

            _trayIcon = new NotifyIcon
            {
                Icon = LoadAppIcon(SystemInformation.SmallIconSize),
                Text = "DualSync Audio — Surround Sound",
                ContextMenuStrip = trayMenu,
                Visible = true
            };
            _trayIcon.DoubleClick += (s, e) => RestoreFromTray();

            _deviceRefreshDebounce = new Timer { Interval = 450 };
            _deviceRefreshDebounce.Tick += (s, e) =>
            {
                _deviceRefreshDebounce.Stop();
                if (!_engine.IsRunning) RefreshDeviceLists();
            };

            _flipDebounce = new Timer { Interval = 180 };
            _flipDebounce.Tick += (s, e) =>
            {
                _flipDebounce.Stop();
                _engine.FlipDirectionIfNeeded(_trkDelay.Value);
            };

            ResumeLayout(false);
            PerformLayout();
        }

        private static GroupBox CreateCard(string title)
        {
            return new GroupBox
            {
                Text = title,
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(14, 0, 14, 8),
                Padding = new Padding(8, 6, 8, 8),
                BackColor = Color.White,
                ForeColor = Color.FromArgb(40, 50, 68),
                Font = new Font("Segoe UI", 9f, FontStyle.Bold)
            };
        }

        private static Button CreateSmallBtn(string text)
        {
            return new Button
            {
                Text = text,
                AutoSize = false,
                Size = new Size(46, 28),
                Margin = new Padding(2, 0, 2, 0),
                Font = new Font("Segoe UI", 8.25f),
                FlatStyle = FlatStyle.System
            };
        }

        private void HookEngineEvents()
        {
            _engine.StatusChanged += snap =>
            {
                if (!IsHandleCreated || IsDisposed) return;
                try
                {
                    BeginInvoke(new Action(() => ApplyStatusSnapshot(snap)));
                }
                catch
                {
                }
            };

            _engine.DevicesChanged += () =>
            {
                if (!IsHandleCreated || IsDisposed) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        _deviceRefreshDebounce.Stop();
                        _deviceRefreshDebounce.Start();
                    }));
                }
                catch
                {
                }
            };
        }

        private void LoadSettingsIntoUi()
        {
            _updatingUi = true;
            try
            {
                int delay = Math.Max(_trkDelay.Minimum, Math.Min(_trkDelay.Maximum, _settings.SignedDelayMs));
                _trkDelay.Value = delay;
                UpdateDelayReadoutLabels(delay);
                _engine.SignedDelayMs = delay;

                int gain = Math.Max(_trkLaptopGain.Minimum, Math.Min(_trkLaptopGain.Maximum, _settings.LaptopGainPercent));
                _trkLaptopGain.Value = gain;
                _lblLaptopGainVal.Text = gain + "%";
                _engine.LaptopGainPercent = gain;

                _chkAutoDefault.Checked = _settings.AutoSetDefault;
                _chkMinimizeToTray.Checked = _settings.MinimizeToTray;
            }
            finally
            {
                _updatingUi = false;
            }
        }

        private void UpdateDelayReadoutLabels(int val)
        {
            if (val > 0)
            {
                _lblDelayValue.Text = "+" + val + " ms";
                _lblDelayValue.ForeColor = Color.FromArgb(20, 86, 175);
                _lblDelayDirection.Text = "Delaying Laptop speaker (use + if Bluetooth lags behind)";
            }
            else if (val < 0)
            {
                _lblDelayValue.Text = val + " ms";
                _lblDelayValue.ForeColor = Color.FromArgb(147, 51, 234);
                _lblDelayDirection.Text = "Delaying Bluetooth speaker by " + Math.Abs(val) + " ms (Laptop was slower)";
            }
            else
            {
                _lblDelayValue.Text = "0 ms";
                _lblDelayValue.ForeColor = Color.FromArgb(21, 128, 61);
                _lblDelayDirection.Text = "Minimum delay (drag left < 0 if Laptop still lags behind Bluetooth)";
            }
        }

        private void RefreshDeviceLists()
        {
            if (_engine.IsRunning) return;

            List<AudioDeviceInfo> devices = AudioSyncEngine.GetActiveRenderDevices();
            var prevBt = _cmbBluetooth.SelectedItem as AudioDeviceInfo;
            var prevLap = _cmbLaptop.SelectedItem as AudioDeviceInfo;
            string prevBtId = prevBt != null ? prevBt.Id : null;
            string prevLapId = prevLap != null ? prevLap.Id : null;

            _updatingUi = true;
            try
            {
                _cmbBluetooth.Items.Clear();
                _cmbLaptop.Items.Clear();

                foreach (AudioDeviceInfo d in devices)
                {
                    _cmbBluetooth.Items.Add(d);
                    _cmbLaptop.Items.Add(d);
                }

                int btIdx = FindDeviceIndex(devices, prevBtId, _settings.PreferredBluetoothName, d => d.IsBluetooth && !d.IsHandsFree);
                if (btIdx < 0) btIdx = FindDeviceIndex(devices, null, null, d => d.IsBluetooth);
                if (btIdx < 0 && devices.Count > 0) btIdx = 0;
                if (btIdx >= 0) _cmbBluetooth.SelectedIndex = btIdx;

                int lapIdx = FindDeviceIndex(devices, prevLapId, _settings.PreferredLaptopName,
                    d => !d.IsBluetooth && d.FriendlyName.IndexOf("Speaker", StringComparison.OrdinalIgnoreCase) >= 0);
                if (lapIdx < 0) lapIdx = FindDeviceIndex(devices, null, null, d => !d.IsBluetooth);
                if (lapIdx < 0 && devices.Count > 1)
                {
                    lapIdx = (btIdx == 0) ? 1 : 0;
                }
                else if (lapIdx == btIdx && devices.Count > 1)
                {
                    lapIdx = (btIdx == 0) ? 1 : 0;
                }
                if (lapIdx >= 0) _cmbLaptop.SelectedIndex = lapIdx;
            }
            finally
            {
                _updatingUi = false;
            }

            UpdateSourceDiagnostics(devices);
            RefreshBluetoothVolumeSlider();
        }

        private static int FindDeviceIndex(
            List<AudioDeviceInfo> devices,
            string idMatch,
            string nameMatch,
            Predicate<AudioDeviceInfo> fallbackPredicate)
        {
            if (!string.IsNullOrEmpty(idMatch))
            {
                for (int i = 0; i < devices.Count; i++)
                {
                    if (string.Equals(devices[i].Id, idMatch, StringComparison.OrdinalIgnoreCase))
                        return i;
                }
            }
            if (!string.IsNullOrEmpty(nameMatch))
            {
                for (int i = 0; i < devices.Count; i++)
                {
                    if (string.Equals(devices[i].FriendlyName, nameMatch, StringComparison.OrdinalIgnoreCase))
                        return i;
                }
            }
            if (fallbackPredicate != null)
            {
                for (int i = 0; i < devices.Count; i++)
                {
                    if (fallbackPredicate(devices[i]))
                        return i;
                }
            }
            return -1;
        }

        private void OnBluetoothSelectionChanged()
        {
            SavePreferredNames();
            UpdateSourceDiagnostics(null);
            RefreshBluetoothVolumeSlider();
        }

        private void SavePreferredNames()
        {
            if (_updatingUi) return;
            var bt = _cmbBluetooth.SelectedItem as AudioDeviceInfo;
            var lap = _cmbLaptop.SelectedItem as AudioDeviceInfo;
            if (bt != null) _settings.PreferredBluetoothName = bt.FriendlyName;
            if (lap != null) _settings.PreferredLaptopName = lap.FriendlyName;
            _settings.AutoSetDefault = _chkAutoDefault.Checked;
            SettingsStore.Save(_settings);
        }

        private void UpdateSourceDiagnostics(List<AudioDeviceInfo> latestDevices)
        {
            var bt = _cmbBluetooth.SelectedItem as AudioDeviceInfo;
            bool anyStereoBt = false;
            if (latestDevices != null)
            {
                foreach (var d in latestDevices)
                {
                    if (d.IsBluetooth && !d.IsHandsFree)
                    {
                        anyStereoBt = true;
                        break;
                    }
                }
            }
            else
            {
                foreach (object item in _cmbBluetooth.Items)
                {
                    var d = item as AudioDeviceInfo;
                    if (d != null && d.IsBluetooth && !d.IsHandsFree)
                    {
                        anyStereoBt = true;
                        break;
                    }
                }
            }

            if (bt != null && bt.IsHandsFree)
            {
                _lblWarning.Text = "Warning: Hands-Free profile selected (low quality mono). Pick the 'Headphones' Stereo device instead.";
                _lblWarning.Visible = true;
            }
            else if (!anyStereoBt)
            {
                _lblWarning.Text = "No active Bluetooth Stereo speaker detected. Turn on & connect your Bluetooth speaker, then click Refresh.";
                _lblWarning.Visible = true;
            }
            else
            {
                _lblWarning.Visible = false;
            }
        }

        private void RefreshBluetoothVolumeSlider()
        {
            var bt = _cmbBluetooth.SelectedItem as AudioDeviceInfo;
            int pct;
            if (bt != null && AudioSyncEngine.TryGetDeviceVolumePercent(bt.Id, out pct))
            {
                _updatingUi = true;
                try
                {
                    _trkBtVol.Enabled = true;
                    _trkBtVol.Value = pct;
                    _lblBtVolVal.Text = pct + "%";
                }
                finally
                {
                    _updatingUi = false;
                }
            }
            else
            {
                _trkBtVol.Enabled = false;
                _lblBtVolVal.Text = "--%";
            }
        }

        private void OnDelaySliderChanged()
        {
            int val = _trkDelay.Value;
            UpdateDelayReadoutLabels(val);
            _engine.SignedDelayMs = val;

            if (!_updatingUi)
            {
                _settings.SignedDelayMs = val;
                SettingsStore.Save(_settings);

                if (_engine.NeedsDirectionFlip(val))
                {
                    _flipDebounce.Stop();
                    _flipDebounce.Start();
                }
            }
        }

        private void NudgeDelay(int delta)
        {
            int next = Math.Max(_trkDelay.Minimum, Math.Min(_trkDelay.Maximum, _trkDelay.Value + delta));
            SetDelayImmediate(next);
        }

        private void SetDelayImmediate(int next)
        {
            _flipDebounce.Stop();
            _trkDelay.Value = next;
            if (_engine.NeedsDirectionFlip(next))
            {
                _engine.FlipDirectionIfNeeded(next);
            }
        }

        private void OnLaptopGainChanged()
        {
            int val = _trkLaptopGain.Value;
            _lblLaptopGainVal.Text = val + "%";
            _engine.LaptopGainPercent = val;
            if (!_updatingUi)
            {
                _settings.LaptopGainPercent = val;
                SettingsStore.Save(_settings);
            }
        }

        private void OnBluetoothVolumeChanged()
        {
            if (_updatingUi) return;
            var bt = _cmbBluetooth.SelectedItem as AudioDeviceInfo;
            if (bt != null)
            {
                int val = _trkBtVol.Value;
                _lblBtVolVal.Text = val + "%";
                AudioSyncEngine.TrySetDeviceVolumePercent(bt.Id, val);
            }
        }

        private void ToggleStartStop()
        {
            if (_engine.IsRunning)
            {
                _flipDebounce.Stop();
                _engine.TestClickEnabled = false;
                _engine.Stop();
                SetRunningUiState(false);
                RefreshDeviceLists();
                return;
            }

            var bt = _cmbBluetooth.SelectedItem as AudioDeviceInfo;
            var lap = _cmbLaptop.SelectedItem as AudioDeviceInfo;
            if (bt == null || lap == null)
            {
                MessageBox.Show(this, "Please select both a Bluetooth speaker and a Laptop speaker.", "DualSync Audio",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (string.Equals(bt.Id, lap.Id, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "Bluetooth speaker and Laptop speaker cannot be the same device.", "DualSync Audio",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SavePreferredNames();

            try
            {
                _engine.SignedDelayMs = _trkDelay.Value;
                _engine.Start(bt.Id, lap.Id, _chkAutoDefault.Checked);
                SetRunningUiState(true);
            }
            catch (Exception ex)
            {
                SetRunningUiState(false);
                MessageBox.Show(this, ex.Message, "Could Not Start Sync", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ToggleTestClick()
        {
            if (!_engine.IsRunning) return;
            bool next = !_engine.TestClickEnabled;
            _engine.TestClickEnabled = next;
            _btnTestClick.Text = next ? "Test Sync Click: ON" : "Test Sync Click: OFF";
        }

        private void SetRunningUiState(bool running)
        {
            _cmbBluetooth.Enabled = !running;
            _cmbLaptop.Enabled = !running;
            _btnRefresh.Enabled = !running;
            _chkAutoDefault.Enabled = !running;
            _btnTestClick.Enabled = running;

            if (!running)
            {
                _btnTestClick.Text = "Test Sync Click: OFF";
                _btnStartStop.Text = "Start Sync";
                _btnStartStop.BackColor = Color.FromArgb(22, 119, 255);
                _trayToggleItem.Text = "Start Sync";
                _meterFill.Width = 0;
            }
            else
            {
                _btnStartStop.Text = "Stop Sync";
                _btnStartStop.BackColor = Color.FromArgb(217, 56, 56);
                _trayToggleItem.Text = "Stop Sync";
            }
        }

        private void ApplyStatusSnapshot(SyncStatusSnapshot snap)
        {
            if (!snap.IsRunning && _btnStartStop.Text == "Stop Sync")
            {
                SetRunningUiState(false);
                RefreshDeviceLists();
            }

            _lblStatus.Text = snap.StatusText;
            _lblStatus.ForeColor = snap.IsError
                ? Color.FromArgb(185, 28, 28)
                : (snap.IsRunning ? Color.FromArgb(21, 128, 61) : Color.FromArgb(55, 65, 81));

            if (snap.IsRunning)
            {
                int absTarget = Math.Abs(snap.SignedDelayMs);
                _lblTelemetry.Text = string.Format(
                    "Mode: {0} | Buffer: {1:0.0} ms (Target: {2} ms) | Clock: {3:0.0000}x | Out: {4} Hz",
                    snap.DelayingBluetooth ? "Delay BT" : "Delay Laptop",
                    snap.BufferedMs,
                    absTarget,
                    snap.DriftRate,
                    snap.SampleRate);

                int meterW = (int)Math.Round(Math.Min(1.0, snap.PeakLevel * 1.6) * _meterBg.Width);
                _meterFill.Width = Math.Max(0, Math.Min(_meterBg.Width, meterW));
            }
            else
            {
                _lblTelemetry.Text = "Buffer: -- ms | Ready";
                _meterFill.Width = 0;
            }
        }

        private Rectangle GetBoundsInForm(Control ctrl)
        {
            int x = ctrl.Left;
            int y = ctrl.Top;
            Control p = ctrl.Parent;
            while (p != null && p != this)
            {
                x += p.Left;
                y += p.Top;
                p = p.Parent;
            }
            return new Rectangle(x, y, ctrl.Width, ctrl.Height);
        }

        internal string VerifyLayoutForTest()
        {
            IntPtr h = Handle;
            PerformLayout();
            float dpiX;
            using (Graphics g = Graphics.FromHwnd(h))
            {
                dpiX = g.DpiX;
            }

            Rectangle delayRect = GetBoundsInForm(_lblDelayValue);
            Rectangle dirRect = GetBoundsInForm(_lblDelayDirection);
            Rectangle minus10Rect = GetBoundsInForm(_btnMinus10);
            Rectangle plus10Rect = GetBoundsInForm(_btnPlus10);
            Rectangle btValRect = GetBoundsInForm(_lblBtVolVal);
            Rectangle telRect = GetBoundsInForm(_lblTelemetry);

            bool ok =
                delayRect.Width > 20 &&
                delayRect.Right <= minus10Rect.Left &&
                dirRect.Top >= delayRect.Bottom &&
                dirRect.Right <= ClientSize.Width &&
                plus10Rect.Right <= ClientSize.Width &&
                btValRect.Right <= ClientSize.Width &&
                telRect.Bottom <= ClientSize.Height;

            return string.Format(
                "MainForm UI init: {0} | DPI={1:0} ({2:0}%) | Client={3}x{4} | Delay={5} | Minus10={6} | Plus10={7} | TelBottom={8}",
                ok ? "OK" : "OVERFLOW",
                dpiX,
                dpiX * 100.0f / 96.0f,
                ClientSize.Width,
                ClientSize.Height,
                delayRect,
                minus10Rect,
                plus10Rect,
                telRect.Bottom);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized && _chkMinimizeToTray.Checked)
            {
                Hide();
                if (!_shownTrayTip && _engine.IsRunning)
                {
                    _shownTrayTip = true;
                    _trayIcon.ShowBalloonTip(2000, "DualSync Audio", "Syncing in the background. Right-click the tray icon to stop or exit.", ToolTipIcon.Info);
                }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowClose && _chkMinimizeToTray.Checked && _engine.IsRunning && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                WindowState = FormWindowState.Minimized;
                Hide();
                if (!_shownTrayTip)
                {
                    _shownTrayTip = true;
                    _trayIcon.ShowBalloonTip(2000, "DualSync Audio", "Syncing in the background. Right-click the tray icon to stop or exit.", ToolTipIcon.Info);
                }
                return;
            }

            _flipDebounce.Stop();
            _deviceRefreshDebounce.Stop();
            _engine.Stop();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            base.OnFormClosing(e);
        }

        private void ForceRestoreLaptopDefault()
        {
            if (_engine.IsRunning)
            {
                _engine.Stop();
                SetRunningUiState(false);
            }
            var lap = _cmbLaptop.SelectedItem as AudioDeviceInfo;
            if (lap != null)
            {
                AudioSyncEngine.SetSystemDefaultPlayback(lap.Id);
                RefreshDeviceLists();
            }
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private void ExitCleanly()
        {
            _allowClose = true;
            _engine.Stop();
            Close();
        }

        private static Icon LoadAppIcon(Size targetSize)
        {
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("DualSyncAudio.app.ico"))
                {
                    if (s != null)
                    {
                        return new Icon(s, targetSize);
                    }
                }
            }
            catch
            {
            }
            return CreateFallbackIcon();
        }

        private static Icon CreateFallbackIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var bgBrush = new SolidBrush(Color.FromArgb(22, 119, 255)))
                {
                    g.FillEllipse(bgBrush, 1, 1, 30, 30);
                }
                using (var pen = new Pen(Color.White, 2.4f))
                {
                    g.DrawArc(pen, 7, 8, 10, 16, 120, 120);
                    g.DrawArc(pen, 15, 8, 10, 16, 300, 120);
                    g.DrawLine(pen, 16, 9, 16, 23);
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }
    }
}
