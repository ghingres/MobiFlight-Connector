using MobiFlight.Joysticks.CpFlight;
using MobiFlightCpFlight.Session;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Drawing;
using System.IO.Ports;
using System.Linq;
using System.Windows.Forms;

namespace MobiFlight.UI.Panels.Settings
{
    public partial class PeripheralsPanel : UserControl
    {
        private MidiBoardManager MidiMgr;
        private JoystickManager JoystickMgr;

        // CPFlight panels (serial ports). Built in code and added below the joystick and MIDI lists.
        private List<CpFlightEndpoint> cpFlightEndpoints = new List<CpFlightEndpoint>();
        private string cpFlightEndpointsLoaded = "[]";
        private bool cpFlightAutoDetectLoaded;
        private ListBox listBoxCpFlightEndpoints;
        private ComboBox comboBoxCpFlightPorts;
        private Button buttonCpFlightAdd;
        private Button buttonCpFlightRemove;
        private CheckBox checkBoxCpFlightAutoDetect;

        public PeripheralsPanel()
        {
            InitializeComponent();
            InitializeCpFlightControls();
        }

        private void InitializeCpFlightControls()
        {
            listBoxCpFlightEndpoints = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            comboBoxCpFlightPorts = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };
            buttonCpFlightAdd = new Button { Text = "Add", AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            buttonCpFlightRemove = new Button { Text = "Remove", AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            checkBoxCpFlightAutoDetect = new CheckBox
            {
                Text = "Detect CPFlight panels automatically on unknown serial ports",
                AutoSize = true,
                Dock = DockStyle.Fill
            };
            buttonCpFlightAdd.Click += (s, e) => AddCpFlightEndpoint();
            buttonCpFlightRemove.Click += (s, e) => RemoveCpFlightEndpoint();

            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Padding = new Padding(6) };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(listBoxCpFlightEndpoints, 0, 0);
            table.Controls.Add(buttonCpFlightRemove, 1, 0);
            table.Controls.Add(comboBoxCpFlightPorts, 0, 1);
            table.Controls.Add(buttonCpFlightAdd, 1, 1);
            table.Controls.Add(checkBoxCpFlightAutoDetect, 0, 2);
            table.SetColumnSpan(checkBoxCpFlightAutoDetect, 2);

            var groupBox = new GroupBox { Text = "CPFlight MCP737EL (serial ports)", Dock = DockStyle.Fill };
            groupBox.Controls.Add(table);

            // One extra row below the joystick and MIDI lists; the existing row keeps the remaining height.
            tableLayoutPanel1.RowStyles.Clear();
            tableLayoutPanel1.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            tableLayoutPanel1.RowStyles.Add(new RowStyle(SizeType.Absolute, 150F));
            tableLayoutPanel1.RowCount = 2;
            tableLayoutPanel1.Controls.Add(groupBox, 0, 1);
            tableLayoutPanel1.SetColumnSpan(groupBox, 2);
        }

        private void LoadCpFlightSettings()
        {
            cpFlightEndpoints = CpFlightSettings.LoadEndpoints();
            cpFlightEndpointsLoaded = CpFlightEndpointList.Serialize(cpFlightEndpoints);
            cpFlightAutoDetectLoaded = CpFlightSettings.AutoDetect;
            checkBoxCpFlightAutoDetect.Checked = cpFlightAutoDetectLoaded;
            RefreshCpFlightList();

            // FTDI serial ports first (the MCP737EL uses a generic FTDI chip), then all other ports.
            var candidates = CpFlightPortLocator.FindCandidates().Select(c => c.PortName).ToList();
            var others = SerialPort.GetPortNames().Where(p => !candidates.Contains(p)).OrderBy(p => p);
            comboBoxCpFlightPorts.Items.Clear();
            comboBoxCpFlightPorts.Items.AddRange(candidates.Concat(others).Cast<object>().ToArray());
            if (comboBoxCpFlightPorts.Items.Count > 0) comboBoxCpFlightPorts.SelectedIndex = 0;
        }

        private void RefreshCpFlightList()
        {
            listBoxCpFlightEndpoints.Items.Clear();
            listBoxCpFlightEndpoints.Items.AddRange(cpFlightEndpoints.Select(e => (object)e.ToString()).ToArray());
        }

        private void AddCpFlightEndpoint()
        {
            var port = comboBoxCpFlightPorts.Text.Trim().ToUpperInvariant();
            if (port.Length == 0 || CpFlightEndpointList.IsPortClaimed(cpFlightEndpoints, port)) return;

            var model = CpFlightEndpoint.DefaultModel;
            cpFlightEndpoints.Add(new CpFlightEndpoint
            {
                Model = model,
                Name = CpFlightEndpointList.NextName(cpFlightEndpoints, model),
                Port = port
            });
            RefreshCpFlightList();
        }

