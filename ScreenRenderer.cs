using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

namespace DeepCoolLite
{
    public enum MetricKind
    {
        CpuTemp,
        CpuPower,
        CpuUsage,
        GpuPower,
        GpuTemp,
        GpuUsage,
        RamUsage
    }

    public sealed class ScreenRenderer : IDisposable
    {
        readonly Bitmap _bgBmp;
        readonly Bitmap _cpuIcon;
        readonly Bitmap _gpuIcon;
        readonly Bitmap _ramIcon;
        readonly PrivateFontCollection _fonts = new PrivateFontCollection();
        readonly FontFamily _jzfsFamily;

        readonly Font _bigNumFont;
        readonly Font _bigUnitFont;
        readonly Font _medNumFont;
        readonly Font _medUnitFont;
        readonly Font _labelFont;

        readonly SolidBrush _whiteBrush = new SolidBrush(Color.FromArgb(255, 245, 248, 252));
        readonly SolidBrush _labelBrush = new SolidBrush(Color.FromArgb(255, 212, 218, 226));
        readonly SolidBrush _barOffBrush = new SolidBrush(Color.FromArgb(255, 62, 65, 70));
        readonly SolidBrush _barCyanBrush = new SolidBrush(Color.FromArgb(255, 96, 224, 232));
        readonly SolidBrush _barOrangeBrush = new SolidBrush(Color.FromArgb(255, 255, 170, 64));
        readonly SolidBrush _barRedBrush = new SolidBrush(Color.FromArgb(255, 255, 76, 76));

        public ScreenRenderer(string assetsDir)
        {
            _bgBmp = LoadBitmapSafe(Path.Combine(assetsDir, "horizontal_bg-3de67705.png"));
            _cpuIcon = LoadBitmapSafe(Path.Combine(assetsDir, "cpu_icon-c8b12615.png"));
            _gpuIcon = LoadBitmapSafe(Path.Combine(assetsDir, "gpu_icon-de35f822.png"));
            _ramIcon = LoadBitmapSafe(Path.Combine(assetsDir, "ram_icon-f8bb167b.png"));

            string regFont = Path.Combine(assetsDir, "JZFSSans-Regular-ad9b52af.otf");
            string semiFont = Path.Combine(assetsDir, "JZFSSans-SemiBold-c3a8a050.otf");
            if (File.Exists(regFont)) _fonts.AddFontFile(regFont);
            if (File.Exists(semiFont)) _fonts.AddFontFile(semiFont);

            _jzfsFamily = _fonts.Families.Length > 0 ? _fonts.Families[0] : new FontFamily("Segoe UI");

            _bigNumFont  = new Font(_jzfsFamily, 64f, FontStyle.Regular, GraphicsUnit.Pixel);
            _bigUnitFont = new Font(_jzfsFamily, 16.5f, FontStyle.Bold, GraphicsUnit.Pixel);
            _medNumFont  = new Font(_jzfsFamily, 37f, FontStyle.Regular, GraphicsUnit.Pixel);
            _medUnitFont = new Font(_jzfsFamily, 13f, FontStyle.Bold, GraphicsUnit.Pixel);
            _labelFont   = new Font(_jzfsFamily, 11f, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        static Bitmap LoadBitmapSafe(string path)
        {
            if (!File.Exists(path)) return null;
            using (var tmp = Image.FromFile(path))
                return new Bitmap(tmp);
        }

        public void RenderFrame(Bitmap target, SensorSnapshot s, MetricKind leftMetric, MetricKind topRightMetric, MetricKind bottomRightMetric, int rotateDeg, int brightnessPct = 100)
        {
            using (Graphics g = Graphics.FromImage(target))
            {
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;

                // 1. Official DeepCool grid + white circuit divider background
                if (_bgBmp != null)
                {
                    g.DrawImage(_bgBmp, 0, 0, DeepCoolUsb.ScreenWidth, DeepCoolUsb.ScreenHeight);
                }
                else
                {
                    g.Clear(Color.Black);
                }

                // 2. Left Main Block (matches official DeepCool LM-Series pixel layout)
                DrawLeftMainBlock(g, s, leftMetric);

                // 3. Top-Right Block (e.g. CPU Power)
                DrawSmallRightBlock(g, s, topRightMetric, 213f, 38f, 87f);

                // 4. Bottom-Right Block (e.g. GPU Power)
                DrawSmallRightBlock(g, s, bottomRightMetric, 213f, 147f, 195f);

                // 5. Smooth brightness dimming (100% = full brightness, 0% = screen blacked out)
                int br = Math.Max(0, Math.Min(100, brightnessPct));
                if (br < 100)
                {
                    int alpha = (int)Math.Round((100 - br) * 2.55);
                    using (var dimBrush = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0)))
                    {
                        g.FillRectangle(dimBrush, 0, 0, DeepCoolUsb.ScreenWidth, DeepCoolUsb.ScreenHeight);
                    }
                }
            }

            int deg = ((rotateDeg % 360) + 360) % 360;
            if (deg == 180) target.RotateFlip(RotateFlipType.Rotate180FlipNone);
        }

