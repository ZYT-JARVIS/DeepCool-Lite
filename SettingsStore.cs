using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace DeepCoolLite
{
    public sealed class AppSettings
    {
        public MetricKind LeftMetric = MetricKind.CpuTemp;
        public MetricKind TopRightMetric = MetricKind.CpuPower;
        public MetricKind BottomRightMetric = MetricKind.GpuPower;
        public int IntervalMs = 1000;
        public int RotateDeg = 0;
        public int BrightnessPct = 100;
        public bool SilentStart = false;

        public static AppSettings Load(string path)
        {
            var cfg = new AppSettings();
            if (!File.Exists(path)) return cfg;
            try
            {
                foreach (string rawLine in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    MetricKind mk;
                    int iv;
                    bool bv;
                    if (key == "LeftMetric" && Enum.TryParse(val, true, out mk)) cfg.LeftMetric = mk;
                    else if (key == "TopRightMetric" && Enum.TryParse(val, true, out mk)) cfg.TopRightMetric = mk;
                    else if (key == "BottomRightMetric" && Enum.TryParse(val, true, out mk)) cfg.BottomRightMetric = mk;
                    else if (key == "IntervalMs" && int.TryParse(val, out iv) && (iv == 500 || iv == 1000 || iv == 2000)) cfg.IntervalMs = iv;
                    else if (key == "RotateDeg" && int.TryParse(val, out iv) && (iv == 0 || iv == 180)) cfg.RotateDeg = iv;
                    else if (key == "BrightnessPct" && int.TryParse(val, out iv)) cfg.BrightnessPct = Math.Max(0, Math.Min(100, iv));
                    else if (key == "SilentStart" && bool.TryParse(val, out bv)) cfg.SilentStart = bv;
                }
            }
            catch { }
            return cfg;
        }

        public void Save(string path)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("LeftMetric=" + LeftMetric);
                sb.AppendLine("TopRightMetric=" + TopRightMetric);
                sb.AppendLine("BottomRightMetric=" + BottomRightMetric);
                sb.AppendLine("IntervalMs=" + IntervalMs);
                sb.AppendLine("RotateDeg=" + RotateDeg);
                sb.AppendLine("BrightnessPct=" + BrightnessPct);
                sb.AppendLine("SilentStart=" + SilentStart);
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }

    public static class AutoStartManager
    {
        const string TaskName = "DeepCoolLite";

        public static bool IsEnabled()
        {
            int code = RunSchtasks("/Query /TN \"" + TaskName + "\"");
            return code == 0;
        }

        public static bool SetEnabled(bool enable, string exePath, bool silentStart, out string error)
        {
            error = null;
            if (!enable)
            {
                int delCode = RunSchtasks("/Delete /TN \"" + TaskName + "\" /F");
                if (delCode != 0 && IsEnabled())
                {
                    error = "移除开机自启动计划任务失败";
                    return false;
                }
                return true;
            }

            // Use Task Scheduler XML so we get:
            // - HighestAvailable (required by PawnIO without UAC prompt at logon)
            // - AllowStartIfOnBatteries & DisallowStartIfOnBatteries=false
            // - ExecutionTimeLimit=PT0S (no 72-hour auto-kill!)
            // - WorkingDirectory set cleanly
            string workDir = Path.GetDirectoryName(exePath) ?? "";
            string argsXml = silentStart ? "<Arguments>--silent</Arguments>" : "";
            string xml = string.Format(
@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>false</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{0}</Command>
      {1}
      <WorkingDirectory>{2}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>",
                EscapeXml(exePath),
                argsXml,
                EscapeXml(workDir));

            string tmpXml = Path.Combine(Path.GetTempPath(), "DeepCoolLite_Task.xml");
            try
            {
                File.WriteAllText(tmpXml, xml, Encoding.Unicode);
                int code = RunSchtasks("/Create /TN \"" + TaskName + "\" /XML \"" + tmpXml + "\" /F");
                if (code != 0)
                {
                    error = "创建开机自启动计划任务失败 (错误码 " + code + ")";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
            finally
            {
                try { if (File.Exists(tmpXml)) File.Delete(tmpXml); } catch { }
            }
        }

        static string EscapeXml(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        static int RunSchtasks(string args)
        {
            try
            {
                var psi = new ProcessStartInfo("schtasks.exe", args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    p.WaitForExit(4000);
                    return p.ExitCode;
                }
            }
            catch
            {
                return -1;
            }
        }
    }
}
