using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BalooAutoShutdown
{
    public sealed class MainForm : Form
    {
        // In high contrast every text colour becomes the theme's; meaning is always in the words too
        private static Color Green { get { return HighContrast ? SystemColors.WindowText : Color.FromArgb(22, 128, 61); } }
        private static Color Amber { get { return HighContrast ? SystemColors.WindowText : Color.FromArgb(180, 110, 0); } }
        private static Color Red { get { return HighContrast ? SystemColors.WindowText : Color.FromArgb(190, 30, 45); } }
        private static Color Muted { get { return HighContrast ? SystemColors.GrayText : Color.FromArgb(95, 99, 104); } }
        private static readonly Color Accent = Color.FromArgb(0, 103, 192);
        private static readonly Color Surface = Color.FromArgb(243, 243, 243);
        private static readonly Color Ink = Color.FromArgb(32, 32, 32);
        // Windows high contrast: use only system colours, so the user's theme wins
        private static bool HighContrast { get { return SystemInformation.HighContrast; } }

        private readonly string _configPath = AppConfig.DefaultPath;
        private AppConfig _saved;          // what is in config.ini
        private string _appliedTaskName;   // task the PC runs now; a rename removes it only after a successful apply
        private Logger _log;
        private bool _dirty;
        private bool _loading;
        private bool _busy;

        // status card
        private Panel _statusBar;
        private Label _statusTitle, _statusDetail;

        // schedule
        private readonly CheckBox[] _dayOn = new CheckBox[7];
        private readonly DateTimePicker[] _dayTime = new DateTimePicker[7];
        // Simple schedule view: one time + 7 day toggles, written into _dayOn/_dayTime
        private readonly CheckBox[] _simpleDay = new CheckBox[7];
        private DateTimePicker _simpleTime;
        private Control _simplePanel, _daysGrid;
        private LinkLabel _modeLink;
        private bool _perDay;
        private ComboBox _action;
        private CheckBox _pause;
        private DateTimePicker _pauseDate;
        private CheckBox _battery;
        private LinkLabel _skipNext, _resume;
        private NumericUpDown _delay;
        private TextBox _message, _taskName;

        // network + time
        private ComboBox _wifi, _tz;
        private Button _wifiRefresh, _xmlBrowse, _wifiExport;
        private TextBox _xml, _server;
        private Label _wifiNow;
        private CheckBox _sync;

        // power
        private CheckBox _pSleep, _pDisplay, _pHigh, _pModern;

        // demo laptop
        private CheckBox _dDisable, _dQuiet, _dBright, _dNoSignIn;
        private TextBox _dMatch, _dKeep;
        private ListView _dList;
        private Button _dScan, _dTick, _dOff, _dOn;
        private Label _dNote;
        private TabPage _demoTab;
        private bool _demoScanned;

        // advanced
        private NumericUpDown _syncRetries, _wifiRetries, _wifiWait, _keepLogs;
        private TextBox _logsFolder;
        private CheckBox _sound, _debugLog;

        private TabControl _tabs;
        private TabPage _logTab, _historyTab;
        private ListView _histDays, _histEvents;
        private Button _histRefresh;
        private Label _histNote;
        private bool _histLoaded;
        private RichTextBox _logBox;
        private Button _apply, _save, _test, _more;
        private Label _footer;
        private ListBox _menu;

        public MainForm()
        {
            Text = Program.AppName + " " + Program.Version;
            Font = new Font("Segoe UI", 9.75f);
            // Sizes below are written for 100% scaling and multiplied by S().
            // (WinForms' own AutoScale did nothing here, so on 125-150% laptops
            // text grew but boxes didn't, and got cut off.)
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            FitToScreen();
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            BuildUi();
            Load += OnLoad;
            FormClosing += OnClosing;
        }

        // =====================================================================
        // Screen size
        // =====================================================================

        private static float _scale;

        /// <summary>Pixels at this screen's scaling (100% = 96 dpi).</summary>
        private static int S(int px)
        {
            if (_scale <= 0)
            {
                using (var g = Graphics.FromHwnd(IntPtr.Zero)) _scale = g.DpiX / 96f;
                if (_scale < 1) _scale = 1;
            }
            return (int)Math.Round(px * _scale);
        }

        private void FitToScreen()
        {
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int w = Math.Min(S(900), (int)(wa.Width * 0.95));
            int h = Math.Min(S(720), (int)(wa.Height * 0.95));
            Size = new Size(w, h);
            MinimumSize = new Size(Math.Min(S(640), wa.Width), Math.Min(S(480), wa.Height));
            // Very small screens: start maximised so nothing is off-screen
            if (wa.Height < S(600) || wa.Width < S(760)) WindowState = FormWindowState.Maximized;
        }

        // =====================================================================
        // UI construction
        // =====================================================================

        private void BuildUi()
        {
            if (!HighContrast) BackColor = Surface;
            // Left: page menu. Right: status strip over the selected page. Bottom: one bar.
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Margin = new Padding(0) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(176)));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);

            Control card = BuildStatusCard();
            card.Margin = new Padding(S(12), S(12), S(12), 0);
            root.Controls.Add(card, 1, 0);

            // The TabControl stays (so every "show the log" line still works); only its headers are hidden
            _tabs = new TabControl
            {
                Dock = DockStyle.Fill, Margin = new Padding(S(12), S(8), S(12), 0),
                Appearance = TabAppearance.FlatButtons, ItemSize = new Size(0, 1), SizeMode = TabSizeMode.Fixed,
                TabStop = false   // its headers are hidden; the side menu is the way to switch pages
            };
            _tabs.TabPages.Add(BuildScheduleTab());
            _tabs.TabPages.Add(BuildNetworkTab());
            _tabs.TabPages.Add(BuildPowerTab());
            _demoTab = BuildDemoTab();
            _tabs.TabPages.Add(_demoTab);
            _tabs.TabPages.Add(BuildAdvancedTab());
            _historyTab = BuildHistoryTab();
            _tabs.TabPages.Add(_historyTab);
            _logTab = BuildLogTab();
            _tabs.TabPages.Add(_logTab);
            if (!HighContrast)
                foreach (TabPage p in _tabs.TabPages) { p.UseVisualStyleBackColor = false; p.BackColor = Color.White; }
            _tabs.SelectedIndexChanged += async (s, e) =>
            {
                _menu.SelectedIndex = _tabs.SelectedIndex;
                if (_tabs.SelectedTab == _historyTab && !_histLoaded) await LoadHistoryAsync();
                if (_tabs.SelectedTab == _demoTab && !_demoScanned) await ScanStartupAsync();
            };
            root.Controls.Add(_tabs, 1, 1);

            _menu = BuildMenu();
            _menu.TabIndex = 0;   // Tab from the menu goes into the page just picked
            root.Controls.Add(_menu, 0, 0);
            root.SetRowSpan(_menu, 2);

            Control bar = BuildButtons();
            root.Controls.Add(bar, 0, 2);
            root.SetColumnSpan(bar, 2);
            StyleButtons(this);
            Flat(_apply, true);
        }

        // Button letters need Alt: WinForms otherwise fires them on a plain key when a button
        // or checkbox has focus, so "S" on a day toggle would run Save & apply
        protected override bool ProcessDialogChar(char charCode)
        {
            return (ModifierKeys & Keys.Alt) == Keys.Alt && base.ProcessDialogChar(charCode);
        }

        // Ctrl+S save & apply, F5 refresh, Ctrl+1..7 pages (menu order)
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.S)) { _ = ApplyAsync(); return true; }
            if (keyData == Keys.F5)
            {
                if (!_busy)
                {
                    _ = RefreshStatusAsync();
                    if (_tabs.SelectedTab == _historyTab) _ = LoadHistoryAsync();
                    else _ = RefreshWifiAsync(false);
                }
                return true;
            }
            int n = keyData - (Keys.Control | Keys.D1);
            if (n >= 0 && n < 7) { ShowPage(n); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private ListBox BuildMenu()
        {
            var m = new ListBox
            {
                Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = S(36), IntegralHeight = false,
                BorderStyle = BorderStyle.None, Margin = new Padding(S(8), S(12), 0, 0), AccessibleName = "Pages"
            };
            if (!HighContrast) m.BackColor = Surface;
            foreach (TabPage p in _tabs.TabPages) m.Items.Add(p.Text);
            m.SelectedIndex = 0;
            m.SelectedIndexChanged += (s, e) => ShowPage(m.SelectedIndex);
            m.DrawItem += (s, e) =>
            {
                if (e.Index < 0) return;
                bool sel = (e.State & DrawItemState.Selected) != 0;
                Color back = HighContrast ? (sel ? SystemColors.Highlight : SystemColors.Window) : (sel ? Color.FromArgb(224, 236, 249) : m.BackColor);
                Color fore = HighContrast ? (sel ? SystemColors.HighlightText : SystemColors.WindowText) : (sel ? Accent : Ink);
                using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, e.Bounds);
                if (sel && !HighContrast)
                    using (var a = new SolidBrush(Accent)) e.Graphics.FillRectangle(a, e.Bounds.X, e.Bounds.Y + S(8), S(4), e.Bounds.Height - S(16));
                var r = new Rectangle(e.Bounds.X + S(14), e.Bounds.Y, e.Bounds.Width - S(14), e.Bounds.Height);
                // Default flags keep "&&" -> "&", as on the old tabs
                TextRenderer.DrawText(e.Graphics, (string)m.Items[e.Index], sel ? BoldOf(m.Font) : m.Font, r, fore,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                if ((e.State & DrawItemState.Focus) != 0) e.DrawFocusRectangle();   // keyboard users see where they are
            };
            return m;
        }

        private void ShowPage(int index)
        {
            if (index >= 0 && index < _tabs.TabCount && _tabs.SelectedIndex != index) _tabs.SelectedIndex = index;
        }

        // Flat, roomier buttons everywhere; system buttons in high contrast
        private static void Flat(Button b, bool primary)
        {
            b.MinimumSize = new Size(0, S(32));
            if (HighContrast) { b.FlatStyle = FlatStyle.System; return; }
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            b.BackColor = primary ? Accent : Color.White;
            b.ForeColor = primary ? Color.White : Ink;
            b.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(200, 200, 200);
            b.FlatAppearance.BorderSize = 1;
        }

        private static void StyleButtons(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                var b = c as Button;
                if (b != null) Flat(b, false);
                StyleButtons(c);
            }
        }

        private Control BuildStatusCard()
        {
            var card = new TableLayoutPanel
            {
                Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, BackColor = HighContrast ? SystemColors.Window : Color.White,
                Margin = new Padding(0), Padding = new Padding(0, 0, S(12), 0)
            };
            card.ColumnCount = 3;
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(6)));
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            card.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _statusBar = new Panel { Dock = DockStyle.Fill, BackColor = Muted, Margin = new Padding(0) };
            var text = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(S(10), S(8), 0, S(8)), WrapContents = false };
            // UseMnemonic off: status text contains "Save & apply", and a single & would vanish
            _statusTitle = new Label { AutoSize = true, Font = new Font("Segoe UI Semibold", 12f), Text = "Checking...", UseMnemonic = false };
            _statusDetail = new Label { AutoSize = true, ForeColor = Muted, Text = " ", MaximumSize = new Size(S(600), 0), UseMnemonic = false };
            text.Controls.Add(_statusTitle);
            text.Controls.Add(_statusDetail);
            card.Controls.Add(_statusBar, 0, 0);
            card.Controls.Add(text, 1, 0);

            var links = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Anchor = AnchorStyles.Right, Padding = new Padding(0, S(8), 0, S(4)), WrapContents = false };
            _skipNext = new LinkLabel { Text = "Skip the next shutdown", AutoSize = true, Margin = new Padding(3, 3, 3, 6) };
            _skipNext.LinkClicked += async (s, e) => await SkipNextAsync();
            _resume = new LinkLabel { Text = "Resume shutdowns now", AutoSize = true, Visible = false };
            _resume.LinkClicked += async (s, e) => await ResumeAsync();
            links.Controls.Add(_skipNext);
            links.Controls.Add(_resume);
            card.Controls.Add(links, 2, 0);
            card.SizeChanged += (s, e) =>
            {
                int w = Math.Max(S(200), card.ClientSize.Width - links.Width - S(40));
                _statusDetail.MaximumSize = new Size(w, 0);
                _statusTitle.MaximumSize = new Size(w, 0);
            };
            return card;
        }

        private TabPage BuildScheduleTab()
        {
            TableLayoutPanel g = Grid();

            // One row per day: [x] Monday  [21:20]
            var days = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Margin = new Padding(0) };
            for (int d = 0; d < 7; d++)
            {
                int day = d;
                _dayOn[d] = new CheckBox { Text = AppConfig.DayNames[d], AutoSize = true, Margin = new Padding(0, 5, 12, 2) };
                _dayTime[d] = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true, Width = S(80), Margin = new Padding(0, 2, 8, 2),
                                                   AccessibleName = AppConfig.DayNames[d] + " time" };
                _dayOn[d].CheckedChanged += (s, e) => _dayTime[day].Enabled = _dayOn[day].Checked;
                days.Controls.Add(_dayOn[d], 0, d);
                days.Controls.Add(_dayTime[d], 1, d);
            }
            var copy = new LinkLabel { Text = "Use Monday's time for all days", AutoSize = true, Margin = new Padding(0, 5, 0, 0) };
            copy.LinkClicked += (s, e) => { for (int d = 1; d < 7; d++) _dayTime[d].Value = _dayTime[0].Value; };
            days.Controls.Add(copy, 2, 0);
            _daysGrid = days;

            var simple = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0) };
            _simpleTime = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true, Width = S(80),
                                               Margin = new Padding(0, 2, S(12), 2), AccessibleName = "Shutdown time" };
            _simpleTime.ValueChanged += (s, e) => SyncSimpleToDays();
            simple.Controls.Add(_simpleTime);
            for (int d = 0; d < 7; d++)
            {
                var t = new CheckBox
                {
                    Text = AppConfig.DayShort[d], Appearance = Appearance.Button, TextAlign = ContentAlignment.MiddleCenter,
                    Size = new Size(S(44), S(30)), Margin = new Padding(0, 0, S(4), 0), AccessibleName = AppConfig.DayNames[d]
                };
                if (HighContrast) t.FlatStyle = FlatStyle.System;
                else
                {
                    t.FlatStyle = FlatStyle.Flat;
                    t.BackColor = Color.White;
                    t.FlatAppearance.BorderColor = Color.FromArgb(200, 200, 200);
                    t.FlatAppearance.CheckedBackColor = Color.FromArgb(204, 225, 245);
                }
                t.CheckedChanged += (s, e) => SyncSimpleToDays();
                _simpleDay[d] = t;
                simple.Controls.Add(t);
            }
            _simplePanel = simple;

            _modeLink = new LinkLabel { AutoSize = true, Margin = new Padding(0, S(6), 0, 0) };
            _modeLink.LinkClicked += (s, e) => ToggleScheduleMode();
            var sched = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
            sched.Controls.AddRange(new[] { simple, days, (Control)_modeLink });
            Row(g, "Shut down on", sched, null, "Days that are off have no shutdown. 24-hour time.");

            _action = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = S(200) };
            _action.Items.AddRange(new object[] { "Shut down", "Restart" });
            Row(g, "Action", _action, null, "Restart is useful for PCs that must stay on but should restart nightly (e.g. to finish updates).");

            var pauseRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            _pause = new CheckBox { Text = "No shutdowns until", AutoSize = true, Margin = new Padding(0, 5, 6, 0) };
            _pauseDate = new DateTimePicker { Format = DateTimePickerFormat.Long, Width = S(220), Enabled = false };
            _pause.CheckedChanged += (s, e) => _pauseDate.Enabled = _pause.Checked;
            pauseRow.Controls.Add(_pause);
            pauseRow.Controls.Add(_pauseDate);
            Row(g, "Pause", pauseRow, null, "For holidays, stocktake or late events. Shutdowns start again on that date.");

            _delay = Num(0, 600, 70);
            Row(g, "Warning before shutdown", WithSuffix(_delay, "seconds"), null, "The user sees a countdown with the message below. 0 = no warning.");
            _message = new TextBox { Dock = DockStyle.Fill };
            Row(g, "Warning message", _message);
            _battery = new CheckBox { Text = "Don't shut down a laptop that is running on battery", AutoSize = true };
            Row(g, "", _battery);
            _taskName = new TextBox { Width = S(260) };
            Row(g, "Task name", _taskName, null, "Name shown in Windows Task Scheduler.");
            return Page("Schedule", g);
        }

        private void SetScheduleMode(bool perDay)
        {
            _perDay = perDay;
            _simplePanel.Visible = !perDay;
            _daysGrid.Visible = perDay;
            _modeLink.Text = perDay ? "Same time every day" : "Different time per day";
        }

        /// <summary>Simple view -> the per-day controls that ReadConfig() reads.</summary>
        private void SyncSimpleToDays()
        {
            if (_loading || _perDay) return;
            for (int d = 0; d < 7; d++)
            {
                _dayOn[d].Checked = _simpleDay[d].Checked;
                _dayTime[d].Value = _simpleTime.Value;
            }
        }

        /// <summary>Per-day controls -> simple view: first ticked day's time (or Monday's).</summary>
        private void FillSimpleFromDays()
        {
            int first = Array.FindIndex(_dayOn, c => c.Checked);
            bool was = _loading;
            _loading = true;   // don't write back half-filled values
            _simpleTime.Value = _dayTime[first >= 0 ? first : 0].Value;
            for (int d = 0; d < 7; d++) _simpleDay[d].Checked = _dayOn[d].Checked;
            _loading = was;
        }

        private void ToggleScheduleMode()
        {
            if (!_perDay) { SetScheduleMode(true); return; }
            string[] times = Enumerable.Range(0, 7).Select(d => _dayOn[d].Checked ? _dayTime[d].Value.ToString("HH:mm", CultureInfo.InvariantCulture) : "").ToArray();
            FillSimpleFromDays();
            if (AppConfig.CommonTime(times) == null &&
                MessageBox.Show(this, "The days have different times.\r\n\r\nUse " + _simpleTime.Value.ToString("HH:mm", CultureInfo.InvariantCulture)
                                      + " for all ticked days?", Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            SetScheduleMode(false);
            SyncSimpleToDays();
        }

        private TabPage BuildNetworkTab()
        {
            TableLayoutPanel g = Grid();
            Section(g, "WiFi");
            _wifi = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Dock = DockStyle.Fill };
            _wifiRefresh = new Button { Text = "Scan", AutoSize = true };
            _wifiRefresh.Click += async (s, e) => await RefreshWifiAsync(true);
            Row(g, "WiFi network", _wifi, _wifiRefresh, "Leave blank to skip WiFi. Pick from the list or type the name.");
            _wifiNow = new Label { AutoSize = true, ForeColor = Muted, Text = "Checking..." };
            Row(g, "Connected now", _wifiNow);
            _xml = new TextBox { Dock = DockStyle.Fill };
            _xmlBrowse = new Button { Text = "Browse...", AutoSize = true };
            _xmlBrowse.Click += (s, e) => BrowseXml();
            _wifiExport = new Button { Text = "Save from this PC", AutoSize = true };
            _wifiExport.Click += (s, e) => ExportWifiProfile();
            var xmlButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            xmlButtons.Controls.Add(_xmlBrowse);
            xmlButtons.Controls.Add(_wifiExport);
            Row(g, "Profile file (optional)", _xml, xmlButtons, "WiFi profile to install on PCs that don't know the network yet.\r\n'Save from this PC' writes this PC's profile for the network above, password included.");

            Section(g, "Date and time");
            _tz = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            Row(g, "Timezone", _tz);
            _sync = new CheckBox { Text = "Sync the clock with a time server", AutoSize = true };
            Row(g, "", _sync);
            _server = new TextBox { Width = S(260) };
            Row(g, "Time server", _server, null, "Ignored on domain-joined PCs: they always use the domain's time source.");
            return Page("Network && Time", g);
        }

        private TabPage BuildPowerTab()
        {
            TableLayoutPanel g = Grid();
            var note = new Label { AutoSize = true, ForeColor = Muted, MaximumSize = new Size(S(620), 0),
                Text = "All off by default. Each option changes this PC's power settings, and stays changed if you remove the shutdown task." };
            g.Controls.Add(note, 0, g.RowCount);
            g.SetColumnSpan(note, 3);
            g.RowCount++;
            _pSleep = new CheckBox { Text = "Never sleep, and turn hibernate off (also turns off Fast Startup)", AutoSize = true };
            Row(g, "", _pSleep);
            _pDisplay = new CheckBox { Text = "Never turn the display off (demo screens)", AutoSize = true };
            Row(g, "", _pDisplay);
            _pHigh = new CheckBox { Text = "Use the High Performance power plan, if this PC has one", AutoSize = true };
            Row(g, "", _pHigh);
            _pModern = new CheckBox { Text = "Turn off Modern Standby (registry change, needs a restart)", AutoSize = true, ForeColor = Amber };
            Row(g, "", _pModern, null, "Skipped automatically on laptops whose firmware has no classic sleep, because they could no longer sleep at all.");
            return Page("Power", g);
        }

        private TabPage BuildDemoTab()
        {
            TableLayoutPanel g = Grid();
            Section(g, "Apps that start with Windows");
            _dDisable = new CheckBox { Text = "When applying, turn off the matching apps at startup, and their pop-ups", AutoSize = true };
            Row(g, "", _dDisable);
            _dMatch = new TextBox { Dock = DockStyle.Fill };
            Row(g, "Turn off names with", _dMatch, null, "Comma-separated. Matches startup apps, Store apps (e.g. Lenovo Vantage), vendor scheduled tasks and notifications.");
            _dKeep = new TextBox { Dock = DockStyle.Fill };
            Row(g, "But always keep", _dKeep, null, "Things a demo needs, e.g. Fn-key / hotkey utilities, audio and touchpad drivers.");

            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0) };
            _dScan = new Button { Text = "Scan this PC", AutoSize = true };
            _dScan.Click += async (s, e) => await ScanStartupAsync();
            _dTick = new Button { Text = "Tick matches", AutoSize = true };
            _dTick.Click += (s, e) => TickMatches();
            _dOff = new Button { Text = "Turn off ticked", AutoSize = true };
            _dOff.Click += async (s, e) => await SwitchTickedAsync(false);
            _dOn = new Button { Text = "Turn on ticked", AutoSize = true };
            _dOn.Click += async (s, e) => await SwitchTickedAsync(true);
            buttons.Controls.AddRange(new Control[] { _dScan, _dTick, _dOff, _dOn });
            Row(g, "", buttons);

            _dList = NewList(new[] { "Name", "Type", "Status", "Details" }, new[] { 200, 130, 70, 300 });
            _dList.CheckBoxes = true;
            _dList.Dock = DockStyle.None;
            Row(g, "On this PC", _dList);
            _dList.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _dList.Height = S(200);
            _dNote = new Label { AutoSize = true, ForeColor = Muted, MaximumSize = new Size(S(560), 0),
                Text = "Changes here happen straight away, like Task Manager's Startup tab, and can be undone with 'Turn on ticked'. "
                     + "To get rid of the McAfee trial completely, uninstall it (More > Open Apps)." };
            Row(g, "", _dNote);

            Section(g, "Other demo settings");
            _dQuiet = new CheckBox { Text = "Turn off Windows tips, suggestions, welcome and 'finish setting up' screens", AutoSize = true };
            Row(g, "", _dQuiet);
            _dBright = new CheckBox { Text = "Screen at full brightness, no auto-dimming (when plugged in)", AutoSize = true };
            Row(g, "", _dBright);
            _dNoSignIn = new CheckBox { Text = "Don't ask for a password when the laptop wakes up", AutoSize = true };
            Row(g, "", _dNoSignIn, null, "Anyone in the store can then use the laptop as the signed-in account after it wakes. "
                                         + "Only use it on demo accounts with nothing private on them.");
            var userNote = new Label { AutoSize = true, ForeColor = Muted, MaximumSize = new Size(S(560), 0), Margin = new Padding(3, 6, 3, 3),
                Text = "Tips, pop-ups and per-user startup apps are changed for the person signed in at the screen"
                       + " (even if the admin prompt used another account). Sign in as the demo account first." };
            Row(g, "", userNote);
            return Page("Demo laptop", g);
        }

        private TabPage BuildAdvancedTab()
        {
            TableLayoutPanel g = Grid();
            _wifiRetries = Num(1, 20, 60);
            Row(g, "WiFi connect attempts", _wifiRetries);
            _wifiWait = Num(1, 120, 60);
            Row(g, "Wait per WiFi attempt", WithSuffix(_wifiWait, "seconds"));
            _syncRetries = Num(1, 20, 60);
            Row(g, "Clock sync attempts", _syncRetries);
            _logsFolder = new TextBox { Width = S(260) };
            Row(g, "Logs folder", _logsFolder, null, "Relative to the app's folder, or a full path.");
            _keepLogs = Num(0, 3650, 70);
            Row(g, "Keep logs for", WithSuffix(_keepLogs, "days (0 = forever)"));
            _sound = new CheckBox { Text = "Play a sound when setup finishes", AutoSize = true };
            Row(g, "", _sound);
            _debugLog = new CheckBox { Text = "Full detail log, for troubleshooting", AutoSize = true };
            Row(g, "", _debugLog, null, "Adds the task's XML, WiFi networks in range, every startup item checked and more to the log, "
                                         + "and shows those details in the Activity log tab. Step times are always logged.");
            return Page("Advanced", g);
        }

        private TabPage BuildLogTab()
        {
            _logBox = new RichTextBox
            {
                Dock = DockStyle.Fill, ReadOnly = true, BackColor = HighContrast ? SystemColors.Window : Color.White, BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 9.5f), DetectUrls = false
            };
            var page = new TabPage("Activity log") { Padding = new Padding(8) };
            page.Controls.Add(_logBox);
            return page;
        }

        private Control BuildButtons()
        {
            // Main actions on the left; the rest under "More", so the row
            // fits on small laptop screens at 125-150% scaling
            // One bar: settings path on the left (shortened to fit), buttons on the right
            var bar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, S(10), 0, 0),
                Padding = new Padding(S(12), S(10), S(12), S(10)), BackColor = HighContrast ? SystemColors.Control : Color.White
            };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _footer = new Label { Dock = DockStyle.Fill, AutoSize = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false,
                                  ForeColor = Muted, Margin = new Padding(0, 0, S(12), 0) };

            var left = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, WrapContents = false, Margin = new Padding(0) };
            _apply = new Button { Text = "&Save && apply", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Padding = new Padding(10, 3, 10, 3) };
            _apply.Click += async (s, e) => await ApplyAsync();
            _save = new Button { Text = "Save &only", AutoSize = true, Padding = new Padding(6, 3, 6, 3) };
            _save.Click += (s, e) => SaveOnly();
            _test = new Button { Text = "&Test warning", AutoSize = true, Padding = new Padding(6, 3, 6, 3) };
            _test.Click += async (s, e) => await TestWarningAsync();
            left.Controls.Add(_apply);
            left.Controls.Add(_save);
            left.Controls.Add(_test);

            var menu = new ContextMenuStrip();
            menu.Items.Add("Cancel a shutdown that is counting down", null, async (s, e) => await CancelPendingAsync());
            menu.Items.Add("Remove the shutdown task...", null, async (s, e) => await RemoveTaskAsync());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Export for other PCs...", null, (s, e) => ExportPackage());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Open this session's log", null, (s, e) => OpenCurrentLog());
            menu.Items.Add("Open logs folder", null, (s, e) => OpenLogs());
            menu.Items.Add("Open Task Scheduler", null, (s, e) => StartSafe("taskschd.msc"));
            menu.Items.Add("Open Apps (uninstall programs)", null, (s, e) => StartSafe("ms-settings:appsfeatures"));
            _more = new Button { Text = "&More \u25BE", AutoSize = true, Padding = new Padding(6, 3, 6, 3) };
            _more.Click += (s, e) => menu.Show(_more, new Point(0, _more.Height));
            _more.Anchor = AnchorStyles.Right;
            _more.Margin = new Padding(S(6), 3, 0, 3);
            bar.Controls.Add(_footer, 0, 0);
            bar.Controls.Add(left, 1, 0);
            bar.Controls.Add(_more, 2, 0);

            var tips = new ToolTip();
            _footer.TextChanged += (s, e) => tips.SetToolTip(_footer, _footer.Text);   // full path when it's cut short
            tips.SetToolTip(_apply, "Save the settings, then set up this PC: timezone, power, WiFi, clock, demo options and the shutdown task. (Ctrl+S)");
            tips.SetToolTip(_save, "Save the settings to config.ini without changing this PC.");
            tips.SetToolTip(_test, "Shows the shutdown warning for a few seconds, then cancels it.");
            tips.SetToolTip(_more, "Cancel a shutdown, remove the task, export for other PCs, logs.");
            return bar;
        }

        private void StartSafe(string target)
        {
            try { Process.Start(target); }
            catch (Exception ex) { _log.Warn("Could not open " + target + ": " + ex.Message); }
        }

        // ---------------- layout helpers ----------------

        private static TableLayoutPanel Grid()
        {
            var g = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoScroll = true, Padding = new Padding(12, 10, 12, 10) };
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            return g;
        }

        private static TabPage Page(string title, Control content)
        {
            var p = new TabPage(title) { UseVisualStyleBackColor = true };
            p.Controls.Add(content);
            return p;
        }

        private static void Section(TableLayoutPanel g, string title)
        {
            var l = new Label { Text = title, AutoSize = true, Font = new Font("Segoe UI Semibold", 10.5f), Margin = new Padding(3, g.RowCount == 0 ? 2 : 14, 3, 4) };
            g.Controls.Add(l, 0, g.RowCount);
            g.SetColumnSpan(l, 3);
            g.RowCount++;
        }

        private static void Row(TableLayoutPanel g, string label, Control c, Control extra = null, string hint = null)
        {
            int r = g.RowCount++;
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            g.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 16, 3) }, 0, r);
            if (c.Dock != DockStyle.Fill) c.Anchor = AnchorStyles.Left;
            c.Margin = new Padding(3, 4, 3, 4);
            // Screen readers announce the row's label for the box next to it
            if (string.IsNullOrEmpty(c.AccessibleName) && !string.IsNullOrWhiteSpace(label)) c.AccessibleName = label;
            g.Controls.Add(c, 1, r);
            if (extra != null) g.Controls.Add(extra, 2, r);
            if (hint != null)
            {
                int hr = g.RowCount++;
                g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var h = new Label { Text = hint, AutoSize = true, ForeColor = Muted, Font = new Font("Segoe UI", 8.75f), Margin = new Padding(3, 0, 3, 6), MaximumSize = new Size(S(560), 0) };
                g.Controls.Add(h, 1, hr);
                g.SetColumnSpan(h, 2);
            }
        }

        private static NumericUpDown Num(int min, int max, int width)
        {
            return new NumericUpDown { Minimum = min, Maximum = max, Width = S(width), TextAlign = HorizontalAlignment.Right };
        }

        private static Control WithSuffix(Control c, string suffix)
        {
            var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            c.Margin = new Padding(0, 0, 6, 0);
            f.Controls.Add(c);
            f.Controls.Add(new Label { Text = suffix, AutoSize = true, Margin = new Padding(0, 4, 0, 0) });
            return f;
        }

        // =====================================================================
        // Loading / saving settings
        // =====================================================================

        private async void OnLoad(object sender, EventArgs e)
        {
            bool existed = File.Exists(_configPath);
            _saved = AppConfig.Load(_configPath);
            _appliedTaskName = _saved.TaskName;
            _log = new Logger(_saved.LogsDir) { Verbose = _saved.DebugLog || Program.DebugArg };
            _log.Line += OnLogLine;
            _log.Info(Program.AppName + " " + Program.Version + " started. Settings: " + _configPath);
            if (_log.Verbose) _log.Info("Full detail log is on");
            AppConfig loaded = _saved;
            await Task.Run(() => Diagnostics.WriteHeader(_log, loaded, _configPath));   // WMI can take seconds after boot
            if (!existed) _log.Warn("No config.ini yet - showing defaults. It is created when you save.");
            foreach (string p in _saved.LoadProblems) _log.Warn("config.ini: " + p);

            FillTimezones();
            ShowConfig(_saved);
            HookDirtyTracking(this);
            SetDirty(!existed);

            if (_saved.LoadProblems.Count > 0) _tabs.SelectedTab = _logTab;
            await RefreshStatusAsync();
            await RefreshWifiAsync(false);
        }

        private void FillTimezones()
        {
            _tz.Items.Clear();
            foreach (TimeZoneInfo z in TimeZoneInfo.GetSystemTimeZones())
                _tz.Items.Add(new TzItem(z.Id, z.DisplayName));
        }

        private void ShowConfig(AppConfig c)
        {
            _loading = true;
            for (int d = 0; d < 7; d++)
            {
                TimeSpan t;
                bool on = AppConfig.TryParseTime(c.DayTimes[d], out t);
                _dayOn[d].Checked = on;
                _dayTime[d].Enabled = on;
                // An unticked day keeps a sensible time to start from
                if (!on) AppConfig.TryParseTime(c.DayTimes.FirstOrDefault(x => !string.IsNullOrEmpty(x)) ?? "21:20", out t);
                _dayTime[d].Value = DateTime.Today.Add(t);
            }
            _action.SelectedIndex = c.Restart ? 1 : 0;
            _pause.Checked = c.IsPaused;
            _pauseDate.Enabled = c.IsPaused;
            _pauseDate.Value = c.IsPaused ? c.PauseUntil.Value.Date : DateTime.Today.AddDays(1);
            _delay.Value = Clamp(c.ShutdownDelay, _delay);
            _message.Text = c.ShutdownMessage;
            _battery.Checked = c.BatteryCheck;
            _taskName.Text = c.TaskName;

            _wifi.Text = c.WifiName;
            _xml.Text = c.WifiXmlFile;
            TzItem tz = _tz.Items.Cast<TzItem>().FirstOrDefault(i => string.Equals(i.Id, c.TimeZoneId, StringComparison.OrdinalIgnoreCase));
            if (tz == null && !string.IsNullOrWhiteSpace(c.TimeZoneId))
            {
                tz = new TzItem(c.TimeZoneId, c.TimeZoneId + "  (not found on this PC)");
                _tz.Items.Insert(0, tz);
            }
            _tz.SelectedItem = tz;
            _sync.Checked = c.SyncTime;
            _server.Text = c.TimeServer;

            _pSleep.Checked = c.DisableSleep;
            _pDisplay.Checked = c.DisableDisplayOff;
            _pHigh.Checked = c.HighPerformancePlan;
            _pModern.Checked = c.DisableModernStandby;

            _dDisable.Checked = c.DemoDisableStartup;
            _dMatch.Text = c.DemoStartupMatch;
            _dKeep.Text = c.DemoStartupKeep;
            _dQuiet.Checked = c.DemoQuietWindows;
            _dBright.Checked = c.DemoMaxBrightness;
            _dNoSignIn.Checked = c.DemoNoSignInOnWake;

            _wifiRetries.Value = Clamp(c.MaxWifiRetry, _wifiRetries);
            _wifiWait.Value = Clamp(c.WifiTimeout, _wifiWait);
            _syncRetries.Value = Clamp(c.SyncRetries, _syncRetries);
            _logsFolder.Text = c.LogsFolder;
            _keepLogs.Value = Clamp(c.KeepLogsDays, _keepLogs);
            _sound.Checked = c.PlaySound;
            _debugLog.Checked = c.DebugLog;
            // Same time on every set day -> simple view; different times -> the per-day grid
            FillSimpleFromDays();
            SetScheduleMode(AppConfig.CommonTime(c.DayTimes) == null);
            _loading = false;
        }

        private AppConfig ReadConfig()
        {
            var c = new AppConfig
            {
                DayTimes = Enumerable.Range(0, 7)
                    .Select(d => _dayOn[d].Checked ? _dayTime[d].Value.ToString("HH:mm", CultureInfo.InvariantCulture) : "")
                    .ToArray(),
                Restart = _action.SelectedIndex == 1,
                PauseUntil = _pause.Checked ? (DateTime?)_pauseDate.Value.Date : null,
                ShutdownDelay = (int)_delay.Value,
                ShutdownMessage = _message.Text.Trim(),
                BatteryCheck = _battery.Checked,
                TaskName = _taskName.Text.Trim(),
                WifiName = _wifi.Text.Trim(),
                WifiXmlFile = _xml.Text.Trim(),
                TimeZoneId = _tz.SelectedItem is TzItem ? ((TzItem)_tz.SelectedItem).Id : "",
                SyncTime = _sync.Checked,
                TimeServer = _server.Text.Trim(),
                DisableSleep = _pSleep.Checked,
                DisableDisplayOff = _pDisplay.Checked,
                HighPerformancePlan = _pHigh.Checked,
                DisableModernStandby = _pModern.Checked,
                DemoDisableStartup = _dDisable.Checked,
                DemoStartupMatch = _dMatch.Text.Trim(),
                DemoStartupKeep = _dKeep.Text.Trim(),
                DemoQuietWindows = _dQuiet.Checked,
                DemoMaxBrightness = _dBright.Checked,
                DemoNoSignInOnWake = _dNoSignIn.Checked,
                MaxWifiRetry = (int)_wifiRetries.Value,
                WifiTimeout = (int)_wifiWait.Value,
                SyncRetries = (int)_syncRetries.Value,
                LogsFolder = _logsFolder.Text.Trim(),
                KeepLogsDays = (int)_keepLogs.Value,
                PlaySound = _sound.Checked,
                DebugLog = _debugLog.Checked
            };
            return c;
        }

        private static decimal Clamp(int v, NumericUpDown n)
        {
            return Math.Max(n.Minimum, Math.Min(n.Maximum, v));
        }

        /// <summary>Validates and saves. Returns the saved settings, or null if not saved.</summary>
        private AppConfig TrySave()
        {
            AppConfig c = ReadConfig();
            List<string> errors = c.Validate();
            if (errors.Count > 0)
            {
                MessageBox.Show(this, "Please fix these settings first:\r\n\r\n- " + string.Join("\r\n- ", errors),
                    Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
            if (c.DisableModernStandby && !_saved.DisableModernStandby &&
                MessageBox.Show(this, "Turning off Modern Standby changes the registry and needs a restart. Some laptops behave differently afterwards.\r\n\r\nContinue?",
                    Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return null;

            c.Save(_configPath);
            _log.Ok("Settings saved to " + _configPath);
            _saved = c;
            _log.Verbose = c.DebugLog || Program.DebugArg;
            _histLoaded = false;   // history is judged against the saved schedule
            SetDirty(false);
            return c;
        }

        private void SaveOnly()
        {
            if (TrySave() != null)
                _ = RefreshStatusAsync();
        }

        // =====================================================================
        // Actions
        // =====================================================================

        private async Task ApplyAsync()
        {
            if (_busy) return;   // menu items and links can fire while work is running
            AppConfig c = TrySave();
            if (c == null) return;

            SetBusy(true);
            _tabs.SelectedTab = _logTab;
            SetupResult r = null;
            try
            {
                r = await Task.Run(() => new SetupRunner(c, _log).Run());
            }
            catch (Exception ex)
            {
                _log.Error("Setup stopped: " + ex.Message);
            }
            finally
            {
                SetBusy(false);
            }
            if (r != null && r.TaskOk) RemoveRenamedTask(c.TaskName);
            await RefreshStatusAsync();
            await RefreshWifiAsync(false);
            if (r != null && c.PlaySound)
            {
                if (r.TaskOk) SystemSounds.Asterisk.Play(); else SystemSounds.Hand.Play();
            }
        }

        // Runs only once the task exists under its new name, so a rename never leaves the PC with no task
        private void RemoveRenamedTask(string newName)
        {
            string oldTask = _appliedTaskName;
            _appliedTaskName = newName;
            if (string.IsNullOrWhiteSpace(oldTask) || string.Equals(oldTask, newName, StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                if (ShutdownTask.Delete(oldTask)) _log.Info("Task name changed - removed old task '" + oldTask + "'");
            }
            catch (Exception ex) { _log.Warn("Could not remove old task '" + oldTask + "': " + ex.Message); }
        }

        private async Task RemoveTaskAsync()
        {
            if (_busy) return;
            string name = _saved.TaskName;
            if (MessageBox.Show(this, "Delete the scheduled task '" + name + "'?\r\n\r\nThis PC will no longer shut down automatically.",
                    Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            // Busy, so 'Save & apply' can't re-create the task while it is being deleted
            SetBusy(true);
            try
            {
                bool existed = await Task.Run(() => ShutdownTask.Delete(name));
                if (existed) _log.Ok("Task '" + name + "' deleted");
                else _log.Info("Task '" + name + "' was not there");
            }
            catch (Exception ex) { _log.Error("Could not delete the task: " + ex.Message); }
            finally { SetBusy(false); }
            await RefreshStatusAsync();
        }

        private async Task TestWarningAsync()
        {
            if (_busy) return;
            AppConfig c = ReadConfig();
            if (MessageBox.Show(this, "This shows the shutdown warning for about 8 seconds, then cancels it.\r\nThe PC will not shut down.\r\n\r\nShow it now?",
                    Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes)
                return;
            SetBusy(true);
            try
            {
                string msg = "TEST ONLY - " + (string.IsNullOrWhiteSpace(c.ShutdownMessage) ? "Scheduled shutdown" : c.ShutdownMessage.Replace("\"", ""));
                // 600 s timer: even if cancelling failed, nothing happens for 10 minutes
                ProcResult r = await Task.Run(() => Proc.Run(_log, "shutdown.exe", (c.Restart ? "/r" : "/s") + " /t 600 /c \"" + msg + "\""));
                if (!r.Ok) { _log.Warn("Could not show the test warning (is another shutdown pending?)"); return; }
                _log.Info("Test warning shown - cancelling in 8 seconds...");
                await Task.Delay(8000);
                ProcResult a = await Task.Run(() => Proc.Run(_log, "shutdown.exe", "/a"));
                if (a.Ok) _log.Ok("Test warning cancelled");
                else
                {
                    _log.Error("Could not cancel the test shutdown!");
                    MessageBox.Show(this, "The test shutdown could not be cancelled.\r\nClick 'Cancel shutdown' now.", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally { SetBusy(false); }
        }

        private async Task CancelPendingAsync()
        {
            // Off the UI thread, so the window never freezes while shutdown.exe runs
            ProcResult r = await Task.Run(() => Proc.Run(_log, "shutdown.exe", "/a", 15000));
            if (r.Ok) _log.Ok("Pending shutdown cancelled");
            else _log.Info("No shutdown was pending");
            MessageBox.Show(this, r.Ok ? "The pending shutdown was cancelled." : "No shutdown is counting down right now.",
                Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OpenCurrentLog()
        {
            // Summary first, so the file ends with this session's timings and memory use
            _log.WriteSummary("this window");
            try { Process.Start("notepad.exe", "\"" + _log.FilePath + "\""); }
            catch (Exception ex) { _log.Warn("Could not open " + _log.FilePath + ": " + ex.Message); }
        }

        private void OpenLogs()
        {
            string dir = Path.GetDirectoryName(_log.FilePath);
            try { Process.Start("explorer.exe", "\"" + dir + "\""); }
            catch (Exception ex) { _log.Warn("Could not open " + dir + ": " + ex.Message); }
        }

        private void BrowseXml()
        {
            using (var d = new OpenFileDialog { Filter = "WiFi profile (*.xml)|*.xml|All files|*.*", InitialDirectory = AppConfig.BaseDir })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string baseDir = AppConfig.BaseDir;
                _xml.Text = d.FileName.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase) ? d.FileName.Substring(baseDir.Length) : d.FileName;
            }
        }

        // =====================================================================
        // Pause / skip
        // =====================================================================

        // Skip/Resume change only the pause date of what is already saved.
        // Half-finished edits on other tabs stay unsaved (and stay on screen).

        private async Task SkipNextAsync()
        {
            AppConfig c = _saved;
            DateTime? next = c.NextShutdown(DateTime.Now);
            if (!next.HasValue) { MessageBox.Show(this, "There is no shutdown coming up.", Program.AppName); return; }
            DateTime resume = next.Value.Date.AddDays(1);
            DateTime? after = new AppConfig { DayTimes = c.DayTimes, PauseUntil = resume }.NextShutdown(next.Value);
            if (MessageBox.Show(this,
                    "Skip the " + c.ActionWord + " on " + next.Value.ToString("dddd d MMM 'at' HH:mm", CultureInfo.CurrentCulture) + "?\r\n\r\n"
                    + (after.HasValue ? "The next one after that is " + after.Value.ToString("dddd d MMM 'at' HH:mm", CultureInfo.CurrentCulture) + "." : ""),
                    Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            await ApplyPauseAsync(resume);
        }

        private async Task ResumeAsync()
        {
            await ApplyPauseAsync(null);
        }

        private async Task ApplyPauseAsync(DateTime? until)
        {
            if (_busy) return;
            if (!File.Exists(_configPath))
            {
                MessageBox.Show(this, "Save the settings first.", Program.AppName);
                return;
            }
            // Fresh copy of the saved settings, not the (maybe edited) screen
            AppConfig c = AppConfig.Load(_configPath);
            c.PauseUntil = until;
            List<string> errors = c.Validate();
            if (errors.Count > 0)
            {
                MessageBox.Show(this, "config.ini has problems - fix and save the settings first:\r\n\r\n- " + string.Join("\r\n- ", errors),
                    Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            SetBusy(true);
            try
            {
                c.Save(_configPath);
                _saved = c;
                _histLoaded = false;
                // Show the new pause without touching the unsaved flag
                bool wasLoading = _loading;
                _loading = true;
                try
                {
                    _pause.Checked = c.IsPaused;
                    _pauseDate.Enabled = c.IsPaused;
                    if (c.IsPaused) _pauseDate.Value = c.PauseUntil.Value.Date;
                }
                finally { _loading = wasLoading; }

                await Task.Run(() => ShutdownTask.Register(c));
                _log.Ok(c.IsPaused
                    ? "Paused: no " + c.ActionWord + " before " + c.PauseUntil.Value.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture)
                    : "Shutdowns resumed: " + c.ScheduleText);
                if (_dirty) _log.Info("Your other unsaved changes were NOT saved");
            }
            catch (Exception ex) { _log.Error("Could not update the task: " + ex.Message); }
            finally { SetBusy(false); }
            await RefreshStatusAsync();
        }

        // =====================================================================
        // WiFi profile + deployment export
        // =====================================================================

        private void ExportWifiProfile()
        {
            string name = _wifi.Text.Trim();
            if (name.Length == 0) { MessageBox.Show(this, "Type or pick the WiFi network first.", Program.AppName); return; }
            string profile = Wifi.FindProfileFor(name) ?? name;
            string problem;
            string xml = Wifi.ExportProfile(profile, out problem);
            if (xml == null)
            {
                MessageBox.Show(this, "Could not read the WiFi profile '" + profile + "'.\r\n" + problem
                                      + "\r\n\r\nConnect this PC to the network once, then try again.", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string file = string.IsNullOrWhiteSpace(_xml.Text) ? "wifi.xml" : _xml.Text.Trim();
            string path = Path.IsPathRooted(file) ? file : Path.Combine(AppConfig.BaseDir, file);
            if (MessageBox.Show(this, "Save the profile for '" + name + "' to:\r\n" + path
                                      + "\r\n\r\nThe file includes the WiFi password in plain text. Only copy it to PCs you manage."
                                      + (File.Exists(path) ? "\r\n\r\nThe existing file will be replaced." : ""),
                    Program.AppName, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
                return;
            File.WriteAllText(path, xml, new System.Text.UTF8Encoding(false));
            _xml.Text = file;
            _log.Ok("WiFi profile for '" + name + "' saved to " + path);
        }

        private void ExportPackage()
        {
            AppConfig c = ReadConfig();
            List<string> errors = c.Validate();
            if (errors.Count > 0)
            {
                MessageBox.Show(this, "Please fix these settings first:\r\n\r\n- " + string.Join("\r\n- ", errors), Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            using (var d = new FolderBrowserDialog { Description = "Choose an empty folder (e.g. on a USB stick) for the deployment copy.", ShowNewFolderButton = true })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string target = d.SelectedPath;
                if (string.Equals(Path.GetFullPath(target).TrimEnd('\\'), Path.GetFullPath(AppConfig.BaseDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(this, "Please choose a different folder from the one the app is in.", Program.AppName);
                    return;
                }
                bool hasWifi = c.WifiXmlPath.Length > 0 && File.Exists(c.WifiXmlPath);
                bool includeWifi = false;
                if (hasWifi)
                {
                    DialogResult a = MessageBox.Show(this,
                        "Include the WiFi profile (wifi.xml)?\r\n\r\n"
                        + "It contains the WiFi password in plain text. Anyone who can open the folder can read it.\r\n\r\n"
                        + "Yes = include it (PCs join the WiFi on install)\r\nNo = leave it out",
                        Program.AppName, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                    if (a == DialogResult.Cancel) return;
                    includeWifi = a == DialogResult.Yes;
                }
                try
                {
                    List<string> files = Deploy.CreatePackage(target, c, includeWifi);
                    _log.Ok("Deployment folder created: " + target);
                    foreach (string f in files) _log.Detail(f);
                    if (!includeWifi && c.WifiName.Length > 0)
                        _log.Warn("No WiFi profile file was included. PCs that don't know '" + c.WifiName + "' yet won't connect. Use 'Save from this PC' first.");
                    MessageBox.Show(this, "Done. Copy this folder to each PC and double-click\r\n'" + Deploy.InstallScript + "'.\r\n\r\n" + target
                        + "\r\n\r\nIMPORTANT: the install script runs as administrator. Keep this folder where only you or IT can change it"
                        + " (your own USB stick, or a share staff can't write to)"
                        + (includeWifi ? ", and delete it when you're done - it holds the WiFi password." : ".")
                        + "\r\nSee '" + Deploy.SecurityNote + "' in the folder.",
                        Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Process.Start("explorer.exe", "\"" + target + "\"");
                }
                catch (Exception ex)
                {
                    _log.Error("Export failed: " + ex.Message);
                    MessageBox.Show(this, "Export failed: " + ex.Message, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        // =====================================================================
        // Demo laptop: startup apps
        // =====================================================================

        private async Task ScanStartupAsync()
        {
            _demoScanned = true;
            _dScan.Enabled = false;
            List<string> match = Startup.ParseKeywords(_dMatch.Text);
            try
            {
                TargetUser user = await Task.Run(() => UserHive.Resolve());
                if (!user.Usable) _log.Warn(user.Problem ?? "No signed-in user - only all-user items are listed");
                else if (!user.IsCurrent) _log.Warn(user.Problem);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                List<StartupItem> items = await Task.Run(() => Startup.List(match, user.Usable ? user : new TargetUser()));
                _log.AddTiming("Startup scan: " + items.Count + " items", sw.Elapsed.TotalMilliseconds);
                List<string> keep = Startup.ParseKeywords(_dKeep.Text);
                _dList.BeginUpdate();
                _dList.Items.Clear();
                // matches first, then the rest by name
                foreach (StartupItem it in items.OrderByDescending(i => Startup.IsTarget(i, match, keep)).ThenBy(i => i.Name))
                {
                    bool hit = Startup.IsTarget(it, match, keep);
                    var row = new ListViewItem(new[] { it.Name, it.KindText, it.Enabled ? "On" : "Off", it.Command }) { Tag = it };
                    row.ForeColor = !it.Enabled ? Muted : hit ? Amber : SystemColors.WindowText;
                    if (hit) row.Font = BoldOf(_dList.Font);
                    _dList.Items.Add(row);
                }
                _dList.EndUpdate();
                int hits = items.Count(i => i.Enabled && Startup.IsTarget(i, match, keep));
                _log.Info("Startup scan: " + items.Count + " items, " + hits + " matching and still on");
            }
            catch (Exception ex) { _log.Error("Startup scan failed: " + ex.Message); }
            finally { _dScan.Enabled = !_busy; }
        }

        private void TickMatches()
        {
            List<string> match = Startup.ParseKeywords(_dMatch.Text);
            List<string> keep = Startup.ParseKeywords(_dKeep.Text);
            foreach (ListViewItem row in _dList.Items)
            {
                var it = (StartupItem)row.Tag;
                row.Checked = it.Enabled && Startup.IsTarget(it, match, keep);
            }
        }

        private async Task SwitchTickedAsync(bool enable)
        {
            if (_busy) return;
            List<StartupItem> picked = _dList.CheckedItems.Cast<ListViewItem>().Select(r => (StartupItem)r.Tag).Where(i => i.Enabled != enable).ToList();
            if (picked.Count == 0) { MessageBox.Show(this, "Tick the items to turn " + (enable ? "on" : "off") + " first.", Program.AppName); return; }
            SetBusy(true);
            try
            {
                foreach (StartupItem it in picked)
                {
                    string err = await Task.Run(() => Startup.SetEnabled(it, enable));
                    if (err == null) _log.Ok("Turned " + (enable ? "on" : "off") + ": " + it.Name + " (" + it.KindText + ")");
                    else _log.Warn("Could not turn " + (enable ? "on " : "off ") + it.Name + ": " + err);
                }
            }
            finally { SetBusy(false); }
            await ScanStartupAsync();
        }

        // =====================================================================
        // History
        // =====================================================================

        private const int HistoryDays = 14;

        private TabPage BuildHistoryTab()
        {
            var page = new TabPage("History") { UseVisualStyleBackColor = true, Padding = new Padding(8) };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));

            var top = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
            _histRefresh = new Button { Text = "Refresh", AutoSize = true };
            _histRefresh.Click += async (s, e) => await LoadHistoryAsync();
            _histNote = new Label { AutoSize = true, ForeColor = Muted, Margin = new Padding(8, 7, 0, 0),
                Text = "Did each scheduled shutdown happen? Read from Windows' own records, judged against the current schedule." };
            top.Controls.Add(_histRefresh);
            top.Controls.Add(_histNote);

            _histDays = NewList(new[] { "Day", "Planned", "What happened" }, new[] { 130, 70, 520 });
            var evLabel = new Label { Text = "All power events (newest first)", AutoSize = true, Font = new Font("Segoe UI Semibold", 9.75f), Margin = new Padding(3, 8, 3, 3) };
            _histEvents = NewList(new[] { "When", "Event", "Details" }, new[] { 150, 240, 340 });

            layout.Controls.Add(top, 0, 0);
            layout.Controls.Add(_histDays, 0, 1);
            layout.Controls.Add(evLabel, 0, 2);
            layout.Controls.Add(_histEvents, 0, 3);
            page.Controls.Add(layout);
            return page;
        }

        private static ListView NewList(string[] cols, int[] widths)
        {
            var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable };
            for (int i = 0; i < cols.Length; i++) lv.Columns.Add(cols[i], S(widths[i]));
            return lv;
        }

        private async Task LoadHistoryAsync()
        {
            _histLoaded = true;
            _histRefresh.Enabled = false;
            _histNote.Text = "Reading Windows' event log...";
            AppConfig c = _saved;
            try
            {
                DateTime now = DateTime.Now;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                List<PowerEvent> events = await Task.Run(() => History.ReadEvents(HistoryDays + 2));
                _log.AddTiming("History: read " + events.Count + " events", sw.Elapsed.TotalMilliseconds);
                List<HistoryDay> days = History.Summarise(events, c, HistoryDays, now);

                _histDays.BeginUpdate();
                _histDays.Items.Clear();
                foreach (HistoryDay d in days)
                {
                    var item = new ListViewItem(new[] { d.Date.ToString("ddd d MMM", CultureInfo.CurrentCulture), d.Scheduled, d.Result });
                    item.ForeColor = d.Verdict == DayVerdict.Ok ? Green : d.Verdict == DayVerdict.Bad ? Red : d.Verdict == DayVerdict.Warn ? Amber : Muted;
                    _histDays.Items.Add(item);
                }
                _histDays.EndUpdate();
                _histDays.Columns[2].Width = -2;

                _histEvents.BeginUpdate();
                _histEvents.Items.Clear();
                foreach (PowerEvent e in Enumerable.Reverse(events))
                {
                    var item = new ListViewItem(new[] { e.Time.ToString("ddd d MMM HH:mm:ss", CultureInfo.CurrentCulture), e.What, e.Detail });
                    if (e.ByToolkit) item.ForeColor = Green;
                    _histEvents.Items.Add(item);
                }
                _histEvents.EndUpdate();
                _histEvents.Columns[2].Width = -2;

                int missed = days.Count(d => d.Verdict == DayVerdict.Bad || d.Verdict == DayVerdict.Warn);
                int done = days.Count(d => d.Verdict == DayVerdict.Ok);
                _histNote.ForeColor = missed > 0 ? Red : Muted;
                _histNote.Text = "Last " + HistoryDays + " days: " + done + " done on schedule, " + missed + " missed. Judged against the current schedule.";
            }
            catch (Exception ex)
            {
                _histNote.ForeColor = Red;
                _histNote.Text = "Could not read the event log: " + ex.Message;
                _histLoaded = false;
            }
            finally { _histRefresh.Enabled = !_busy; }
        }

        // =====================================================================
        // Status
        // =====================================================================

        private async Task RefreshStatusAsync()
        {
            AppConfig c = _saved;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            TaskStatusInfo s = await Task.Run(() => ShutdownTask.GetStatus(c.TaskName));
            _log.AddTiming("Status check", sw.Elapsed.TotalMilliseconds);
            if (s.Error != null) _log.Detail("Task Scheduler error: " + s.Error);

            if (s.Error != null)
            {
                SetStatus(Red, "Can't read Task Scheduler", s.Error);
                return;
            }
            bool paused = s.Exists && s.StartsOn.HasValue && s.StartsOn.Value.Date > DateTime.Today;
            _skipNext.Visible = s.Exists && s.Enabled && s.NextRun.HasValue;
            _resume.Visible = paused;
            if (!s.Exists)
            {
                SetStatus(Red, "No automatic shutdown is set up", "Check the settings, then click 'Save & apply'.");
                return;
            }

            string verb = s.Restart ? "restart" : "shutdown";
            string detail = AppConfig.FormatSchedule(s.DayTimes) + " - " + s.Delay + "s warning"
                            + (s.WakeToRun ? " - wakes the PC" : "")
                            + (s.SkipOnBattery ? " - skipped on battery" : "")
                            + "\r\nTask '" + c.TaskName + "': " + s.State;
            if (s.LastRun.HasValue)
                detail += " - last run " + FriendlyDate(s.LastRun.Value) + (s.LastResult == 0 ? " (OK)" : " (result 0x" + s.LastResult.ToString("X8") + ")");

            string diff = ShutdownTask.Mismatch(s, c);
            if (!s.Enabled)
                SetStatus(Amber, "The " + verb + " task is disabled", detail + "\r\nClick 'Save & apply' to turn it back on.");
            else if (diff != null)
                SetStatus(Amber, "The task doesn't match your settings", diff + ".\r\nClick 'Save & apply'.\r\n" + detail);
            else
            {
                string title = s.NextRun.HasValue ? "Next " + verb + ": " + FriendlyDate(s.NextRun.Value) : "No " + verb + " coming up";
                if (paused) title += "  (paused until " + s.StartsOn.Value.ToString("ddd d MMM", CultureInfo.CurrentCulture) + ")";
                SetStatus(paused ? Amber : Green, title, detail);
            }
        }

        private void SetStatus(Color color, string title, string detail)
        {
            _statusBar.BackColor = color;
            _statusTitle.ForeColor = color;
            _statusTitle.Text = title;
            _statusDetail.Text = detail;
        }

        private static string FriendlyDate(DateTime d)
        {
            string time = d.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (d.Date == DateTime.Today) return (d.Hour >= 18 ? "Tonight " : "Today ") + time;
            if (d.Date == DateTime.Today.AddDays(1)) return "Tomorrow " + time;
            return d.ToString("ddd d MMM", CultureInfo.CurrentCulture) + " " + time;
        }

        private async Task RefreshWifiAsync(bool scan)
        {
            _wifiRefresh.Enabled = false;
            if (scan) _wifiNow.Text = "Scanning...";
            try
            {
                string problem = null;
                List<WifiNetwork> nets = null;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                WifiStatus st = await Task.Run(() =>
                {
                    nets = Wifi.GetNetworks(scan, out problem);
                    return Wifi.GetStatus();
                });
                _log.AddTiming("WiFi " + (scan ? "scan" : "refresh") + ": " + nets.Count + " networks", sw.Elapsed.TotalMilliseconds);
                _log.Debug("WiFi in range: " + string.Join(", ", nets.Select(n => n.Ssid + " " + n.Signal + "%")));

                string typed = _wifi.Text;
                bool wasLoading = _loading;
                _loading = true;
                _wifi.Items.Clear();
                foreach (WifiNetwork n in nets) _wifi.Items.Add(n.Ssid);
                _wifi.Text = typed;
                _loading = wasLoading;

                if (!st.AdapterFound)
                    SetWifiLabel(Muted, st.Problem ?? problem ?? "No WiFi adapter found");
                else if (st.Connected)
                    SetWifiLabel(Green, st.Ssid + (string.IsNullOrEmpty(st.Ssid) ? "(name hidden by Windows)" : ""));
                else
                    SetWifiLabel(Amber, "Not connected" + (problem != null ? ". " + problem : ""));
            }
            catch (Exception ex)
            {
                SetWifiLabel(Muted, "Could not read WiFi: " + ex.Message);
            }
            finally { _wifiRefresh.Enabled = !_busy; }
        }

        private void SetWifiLabel(Color c, string text)
        {
            _wifiNow.ForeColor = c;
            _wifiNow.Text = text;
        }

        // =====================================================================
        // Misc
        // =====================================================================

        private void OnLogLine(string msg, LogLevel level)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action<string, LogLevel>(OnLogLine), msg, level); return; }
            Color c;
            string prefix;
            switch (level)
            {
                case LogLevel.Ok: c = Green; prefix = "OK    "; break;
                case LogLevel.Warn: c = Amber; prefix = "WARN  "; break;
                case LogLevel.Error: c = Red; prefix = "ERROR "; break;
                case LogLevel.Step: c = HighContrast ? SystemColors.WindowText : Color.Black; prefix = ">>    "; break;
                case LogLevel.Detail: c = Muted; prefix = "   .  "; break;
                default: c = Muted; prefix = "      "; break;
            }
            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.SelectionColor = Muted;
            _logBox.AppendText(DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  ");
            _logBox.SelectionColor = c;
            _logBox.SelectionFont = level == LogLevel.Step ? BoldOf(_logBox.Font) : _logBox.Font;
            _logBox.AppendText(prefix + msg + "\n");
            _logBox.ScrollToCaret();
        }

        // One bold font per base font, shared by every list row and log line.
        // A new Font per row/line leaked a GDI handle each time.
        private readonly Dictionary<Font, Font> _bold = new Dictionary<Font, Font>();

        private Font BoldOf(Font f)
        {
            Font b;
            if (!_bold.TryGetValue(f, out b)) { b = new Font(f, FontStyle.Bold); _bold[f] = b; }
            return b;
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            foreach (Button b in new[] { _apply, _save, _test, _more, _wifiRefresh, _xmlBrowse, _wifiExport, _histRefresh, _dScan, _dTick, _dOff, _dOn })
                b.Enabled = !busy;
            _skipNext.Enabled = !busy;
            _resume.Enabled = !busy;
            UseWaitCursor = busy;
            _footer.Text = busy ? "Working... (details in the Activity log tab)" : FooterText();
        }

        private void HookDirtyTracking(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is TextBox || c is ComboBox) c.TextChanged += (s, e) => MarkDirty();
                if (c is ComboBox) ((ComboBox)c).SelectedIndexChanged += (s, e) => MarkDirty();
                if (c is CheckBox) ((CheckBox)c).CheckedChanged += (s, e) => MarkDirty();
                if (c is NumericUpDown) ((NumericUpDown)c).ValueChanged += (s, e) => MarkDirty();
                if (c is DateTimePicker) ((DateTimePicker)c).ValueChanged += (s, e) => MarkDirty();
                if (c != _logBox) HookDirtyTracking(c);
            }
        }

        private void MarkDirty()
        {
            if (!_loading) SetDirty(true);
        }

        private void SetDirty(bool dirty)
        {
            _dirty = dirty;
            if (!_busy) _footer.Text = FooterText();
        }

        private string FooterText()
        {
            return (_dirty ? "Unsaved changes.  " : "") + "Settings: " + _configPath + "   Log: " + (_log != null ? Path.GetFileName(_log.FilePath) : "");
        }

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (_busy)
            {
                MessageBox.Show(this, "Please wait until the setup has finished.", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                e.Cancel = true;
                return;
            }
            if (_dirty && MessageBox.Show(this, "You have unsaved changes. Close without saving?", Program.AppName,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                e.Cancel = true;
        }

        private sealed class TzItem
        {
            public readonly string Id;
            private readonly string _display;
            public TzItem(string id, string display) { Id = id; _display = display; }
            public override string ToString() { return _display; }
        }
    }
}