        void DrawLeftMainBlock(Graphics g, SensorSnapshot s, MetricKind metric)
        {
            string valStr, unit, label;
            Bitmap icon;
            int barLevel;
            GetMetricDisplay(s, metric, out valStr, out unit, out label, out icon, out barLevel);

            using (var sf = StringFormat.GenericTypographic)
            {
                sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                SizeF numSize = g.MeasureString(valStr, _bigNumFont, 300, sf);

                float numX = 33f;
                float numY = 82f;
                if (valStr.Length >= 3)
                {
                    // Slightly shift left for 3-digit values (e.g. 125W / 100%)
                    numX = 20f;
                }

                g.DrawString(valStr, _bigNumFont, _whiteBrush, numX, numY, sf);

                // Unit aligned near baseline to the right of the big number
                float unitX = numX + numSize.Width + 6f;
                float unitY = numY + numSize.Height - 28f;
                g.DrawString(unit, _bigUnitFont, _whiteBrush, unitX, unitY, sf);

                // Icon + label underneath
                float labelY = 154f;
                float iconX = 33f;
                if (icon != null)
                {
                    g.DrawImage(icon, iconX, labelY, 14f, 14f);
                }
                g.DrawString(label, _labelFont, _labelBrush, iconX + 19f, labelY + 0.5f, sf);
            }

            // 5-segment vertical thermal/load indicator next to the center divider line
            int segX = 178;
            int topY = 51;
            int segW = 8;
            int segH = 7;
            int gap = 3;

            Brush activeBrush = _barCyanBrush;
            if (barLevel >= 5) activeBrush = _barRedBrush;
            else if (barLevel == 4) activeBrush = _barOrangeBrush;

            for (int seg = 0; seg < 5; seg++)
            {
                // seg 0 is top (level 5), seg 4 is bottom (level 1)
                int segRank = 5 - seg;
                bool lit = segRank <= barLevel;
                int y = topY + seg * (segH + gap);
                g.FillRectangle(lit ? activeBrush : _barOffBrush, segX, y, segW, segH);
            }
        }

        void DrawSmallRightBlock(Graphics g, SensorSnapshot s, MetricKind metric, float x, float numY, float labelY)
        {
            string valStr, unit, label;
            Bitmap icon;
            int barLevel;
            GetMetricDisplay(s, metric, out valStr, out unit, out label, out icon, out barLevel);

            using (var sf = StringFormat.GenericTypographic)
            {
                sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                SizeF numSize = g.MeasureString(valStr, _medNumFont, 150, sf);

                g.DrawString(valStr, _medNumFont, _whiteBrush, x, numY, sf);
                float unitGap = valStr.Length >= 3 ? 3f : 5f;
                g.DrawString(unit, _medUnitFont, _whiteBrush, x + numSize.Width + unitGap, numY + numSize.Height - 19f, sf);

                if (icon != null)
                {
                    g.DrawImage(icon, x, labelY, 14f, 14f);
                }
                g.DrawString(label, _labelFont, _labelBrush, x + 19f, labelY + 0.5f, sf);
            }
        }

        void GetMetricDisplay(SensorSnapshot s, MetricKind m, out string val, out string unit, out string label, out Bitmap icon, out int barLevel)
        {
            switch (m)
            {
                case MetricKind.CpuTemp:
                    val = s.CpuTempC.ToString();
                    unit = "℃";
                    label = "CPU TEMP";
                    icon = _cpuIcon;
                    barLevel = s.CpuTempC < 40 ? 2 : (s.CpuTempC < 55 ? 2 : (s.CpuTempC < 70 ? 3 : (s.CpuTempC < 85 ? 4 : 5)));
                    if (s.CpuTempC < 32) barLevel = 1;
                    break;
                case MetricKind.CpuPower:
                    val = s.CpuPowerW.ToString();
                    unit = "W";
                    label = "CPU Power";
                    icon = _cpuIcon;
                    barLevel = Math.Max(1, Math.Min(5, (s.CpuPowerW / 35) + 1));
                    break;
                case MetricKind.CpuUsage:
                    val = s.CpuUsagePct.ToString();
                    unit = "%";
                    label = "CPU Usage";
                    icon = _cpuIcon;
                    barLevel = Math.Max(1, Math.Min(5, (s.CpuUsagePct / 20) + 1));
                    break;
                case MetricKind.GpuPower:
                    val = s.GpuPowerW.ToString();
                    unit = "W";
                    label = "GPU Power";
                    icon = _gpuIcon;
                    barLevel = Math.Max(1, Math.Min(5, (s.GpuPowerW / 40) + 1));
                    break;
                case MetricKind.GpuTemp:
                    val = s.GpuTempC.ToString();
                    unit = "℃";
                    label = "GPU TEMP";
                    icon = _gpuIcon;
                    barLevel = s.GpuTempC < 45 ? 1 : (s.GpuTempC < 60 ? 2 : (s.GpuTempC < 72 ? 3 : (s.GpuTempC < 82 ? 4 : 5)));
                    break;
                case MetricKind.GpuUsage:
                    val = s.GpuUsagePct.ToString();
                    unit = "%";
                    label = "GPU Usage";
                    icon = _gpuIcon;
                    barLevel = Math.Max(1, Math.Min(5, (s.GpuUsagePct / 20) + 1));
                    break;
                default:
                    val = s.RamUsagePct.ToString();
                    unit = "%";
                    label = "RAM Usage";
                    icon = _ramIcon ?? _cpuIcon;
                    barLevel = Math.Max(1, Math.Min(5, (s.RamUsagePct / 20) + 1));
                    break;
            }
        }

        public void Dispose()
        {
            if (_bgBmp != null) _bgBmp.Dispose();
            if (_cpuIcon != null) _cpuIcon.Dispose();
            if (_gpuIcon != null) _gpuIcon.Dispose();
            if (_ramIcon != null) _ramIcon.Dispose();
            _bigNumFont.Dispose();
            _bigUnitFont.Dispose();
            _medNumFont.Dispose();
            _medUnitFont.Dispose();
            _labelFont.Dispose();
            _whiteBrush.Dispose();
            _labelBrush.Dispose();
            _barOffBrush.Dispose();
            _barCyanBrush.Dispose();
            _barOrangeBrush.Dispose();
            _barRedBrush.Dispose();
            _fonts.Dispose();
        }
    }
}