        private void RemoveCpFlightEndpoint()
        {
            var index = listBoxCpFlightEndpoints.SelectedIndex;
            if (index < 0 || index >= cpFlightEndpoints.Count) return;

            cpFlightEndpoints.RemoveAt(index);
            RefreshCpFlightList();
        }

        /// <summary>Stores the CPFlight settings. Returns true when they changed.</summary>
        private bool SaveCpFlightSettings()
        {
            var endpointsNow = CpFlightEndpointList.Serialize(cpFlightEndpoints);
            var changed = endpointsNow != cpFlightEndpointsLoaded
                || checkBoxCpFlightAutoDetect.Checked != cpFlightAutoDetectLoaded;

            Properties.Settings.Default.CpFlightEndpoints = endpointsNow;
            Properties.Settings.Default.CpFlightAutoDetect = checkBoxCpFlightAutoDetect.Checked;
            return changed;
        }

        public void Init(JoystickManager joystickManager, MidiBoardManager midiBoardManager)
        {
            JoystickMgr = joystickManager;
            MidiMgr = midiBoardManager;
        }

        public void LoadSettings()
        {
            // Activation
            checkBoxJoystickSupport.Checked = Properties.Settings.Default.EnableJoystickSupport;
            checkBoxMidiSupport.Checked = Properties.Settings.Default.EnableMidiSupport;
            LoadCpFlightSettings();

            // Joysticks
            JoystickMgr.GetJoysticks().ForEach(js => { listBoxJoysticks.Items.Add(js.Name, true); });
            JoystickMgr.GetExcludedJoysticks().ForEach(js => { listBoxJoysticks.Items.Add(js.Name, false); });

            // MidiBoards
            MidiMgr.GetMidiBoards().ForEach(mb => { listBoxMidiBoards.Items.Add(mb.Name, true); });
            MidiMgr.GetExcludedMidiBoards().ForEach(mb => { listBoxMidiBoards.Items.Add(mb.Name, false); });
        }

        private bool UpdateExclusionList(List<string> exclusionList, CheckedListBox listBox)
        {
            bool listChanged = false;
            foreach (string item in listBox.Items)
            {
                if (!listBox.CheckedItems.Contains(item) && !exclusionList.Contains(item))
                {
                    // Add to exclusion List
                    exclusionList.Add(item);
                    listChanged = true;
                }
                else if (listBox.CheckedItems.Contains(item) && exclusionList.Contains(item))
                {
                    // Remove from exclusion List
                    exclusionList.Remove(item);
                    listChanged = true;
                }
            }
            return listChanged;
        }

        public void SaveSettings()
        {
            List<string> excludedBoards = JsonConvert.DeserializeObject<List<string>>(Properties.Settings.Default.ExcludedMidiBoards);
            List<string> excludedJoysticks = JsonConvert.DeserializeObject<List<string>>(Properties.Settings.Default.ExcludedJoysticks);

            bool excludedJoysticksChanged = UpdateExclusionList(excludedJoysticks, listBoxJoysticks);
            bool excludedBoardsChanged = UpdateExclusionList(excludedBoards, listBoxMidiBoards);

            bool enableJoysticksChanged = Properties.Settings.Default.EnableJoystickSupport != checkBoxJoystickSupport.Checked;
            bool enableMidiChanged = Properties.Settings.Default.EnableMidiSupport != checkBoxMidiSupport.Checked;
            bool cpFlightChanged = SaveCpFlightSettings();

            Properties.Settings.Default.ExcludedMidiBoards = JsonConvert.SerializeObject(excludedBoards);
            Properties.Settings.Default.ExcludedJoysticks = JsonConvert.SerializeObject(excludedJoysticks);
            Properties.Settings.Default.EnableJoystickSupport = checkBoxJoystickSupport.Checked;
            Properties.Settings.Default.EnableMidiSupport = checkBoxMidiSupport.Checked;

            // Update joystick management
            if (!checkBoxJoystickSupport.Checked && enableJoysticksChanged)
            {
                JoystickMgr.Shutdown();
            }
            else if (checkBoxJoystickSupport.Checked && (enableJoysticksChanged || excludedJoysticksChanged || cpFlightChanged))
            {
                JoystickMgr.Shutdown();
                JoystickMgr.Connect();
            }

            // Update MIDI management
            if (!checkBoxMidiSupport.Checked && enableMidiChanged)
            {
                MidiMgr.Shutdown();
            }
            else if (checkBoxMidiSupport.Checked && (enableMidiChanged || excludedBoardsChanged))
            {
                MidiMgr.Shutdown();
                MidiMgr.Connect();
            }
        }
    }
}
