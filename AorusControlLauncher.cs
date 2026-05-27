using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AorusControlLauncher
{
    internal static class Program
    {
        private const string InstalledControlCenterDir = @"C:\Program Files\ControlCenter";
        private const string SmartManagerKey = @"SOFTWARE\aorus\SmartManager";
        private const string TaskName = "AORUS Control Apply Last";
        private static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory;
        private static readonly string ControlCenterDir = ResolveControlCenterDir();

        [STAThread]
        private static void Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;

            if (!IsAdministrator())
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = Application.ExecutablePath,
                        Verb = "runas",
                        UseShellExecute = true,
                        WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
                    });
                }
                catch
                {
                    return;
                }

                return;
            }

            EnsureRegistryDefaults();

            if (args.Length > 0 && args[0].Equals("--install-task", StringComparison.OrdinalIgnoreCase))
            {
                EnsureAutostartTask();
                return;
            }

            if (args.Length > 0 && args[0].Equals("--remove-task", StringComparison.OrdinalIgnoreCase))
            {
                RemoveAutostartTask();
                return;
            }

            if (args.Length > 0 && args[0].Equals("--apply-last", StringComparison.OrdinalIgnoreCase))
            {
                ApplyLastModes();
                return;
            }

            EnsureAutostartTask();

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }

        private static bool IsAdministrator()
        {
            using (var identity = WindowsIdentity.GetCurrent())
            {
                var principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        private static string ResolveControlCenterDir()
        {
            var portableLib = Path.Combine(BaseDir, "ControlCenterLib");
            if (File.Exists(Path.Combine(portableLib, "AiBoost.dll")) &&
                File.Exists(Path.Combine(portableLib, "DeepFan.dll")))
            {
                return portableLib;
            }

            if (File.Exists(Path.Combine(BaseDir, "AiBoost.dll")) &&
                File.Exists(Path.Combine(BaseDir, "DeepFan.dll")))
            {
                return BaseDir;
            }

            return InstalledControlCenterDir;
        }

        private static Assembly ResolveAssembly(object sender, ResolveEventArgs args)
        {
            var name = new AssemblyName(args.Name).Name + ".dll";
            var candidate = Path.Combine(ControlCenterDir, name);
            if (File.Exists(candidate))
            {
                return Assembly.LoadFrom(candidate);
            }

            return null;
        }

        private static void EnsureRegistryDefaults()
        {
            using (var key = Registry.LocalMachine.CreateSubKey(SmartManagerKey))
            {
                SetDefault(key, "AICPU", 4);
                SetDefault(key, "PRECPU", 4);
                SetDefault(key, "AIGPU", 0);
                SetDefault(key, "PREGPU", 0);
                SetDefault(key, "FanHotKey", 0);
                SetDefault(key, "SMARTFAN", 1);
                SetDefault(key, "PreviousFanMode", 1);
                SetDefault(key, "AIFan", 0);
                SetDefault(key, "FanChange", 1);
                SetDefault(key, "NotifyChange", 1);
                SetDefault(key, "AUTO_POWER_MODE", 0);
                SetDefault(key, "PREPOWER", 0);
                SetDefault(key, "PWR_BALANCED", "ae9c0200-9e11-4344-a111-0ec09ee6efb6");
                SetDefault(key, "PWR_HIGH_PERFORMANCE", "d8bcb8d0-d1b9-400c-9412-855ad616a2ea");
                SetDefault(key, "PWR_SAVING", "415299aa-3d06-44c4-9009-edcf7834e813");
            }
        }

        private static void SetDefault(RegistryKey key, string name, int value)
        {
            if (key.GetValue(name) == null)
            {
                key.SetValue(name, value, RegistryValueKind.DWord);
            }
        }

        private static void SetDefault(RegistryKey key, string name, string value)
        {
            if (key.GetValue(name) == null)
            {
                key.SetValue(name, value, RegistryValueKind.String);
            }
        }

        private static void EnsureAutostartTask()
        {
            try
            {
                var schedulerType = Type.GetTypeFromProgID("Schedule.Service");
                dynamic scheduler = Activator.CreateInstance(schedulerType);
                scheduler.Connect();

                dynamic root = scheduler.GetFolder("\\");
                dynamic task = scheduler.NewTask(0);

                task.RegistrationInfo.Description = "Apply last AORUS fan and power modes after Windows logon.";
                task.Principal.RunLevel = 1;

                dynamic trigger = task.Triggers.Create(9);
                trigger.Enabled = true;

                dynamic action = task.Actions.Create(0);
                action.Path = Application.ExecutablePath;
                action.Arguments = "--apply-last";
                action.WorkingDirectory = BaseDir.TrimEnd('\\');

                task.Settings.Enabled = true;
                task.Settings.Hidden = false;
                task.Settings.DisallowStartIfOnBatteries = false;
                task.Settings.StopIfGoingOnBatteries = false;
                task.Settings.ExecutionTimeLimit = "PT5M";

                root.RegisterTaskDefinition(TaskName, task, 6, null, null, 3, null);
            }
            catch
            {
            }
        }

        private static void RemoveAutostartTask()
        {
            try
            {
                var schedulerType = Type.GetTypeFromProgID("Schedule.Service");
                dynamic scheduler = Activator.CreateInstance(schedulerType);
                scheduler.Connect();
                dynamic root = scheduler.GetFolder("\\");
                root.DeleteTask(TaskName, 0);
            }
            catch
            {
            }
        }

        private static void ApplyLastModes()
        {
            using (var key = Registry.LocalMachine.OpenSubKey(SmartManagerKey))
            {
                if (key == null)
                {
                    return;
                }

                var fanMode = Convert.ToString(key.GetValue("AorusControlLastFanMode", ""));
                var powerMode = Convert.ToString(key.GetValue("AorusControlLastPowerMode", ""));

                if (!string.IsNullOrEmpty(fanMode))
                {
                    MainForm.ApplyFanMode(fanMode);
                }

                if (!string.IsNullOrEmpty(powerMode))
                {
                    MainForm.ApplyPowerMode(powerMode);
                }
            }
        }

        private sealed class MainForm : Form
        {
            private readonly Label fanStatus;
            private readonly Label powerStatus;
            private readonly Label status;

            public MainForm()
            {
                Text = "AORUS Control";
                StartPosition = FormStartPosition.CenterScreen;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = true;
                ClientSize = new Size(520, 330);
                BackColor = Color.FromArgb(28, 28, 28);
                ForeColor = Color.White;
                Font = new Font("Segoe UI", 10F, FontStyle.Regular, GraphicsUnit.Point);

                var iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "AORUS Control.ico");
                if (File.Exists(iconPath))
                {
                    Icon = new Icon(iconPath);
                }

                var title = new Label
                {
                    Text = "AORUS Control",
                    Left = 20,
                    Top = 14,
                    Width = 470,
                    Height = 30,
                    Font = new Font("Segoe UI", 13F, FontStyle.Bold, GraphicsUnit.Point),
                    ForeColor = Color.FromArgb(255, 126, 0)
                };
                Controls.Add(title);

                var statusHeader = new Label
                {
                    Text = "Current status",
                    Left = 20,
                    Top = 54,
                    Width = 470,
                    Height = 22,
                    Font = new Font(Font, FontStyle.Bold)
                };
                Controls.Add(statusHeader);

                fanStatus = AddStatusLabel("Fan: reading...", 20, 82);
                powerStatus = AddStatusLabel("Power: reading...", 270, 82);

                AddSection("Fan mode", 20, 125, new[]
                {
                    Tuple.Create("Quiet", "fan", "quiet"),
                    Tuple.Create("Normal", "fan", "normal"),
                    Tuple.Create("Gaming", "fan", "gaming"),
                    Tuple.Create("Deep", "fan", "deep")
                });

                AddSection("Power mode", 270, 125, new[]
                {
                    Tuple.Create("Eco", "power", "eco"),
                    Tuple.Create("Normal", "power", "normal"),
                    Tuple.Create("Sport", "power", "sport"),
                    Tuple.Create("Sport+", "power", "sportplus"),
                    Tuple.Create("Boost", "power", "boost")
                });

                status = new Label
                {
                    Text = "Ready",
                    Left = 20,
                    Top = 295,
                    Width = 470,
                    Height = 24,
                    ForeColor = Color.FromArgb(180, 180, 180)
                };
                Controls.Add(status);

                RefreshState();
            }

            private Label AddStatusLabel(string text, int left, int top)
            {
                var label = new Label
                {
                    Text = text,
                    Left = left,
                    Top = top,
                    Width = 220,
                    Height = 30,
                    BackColor = Color.FromArgb(45, 45, 45),
                    ForeColor = Color.White,
                    TextAlign = ContentAlignment.MiddleLeft,
                    Padding = new Padding(10, 0, 0, 0)
                };
                Controls.Add(label);
                return label;
            }

            private void AddSection(string label, int left, int top, Tuple<string, string, string>[] items)
            {
                var header = new Label
                {
                    Text = label,
                    Left = left,
                    Top = top,
                    Width = 220,
                    Height = 22,
                    ForeColor = Color.FromArgb(255, 126, 0),
                    Font = new Font(Font, FontStyle.Bold)
                };
                Controls.Add(header);

                for (var i = 0; i < items.Length; i++)
                {
                    var item = items[i];
                    var button = new Button
                    {
                        Text = item.Item1,
                        Left = left,
                        Top = top + 30 + (i * 34),
                        Width = 220,
                        Height = 29,
                        FlatStyle = FlatStyle.Flat,
                        BackColor = Color.FromArgb(48, 48, 48),
                        ForeColor = Color.White,
                        Tag = item
                    };
                    button.FlatAppearance.BorderColor = Color.FromArgb(90, 90, 90);
                    button.Click += ModeButtonClick;
                    Controls.Add(button);
                }
            }

            private void ModeButtonClick(object sender, EventArgs e)
            {
                var item = (Tuple<string, string, string>)((Button)sender).Tag;

                try
                {
                    if (item.Item2 == "fan")
                    {
                        ApplyFanMode(item.Item3);
                    }
                    else
                    {
                        ApplyPowerMode(item.Item3);
                    }

                    RefreshState();
                    status.Text = "Applied: " + item.Item2 + " " + item.Item1;
                }
                catch (Exception ex)
                {
                    status.Text = "Failed: " + item.Item2 + " " + item.Item1;
                    MessageBox.Show(this, ex.Message, "AORUS Control", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }

            private void RefreshState()
            {
                try
                {
                    using (var key = Registry.LocalMachine.OpenSubKey(SmartManagerKey))
                    {
                        if (key == null)
                        {
                            fanStatus.Text = "Fan: unknown";
                            powerStatus.Text = "Power: unknown";
                            return;
                        }

                        fanStatus.Text = "Fan: " + FanName(ToInt(key.GetValue("SMARTFAN"), -1));
                        powerStatus.Text = "Power: " + PowerName(ToInt(key.GetValue("AICPU"), -1));
                    }
                }
                catch
                {
                    fanStatus.Text = "Fan: unknown";
                    powerStatus.Text = "Power: unknown";
                }
            }

            public static void ApplyPowerMode(string mode)
            {
                var stage = PowerStage(mode);
                var asm = Assembly.LoadFrom(Path.Combine(ControlCenterDir, "AiBoost.dll"));
                var helper = asm.GetType("AiBoost.Helper", true);
                var method = helper.GetMethod("SetCpu", BindingFlags.Public | BindingFlags.Static);
                if (method == null)
                {
                    throw new InvalidOperationException("Could not find AiBoost.Helper.SetCpu(int).");
                }

                method.Invoke(null, new object[] { stage });

                using (var key = Registry.LocalMachine.CreateSubKey(SmartManagerKey))
                {
                    key.SetValue("AICPU", stage, RegistryValueKind.DWord);
                    key.SetValue("PRECPU", stage, RegistryValueKind.DWord);
                    key.SetValue("NotifyChange", 1, RegistryValueKind.DWord);
                    key.SetValue("AorusControlLastPowerMode", mode, RegistryValueKind.String);
                }
            }

            public static void ApplyFanMode(string mode)
            {
                var fan = FanSettings.ForMode(mode);
                var asm = Assembly.LoadFrom(Path.Combine(ControlCenterDir, "DeepFan.dll"));
                var helpers = asm.GetType("testUsercontrolDll.Helpers", true);

                InvokeHelper(helpers, "SetFanFixedStatus", false);
                InvokeHelper(helpers, "SetStepFanStatus", fan.Step);
                InvokeHelper(helpers, "SetAutoFanStatus", fan.Auto);
                InvokeHelper(helpers, "SetQuietMode", fan.Quiet);

                if (mode == "deep")
                {
                    InvokeHelper(helpers, "SetCurrentFanStep", (byte)0);
                }

                using (var key = Registry.LocalMachine.CreateSubKey(SmartManagerKey))
                {
                    key.SetValue("FanHotKey", 0, RegistryValueKind.DWord);
                    key.SetValue("SMARTFAN", fan.SmartFan, RegistryValueKind.DWord);
                    key.SetValue("PreviousFanMode", fan.SmartFan, RegistryValueKind.DWord);
                    key.SetValue("AIFan", fan.AiFan, RegistryValueKind.DWord);
                    key.SetValue("FanChange", 1, RegistryValueKind.DWord);
                    key.SetValue("NotifyChange", 1, RegistryValueKind.DWord);
                    key.SetValue("AorusControlLastFanMode", mode, RegistryValueKind.String);
                }
            }

            private static void InvokeHelper(Type helpers, string name, object value)
            {
                var method = helpers.GetMethod(name, BindingFlags.Public | BindingFlags.Static);
                if (method == null)
                {
                    throw new InvalidOperationException("Could not find DeepFan.Helpers." + name + ".");
                }

                method.Invoke(null, new[] { value });
            }

            private static int PowerStage(string mode)
            {
                switch (mode)
                {
                    case "eco": return 5;
                    case "normal": return 4;
                    case "sport": return 3;
                    case "sportplus": return 2;
                    case "boost": return 1;
                    default: throw new ArgumentException("Unknown power mode: " + mode);
                }
            }

            private static string PowerName(int stage)
            {
                switch (stage)
                {
                    case 5: return "Eco";
                    case 4: return "Normal";
                    case 3: return "Sport";
                    case 2: return "Sport+";
                    case 1: return "Boost";
                    default: return "unknown (" + stage + ")";
                }
            }

            private static string FanName(int mode)
            {
                switch (mode)
                {
                    case 0: return "Quiet";
                    case 1: return "Normal";
                    case 2: return "Gaming";
                    case 4: return "Deep";
                    default: return "unknown (" + mode + ")";
                }
            }

            private static int ToInt(object value, int fallback)
            {
                if (value == null)
                {
                    return fallback;
                }

                try
                {
                    return Convert.ToInt32(value);
                }
                catch
                {
                    return fallback;
                }
            }

            private sealed class FanSettings
            {
                public int SmartFan;
                public int AiFan;
                public bool Auto;
                public bool Step;
                public byte Quiet;

                public static FanSettings ForMode(string mode)
                {
                    switch (mode)
                    {
                        case "quiet":
                            return new FanSettings { SmartFan = 0, AiFan = 3, Auto = false, Step = false, Quiet = 1 };
                        case "normal":
                            return new FanSettings { SmartFan = 1, AiFan = 0, Auto = false, Step = false, Quiet = 0 };
                        case "gaming":
                            return new FanSettings { SmartFan = 2, AiFan = 1, Auto = true, Step = false, Quiet = 0 };
                        case "deep":
                            return new FanSettings { SmartFan = 4, AiFan = 4, Auto = false, Step = true, Quiet = 0 };
                        default:
                            throw new ArgumentException("Unknown fan mode: " + mode);
                    }
                }
            }
        }
    }
}
