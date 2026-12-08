using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Drawing;
using System.Diagnostics;
using System.Management;
using TrayIconLibrary;

namespace GpuIcon
{
    class CustomTrayIcon: TrayIcon
    {
        private CustomSettings settings;
        List<float> measurements = new List<float>();
        private Task<float> gpuUsageTask;

        public CustomTrayIcon()
        {
            settings = CustomSettings.Instance;

            SetUpdateInterval(settings.updateInterval);
            EnableIcon();
        }

        public override void ContextMenuSettings(object sender, EventArgs e)
        {
            new SettingsForm().ShowDialog();
            SetUpdateInterval(settings.updateInterval);
            UpdateIconTick();
        }

        private List<GpuAdapter> adapters;
        private DateTime adaptersTime = DateTime.MinValue;
        private volatile string selectedAdapterName;

        private List<GpuAdapter> GetAdapters(bool forceRefresh)
        {
            // LUIDs can change after a reboot or driver reset, so re-enumerate now and then
            if (forceRefresh || adapters == null || (DateTime.Now - adaptersTime).TotalSeconds > 60)
            {
                adapters = GpuAdapters.Enumerate();
                adaptersTime = DateTime.Now;
            }
            return adapters;
        }

        private List<GpuAdapter> FindAdapters(string gpuName)
        {
            Func<List<GpuAdapter>, List<GpuAdapter>> match = list => list
                .Where(a => a.Name.IndexOf(gpuName, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();
            var found = match(GetAdapters(false));
            if (found.Count == 0)
            {
                found = match(GetAdapters(true));
            }
            return found;
        }

        public float GetGpuUsage(string gpuName)
        {
            // Load per engine (e.g. "luid_..._phys_0_eng_2_engtype_Compute 0"), summed over processes.
            // Like Task Manager, the GPU's load is its busiest engine, so compute work (e.g. LLMs) counts too.
            var engineLoads = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

            List<string> luidTags = null;
            if (!String.IsNullOrWhiteSpace(gpuName))
            {
                var found = FindAdapters(gpuName.Trim());
                if (found.Count == 0)
                {
                    selectedAdapterName = null;
                    throw new InvalidOperationException(String.Format("No GPU matching \"{0}\" (check Settings)", gpuName.Trim()));
                }
                selectedAdapterName = found[0].Name;
                luidTags = found.Select(a => a.LuidTag).ToList();
            }
            else
            {
                selectedAdapterName = null;
            }

            using (var searcher = new ManagementObjectSearcher(
                "SELECT Name, UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine"))
            using (var results = searcher.Get())
            {
                foreach (ManagementObject obj in results)
                {
                    try
                    {
                        string instanceName = obj["Name"]?.ToString() ?? "";

                        if (luidTags != null && !luidTags.Any(tag => instanceName.IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            continue; // counter belongs to another GPU
                        }

                        int luidStart = instanceName.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
                        object utilValue = obj["UtilizationPercentage"];
                        if (luidStart >= 0 && utilValue != null)
                        {
                            string engine = instanceName.Substring(luidStart); // drop the "pid_N_" prefix
                            float load;
                            engineLoads.TryGetValue(engine, out load);
                            engineLoads[engine] = load + Convert.ToSingle(utilValue);
                        }
                    }
                    finally
                    {
                        obj.Dispose();
                    }
                }
            }

            float busiest = engineLoads.Count > 0 ? engineLoads.Values.Max() : 0;
            return Math.Min(busiest, 100);
        }

        private void StartMeasurement()
        {
            // read the setting on the UI thread, measure in the background
            string gpuName = settings.gpuName;
            gpuUsageTask = Task.Run(() => GetGpuUsage(gpuName));
        }

        public override void UpdateIconTick(object sender = null, EventArgs e = null)
        {
            float? newValue = null;
            if (gpuUsageTask != null)
            {
                if (!gpuUsageTask.IsCompleted)
                {
                    return;
                }
                try
                {
                    newValue = gpuUsageTask.GetAwaiter().GetResult();
                }
                catch (Exception error) when (IsCounterError(error) || error is ManagementException)
                {
                    StartMeasurement();
                    ShowCounterUnavailable("GPU", error, settings.foregroundColor, settings.backgroundColor, settings.borderColor);
                    return;
                }
            }
            StartMeasurement();

            Color foregroundColor = settings.foregroundColor;
            Color backgroundColor = settings.backgroundColor;
            Color borderColor = settings.borderColor;

            int pointWidth = WidthSingleMeasurement();

            int iconSize = GetTrayIconsSize();
            int borderWidth = 1;
            using (Bitmap bitmap = new Bitmap(iconSize, iconSize))
            {
                using (Graphics graphics = Graphics.FromImage(bitmap))
                using (Pen foregroundPen = new Pen(foregroundColor, pointWidth))
                using (Pen borderPen = new Pen(borderColor, borderWidth))
                {
                    graphics.Clear(backgroundColor);

                    if (newValue.HasValue)
                    {
                        measurements.Add(newValue.Value);
                    }
                    if (measurements.Count > (bitmap.Width / pointWidth))
                    {
                        measurements.RemoveAt(0);
                    }

                    for (int i = measurements.Count - 1; i >= 0; i--)
                    {
                        float value = measurements[i];
                        var pos = bitmap.Width - (measurements.Count - 1 - i) * pointWidth;

                        graphics.DrawLine(foregroundPen, pos, bitmap.Height, pos, bitmap.Height - bitmap.Height * value / 100);
                    }

                    graphics.DrawRectangle(borderPen, 0, 0, (int)bitmap.Width - borderWidth, (int)bitmap.Height - borderWidth);

                    graphics.Save();
                    string tooltip = newValue.HasValue
                        ? String.Format("GPU: {0:F0}%\nAvg: {1:F0}%", newValue.Value, measurements.Average())
                        : "GPU: Measuring...";
                    string adapterName = selectedAdapterName;
                    if (adapterName != null)
                    {
                        // name last, so the library's 63-char tooltip cut only shortens the name
                        tooltip += "\n" + adapterName;
                    }
                    ChangeIcon(bitmap, tooltip);
                }
            }
        }

        public override void IconHovered()
        {
        }

        public override void IconMouseDoubleClickAction()
        {
            Task.Run(() => Utils.StartProgram("taskmgr.exe"));
        }

        public override void IconMouseClickAction()
        {
        }
    }
}
