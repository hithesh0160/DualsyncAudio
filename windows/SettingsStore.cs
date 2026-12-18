using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace DualSyncAudio
{
    internal sealed class AppSettings
    {
        public int SignedDelayMs = 150;
        public int LaptopGainPercent = 100;
        public bool AutoSetDefault = true;
        public bool MinimizeToTray = true;
        public string PreferredBluetoothName = string.Empty;
        public string PreferredLaptopName = string.Empty;
    }

    internal static class SettingsStore
    {
        private static string SettingsPath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "DualSyncAudio");
                return Path.Combine(dir, "settings.ini");
            }
        }

        public static AppSettings Load()
        {
            var settings = new AppSettings();
            try
            {
                string path = SettingsPath;
                if (!File.Exists(path))
                {
                    return settings;
                }

                foreach (string rawLine in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("#"))
                    {
                        continue;
                    }

                    int idx = line.IndexOf('=');
                    if (idx <= 0)
                    {
                        continue;
                    }

                    string key = line.Substring(0, idx).Trim();
                    string val = line.Substring(idx + 1).Trim();

                    if (key == "SignedDelayMs" || key == "DelayMs")
                    {
                        int parsed;
                        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                        {
                            settings.SignedDelayMs = Math.Max(-350, Math.Min(450, parsed));
                        }
                    }
                    else if (key == "LaptopGainPercent")
                    {
                        int parsed;
                        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                        {
                            settings.LaptopGainPercent = Math.Max(0, Math.Min(200, parsed));
                        }
                    }
                    else if (key == "AutoSetDefault")
                    {
                        bool parsed;
                        if (bool.TryParse(val, out parsed))
                        {
                            settings.AutoSetDefault = parsed;
                        }
                    }
                    else if (key == "MinimizeToTray")
                    {
                        bool parsed;
                        if (bool.TryParse(val, out parsed))
                        {
                            settings.MinimizeToTray = parsed;
                        }
                    }
                    else if (key == "PreferredBluetoothName" || key == "PreferredSourceName")
                    {
                        settings.PreferredBluetoothName = val;
                    }
                    else if (key == "PreferredLaptopName" || key == "PreferredTargetName")
                    {
                        settings.PreferredLaptopName = val;
                    }
                }
            }
            catch
            {
            }

            return settings;
        }

        public static void Save(AppSettings settings)
        {
            try
            {
                string path = SettingsPath;
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var sb = new StringBuilder();
                sb.AppendLine("SignedDelayMs=" + settings.SignedDelayMs.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("LaptopGainPercent=" + settings.LaptopGainPercent.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("AutoSetDefault=" + settings.AutoSetDefault.ToString());
                sb.AppendLine("MinimizeToTray=" + settings.MinimizeToTray.ToString());
                sb.AppendLine("PreferredBluetoothName=" + (settings.PreferredBluetoothName ?? string.Empty));
                sb.AppendLine("PreferredLaptopName=" + (settings.PreferredLaptopName ?? string.Empty));

                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch
            {
            }
        }
    }
}
