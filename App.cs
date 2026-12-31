using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using WF = System.Windows.Forms;
using MediaColor = System.Windows.Media.Color;
using MediaBrushes = System.Windows.Media.Brushes;
using MediaBrush = System.Windows.Media.Brush;
using MediaFontFamily = System.Windows.Media.FontFamily;
using MediaPath = System.Windows.Shapes.Path;
using IOPath = System.IO.Path;

namespace DeepCoolLite
{
    public class MainWindow : Window
    {
        readonly HardwareSensors _sensors;
        readonly DeepCoolUsb _usb;
        readonly ScreenRenderer _renderer;
        readonly Bitmap _frameBmp = new Bitmap(DeepCoolUsb.ScreenWidth, DeepCoolUsb.ScreenHeight, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        readonly WriteableBitmap _previewWbm = new WriteableBitmap(DeepCoolUsb.ScreenWidth, DeepCoolUsb.ScreenHeight, 96, 96, PixelFormats.Bgra32, null);

        readonly DispatcherTimer _timer;
        readonly WF.NotifyIcon _trayIcon;
        readonly WF.ToolStripMenuItem _trayToggleItem;
        readonly bool _previewMode;
        readonly System.Drawing.Icon _customTrayIcon;
        readonly string _settingsPath;
        readonly AppSettings _settings;
        readonly EventWaitHandle _wakeupEvent;
        readonly Thread _wakeupThread;

        // Frozen brushes
        static readonly SolidColorBrush BrushGreen         = Freeze(new SolidColorBrush(MediaColor.FromRgb(76, 195, 138)));
        static readonly SolidColorBrush BrushAmber         = Freeze(new SolidColorBrush(MediaColor.FromRgb(235, 179, 66)));
        static readonly SolidColorBrush BrushRed           = Freeze(new SolidColorBrush(MediaColor.FromRgb(239, 100, 97)));
        static readonly SolidColorBrush BrushMuted         = Freeze(new SolidColorBrush(MediaColor.FromRgb(142, 149, 160)));
        static readonly SolidColorBrush BrushTextPrimary   = Freeze(new SolidColorBrush(MediaColor.FromRgb(243, 243, 243)));
        static readonly SolidColorBrush BrushTextSecondary = Freeze(new SolidColorBrush(MediaColor.FromRgb(154, 158, 166)));
        static readonly SolidColorBrush BrushAccentCyan    = Freeze(new SolidColorBrush(MediaColor.FromRgb(96, 205, 255)));
        static readonly SolidColorBrush BrushCardBg        = Freeze(new SolidColorBrush(MediaColor.FromArgb(18, 255, 255, 255)));
        static readonly SolidColorBrush BrushCardBorder    = Freeze(new SolidColorBrush(MediaColor.FromArgb(24, 255, 255, 255)));
        static readonly SolidColorBrush BrushSubTileBg     = Freeze(new SolidColorBrush(MediaColor.FromArgb(12, 255, 255, 255)));
        static readonly SolidColorBrush BrushSubTileBorder = Freeze(new SolidColorBrush(MediaColor.FromArgb(18, 255, 255, 255)));

        // UI controls
        readonly TextBlock _usbStatusText;
        readonly Border _usbStatusDot;
        readonly Slider _brightnessSlider;
        readonly TextBlock _brightnessValText;
        readonly ComboBox _leftBox;
        readonly ComboBox _topRightBox;
        readonly ComboBox _bottomRightBox;
        readonly ComboBox _intervalBox;
        readonly ComboBox _rotateBox;

        // Settings overlay controls
        readonly Grid _settingsOverlay;
        readonly CheckBox _autoStartToggle;
        readonly CheckBox _silentStartToggle;
        readonly TextBlock _settingsStatusText;
        bool _suppressToggleEvents;

        SensorSnapshot _lastSnap;
        long _lastSliderPushTicks;
        bool _pushEnabled = true;
        bool _reallyExit = false;
        bool _initializing = true;

        static readonly MetricChoice[] MetricChoices = new MetricChoice[]
        {
            new MetricChoice(MetricKind.CpuTemp,  "CPU 温度 (℃)"),
            new MetricChoice(MetricKind.CpuPower, "CPU 功耗 (W)"),
            new MetricChoice(MetricKind.CpuUsage, "CPU 占用 (%)"),
            new MetricChoice(MetricKind.GpuPower, "GPU 功耗 (W)"),
            new MetricChoice(MetricKind.GpuTemp,  "GPU 温度 (℃)"),
            new MetricChoice(MetricKind.GpuUsage, "GPU 占用 (%)"),
            new MetricChoice(MetricKind.RamUsage, "内存占用 (%)"),
        };

        class MetricChoice
        {
            public MetricKind Kind;
            public string Title;
            public MetricChoice(MetricKind k, string t) { Kind = k; Title = t; }
            public override string ToString() { return Title; }
        }

        // Authentic Windows 11 Fluent Dark ControlTemplates
        const string FluentResourcesXaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">

    <Style x:Key=""FluentComboBoxItemStyle"" TargetType=""{x:Type ComboBoxItem}"">
        <Setter Property=""Foreground"" Value=""#F3F3F3""/>
        <Setter Property=""FontSize"" Value=""13""/>
        <Setter Property=""Height"" Value=""32""/>
        <Setter Property=""Padding"" Value=""10,0,12,0""/>
        <Setter Property=""HorizontalContentAlignment"" Value=""Left""/>
        <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
        <Setter Property=""SnapsToDevicePixels"" Value=""True""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type ComboBoxItem}"">
                    <Border x:Name=""Bd"" Background=""Transparent"" CornerRadius=""4"" Margin=""0,1"" Padding=""{TemplateBinding Padding}"">
                        <Grid>
                            <Border x:Name=""SelectionPill"" Width=""3"" Height=""16"" CornerRadius=""1.5""
                                    Background=""#60CDFF"" HorizontalAlignment=""Left"" Margin=""-6,0,0,0""
                                    Visibility=""Collapsed""/>
                            <ContentPresenter VerticalAlignment=""Center"" HorizontalAlignment=""Left"" Margin=""4,0,0,0""/>
                        </Grid>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsHighlighted"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""#16FFFFFF""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""#14FFFFFF""/>
                            <Setter TargetName=""SelectionPill"" Property=""Visibility"" Value=""Visible""/>
                        </Trigger>
                        <MultiTrigger>
                            <MultiTrigger.Conditions>
                                <Condition Property=""IsSelected"" Value=""True""/>
                                <Condition Property=""IsHighlighted"" Value=""True""/>
                            </MultiTrigger.Conditions>
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""#1FFFFFFF""/>
                        </MultiTrigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""FluentComboBoxStyle"" TargetType=""{x:Type ComboBox}"">
        <Setter Property=""Foreground"" Value=""#F3F3F3""/>
        <Setter Property=""Background"" Value=""#0FFFFFFF""/>
        <Setter Property=""BorderBrush"" Value=""#1CFFFFFF""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Height"" Value=""32""/>
        <Setter Property=""FontSize"" Value=""13""/>
        <Setter Property=""SnapsToDevicePixels"" Value=""True""/>
        <Setter Property=""ItemContainerStyle"" Value=""{StaticResource FluentComboBoxItemStyle}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type ComboBox}"">
                    <Grid>
                        <ToggleButton x:Name=""ToggleBtn"" Focusable=""False"" ClickMode=""Press""
                                      IsChecked=""{Binding Path=IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}"">
                            <ToggleButton.Template>
                                <ControlTemplate TargetType=""{x:Type ToggleButton}"">
                                    <Border x:Name=""MainBorder""
                                            Background=""{Binding Background, RelativeSource={RelativeSource AncestorType=ComboBox}}""
                                            BorderBrush=""{Binding BorderBrush, RelativeSource={RelativeSource AncestorType=ComboBox}}""
                                            BorderThickness=""1""
                                            CornerRadius=""4""
                                            SnapsToDevicePixels=""True"">
                                        <Grid>
                                            <Grid.ColumnDefinitions>
                                                <ColumnDefinition Width=""*""/>
                                                <ColumnDefinition Width=""28""/>
                                            </Grid.ColumnDefinitions>
                                            <Border Grid.ColumnSpan=""2"" Height=""1"" VerticalAlignment=""Top""
                                                    Background=""#14FFFFFF"" Margin=""1,0""/>
                                            <Path x:Name=""Chevron"" Grid.Column=""1""
                                                  Data=""M 0 0 L 4 4 L 8 0""
                                                  Stroke=""#C8CCD4"" StrokeThickness=""1.3""
                                                  StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round"" StrokeLineJoin=""Round""
                                                  HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                                        </Grid>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property=""IsMouseOver"" Value=""True"">
                                            <Setter TargetName=""MainBorder"" Property=""Background"" Value=""#18FFFFFF""/>
                                            <Setter TargetName=""MainBorder"" Property=""BorderBrush"" Value=""#28FFFFFF""/>
                                        </Trigger>
                                        <Trigger Property=""IsChecked"" Value=""True"">
                                            <Setter TargetName=""MainBorder"" Property=""Background"" Value=""#0CFFFFFF""/>
                                            <Setter TargetName=""MainBorder"" Property=""BorderBrush"" Value=""#60CDFF""/>
                                            <Setter TargetName=""Chevron"" Property=""Stroke"" Value=""#60CDFF""/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </ToggleButton.Template>
                        </ToggleButton>

                        <ContentPresenter x:Name=""ContentSite""
                                          IsHitTestVisible=""False""
                                          Content=""{TemplateBinding SelectionBoxItem}""
                                          ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}""
                                          Margin=""11,0,30,0""
                                          VerticalAlignment=""Center""
                                          HorizontalAlignment=""Left""/>

                        <Popup x:Name=""Popup""
                               Placement=""Bottom""
                               VerticalOffset=""4""
                               IsOpen=""{TemplateBinding IsDropDownOpen}""
                               AllowsTransparency=""True""
                               Focusable=""False""
                               PopupAnimation=""Fade"">
                            <Border x:Name=""DropDownBorder""
                                    MinWidth=""{TemplateBinding ActualWidth}""
                                    MaxHeight=""{TemplateBinding MaxDropDownHeight}""
                                    Background=""#2B2D33""
                                    BorderBrush=""#28FFFFFF""
                                    BorderThickness=""1""
                                    CornerRadius=""8""
                                    Padding=""4"">
                                <Border.Effect>
                                    <DropShadowEffect BlurRadius=""18"" ShadowDepth=""6"" Opacity=""0.45"" Color=""#000000""/>
                                </Border.Effect>
                                <ScrollViewer VerticalScrollBarVisibility=""Auto"" CanContentScroll=""True"">
                                    <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Contained""/>
                                </ScrollViewer>
                            </Border>
                        </Popup>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""FluentSliderRepeatButton"" TargetType=""{x:Type RepeatButton}"">
        <Setter Property=""OverridesDefaultStyle"" Value=""True""/>
        <Setter Property=""IsTabStop"" Value=""False""/>
        <Setter Property=""Focusable"" Value=""False""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type RepeatButton}"">
                    <Border Background=""Transparent"" Height=""20""/>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""FluentSliderStyle"" TargetType=""{x:Type Slider}"">
        <Setter Property=""Height"" Value=""22""/>
        <Setter Property=""IsMoveToPointEnabled"" Value=""True""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""SnapsToDevicePixels"" Value=""True""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type Slider}"">
                    <Grid VerticalAlignment=""Center"">
                        <Border Height=""4"" CornerRadius=""2"" Background=""#28FFFFFF"" VerticalAlignment=""Center""/>
                        <Track x:Name=""PART_Track"">
                            <Track.DecreaseRepeatButton>
                                <RepeatButton Command=""Slider.DecreaseLarge"" OverridesDefaultStyle=""True"" Focusable=""False"">
                                    <RepeatButton.Template>
                                        <ControlTemplate TargetType=""{x:Type RepeatButton}"">
                                            <Grid Height=""20"" Background=""Transparent"">
                                                <Border Height=""4"" CornerRadius=""2,0,0,2"" Background=""#60CDFF"" VerticalAlignment=""Center""/>
                                            </Grid>
                                        </ControlTemplate>
                                    </RepeatButton.Template>
                                </RepeatButton>
                            </Track.DecreaseRepeatButton>
                            <Track.IncreaseRepeatButton>
                                <RepeatButton Command=""Slider.IncreaseLarge"" Style=""{StaticResource FluentSliderRepeatButton}""/>
                            </Track.IncreaseRepeatButton>
                            <Track.Thumb>
                                <Thumb Width=""18"" Height=""18"" Focusable=""False"">
                                    <Thumb.Template>
                                        <ControlTemplate TargetType=""{x:Type Thumb}"">
                                            <Grid>
                                                <Ellipse x:Name=""OuterRing"" Width=""18"" Height=""18""
                                                         Fill=""#3E424A"" Stroke=""#32FFFFFF"" StrokeThickness=""1""/>
                                                <Ellipse x:Name=""InnerDot"" Width=""10"" Height=""10""
                                                         Fill=""#60CDFF""/>
                                            </Grid>
                                            <ControlTemplate.Triggers>
                                                <Trigger Property=""IsMouseOver"" Value=""True"">
                                                    <Setter TargetName=""InnerDot"" Property=""Width"" Value=""12""/>
                                                    <Setter TargetName=""InnerDot"" Property=""Height"" Value=""12""/>
                                                </Trigger>
                                                <Trigger Property=""IsDragging"" Value=""True"">
                                                    <Setter TargetName=""InnerDot"" Property=""Width"" Value=""8""/>
                                                    <Setter TargetName=""InnerDot"" Property=""Height"" Value=""8""/>
                                                    <Setter TargetName=""InnerDot"" Property=""Fill"" Value=""#4EBBE8""/>
                                                </Trigger>
                                            </ControlTemplate.Triggers>
                                        </ControlTemplate>
                                    </Thumb.Template>
                                </Thumb>
                            </Track.Thumb>
                        </Track>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""FluentSubtleButtonStyle"" TargetType=""{x:Type Button}"">
        <Setter Property=""Foreground"" Value=""#E8ECF2""/>
        <Setter Property=""Background"" Value=""#0EFFFFFF""/>
        <Setter Property=""BorderBrush"" Value=""#18FFFFFF""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Height"" Value=""28""/>
        <Setter Property=""Padding"" Value=""10,0""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""SnapsToDevicePixels"" Value=""True""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type Button}"">
                    <Border x:Name=""Bd"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{TemplateBinding BorderBrush}""
                            BorderThickness=""{TemplateBinding BorderThickness}""
                            CornerRadius=""4"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""#19FFFFFF""/>
                            <Setter TargetName=""Bd"" Property=""BorderBrush"" Value=""#28FFFFFF""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""#0AFFFFFF""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""FluentCloseIconButtonStyle"" TargetType=""{x:Type Button}"">
        <Setter Property=""Foreground"" Value=""#B8BEC8""/>
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Width"" Value=""28""/>
        <Setter Property=""Height"" Value=""28""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type Button}"">
                    <Border x:Name=""Bd"" Background=""{TemplateBinding Background}"" CornerRadius=""4"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""#18FFFFFF""/>
                            <Setter Property=""Foreground"" Value=""#FFFFFF""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""#10FFFFFF""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""FluentToggleSwitchStyle"" TargetType=""{x:Type CheckBox}"">
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""SnapsToDevicePixels"" Value=""True""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type CheckBox}"">
                    <Border x:Name=""Track"" Width=""40"" Height=""20"" CornerRadius=""10""
                            Background=""Transparent"" BorderBrush=""#8E94A0"" BorderThickness=""1.2"">
                        <Grid>
                            <Ellipse x:Name=""Knob"" Width=""12"" Height=""12"" Fill=""#C8CDD6""
                                     HorizontalAlignment=""Left"" VerticalAlignment=""Center"" Margin=""3,0,0,0""/>
                        </Grid>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""Track"" Property=""Background"" Value=""#12FFFFFF""/>
                            <Setter TargetName=""Knob"" Property=""Width"" Value=""13""/>
                            <Setter TargetName=""Knob"" Property=""Height"" Value=""13""/>
                        </Trigger>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter TargetName=""Track"" Property=""Background"" Value=""#60CDFF""/>
                            <Setter TargetName=""Track"" Property=""BorderBrush"" Value=""#60CDFF""/>
                            <Setter TargetName=""Knob"" Property=""Fill"" Value=""#0D1117""/>
                            <Setter TargetName=""Knob"" Property=""HorizontalAlignment"" Value=""Right""/>
                            <Setter TargetName=""Knob"" Property=""Margin"" Value=""0,0,3,0""/>
                        </Trigger>
                        <MultiTrigger>
                            <MultiTrigger.Conditions>
                                <Condition Property=""IsChecked"" Value=""True""/>
                                <Condition Property=""IsMouseOver"" Value=""True""/>
                            </MultiTrigger.Conditions>
                            <Setter TargetName=""Track"" Property=""Background"" Value=""#55BBE8""/>
                            <Setter TargetName=""Track"" Property=""BorderBrush"" Value=""#55BBE8""/>
                        </MultiTrigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

</ResourceDictionary>";

        static T Freeze<T>(T freezable) where T : Freezable
        {
            if (freezable.CanFreeze) freezable.Freeze();
            return freezable;
        }

        public MainWindow(bool previewMode = false, bool openSettingsInitially = false, EventWaitHandle wakeupEvent = null)
        {
            _previewMode = previewMode;
            _wakeupEvent = wakeupEvent;

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string assetsDir = IOPath.Combine(baseDir, "Assets");
            string logoPngPath = IOPath.Combine(assetsDir, "logo.png");
            string appIcoPath = IOPath.Combine(assetsDir, "app.ico");
            _settingsPath = IOPath.Combine(baseDir, "settings.ini");
            _settings = previewMode ? new AppSettings() : AppSettings.Load(_settingsPath);

            _renderer = new ScreenRenderer(assetsDir);
            if (!previewMode)
            {
                _sensors = new HardwareSensors(IOPath.Combine(baseDir, "Modules", "IntelMSR.bin"));
                _usb = new DeepCoolUsb();
            }

            // Load Windows 11 Fluent Dark styles
            var dict = (ResourceDictionary)XamlReader.Parse(FluentResourcesXaml);
            Resources.MergedDictionaries.Add(dict);

            Title = "DeepCool Lite";
            Width = 848;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new MediaFontFamily("Segoe UI Variable Text, Microsoft YaHei UI, Segoe UI");
            Foreground = BrushTextPrimary;
            Background = new SolidColorBrush(MediaColor.FromRgb(32, 32, 34));
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            // Set custom Fluent app icon on window titlebar & taskbar
            if (File.Exists(logoPngPath))
            {
                try
                {
                    var logoBitmap = new BitmapImage();
                    logoBitmap.BeginInit();
                    logoBitmap.CacheOption = BitmapCacheOption.OnLoad;
                    logoBitmap.UriSource = new Uri(logoPngPath, UriKind.Absolute);
                    logoBitmap.EndInit();
                    logoBitmap.Freeze();
                    Icon = logoBitmap;
                }
                catch { }
            }

            SourceInitialized += (s, e) => ApplyWin11FluentBackdrop();

            // Outer host grid so Settings ContentDialog can float cleanly over the entire window
            var hostGrid = new Grid();

            // ---------------------------------------------------------
            // Main Body (Header Row Removed — Clean Direct 2-Column Stage)
            // ---------------------------------------------------------
            var body = new Grid { Margin = new Thickness(24, 18, 24, 22) };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(372) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // --- Left Column: Hero Preview Card + Brightness Slider ---
            var previewCard = new Border
            {
                Background = BrushCardBg,
                BorderBrush = BrushCardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16),
                VerticalAlignment = VerticalAlignment.Stretch
            };
            var previewStack = new StackPanel();

            // Card Header: Title + Compact Live Connection Status Pill
            var previewHdr = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            previewHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            previewHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            previewHdr.Children.Add(new TextBlock
            {
                Text = "实时画面预览",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushTextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });

            var statusChip = new Border
            {
                Background = BrushSubTileBg,
                BorderBrush = BrushSubTileBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(9, 3, 10, 3),
                VerticalAlignment = VerticalAlignment.Center
            };
            var statusRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _usbStatusDot = new Border
            {
                Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5),
                Background = BrushAmber,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _usbStatusText = new TextBlock
            {
                Text = "正在连接...",
                FontSize = 11.5,
                Foreground = BrushTextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };
            statusRow.Children.Add(_usbStatusDot);
            statusRow.Children.Add(_usbStatusText);
            statusChip.Child = statusRow;
            Grid.SetColumn(statusChip, 1);
            previewHdr.Children.Add(statusChip);
            previewStack.Children.Add(previewHdr);

            // Hardware LCD Bezel with properly clipped rounded corners
            var previewImg = new System.Windows.Controls.Image
            {
                Source = _previewWbm,
                Width = 320,
                Height = 240,
                Stretch = Stretch.Fill,
                SnapsToDevicePixels = true,
                Clip = new RectangleGeometry(new Rect(0, 0, 320, 240), 6, 6)
            };
            RenderOptions.SetBitmapScalingMode(previewImg, BitmapScalingMode.HighQuality);

            var bezel = new Border
            {
                Background = new SolidColorBrush(MediaColor.FromRgb(14, 15, 18)),
                BorderBrush = new SolidColorBrush(MediaColor.FromArgb(46, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(8),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = previewImg
            };
            previewStack.Children.Add(bezel);

            // Brightness Slider Card
            var brightBox = new Border
            {
                Background = BrushSubTileBg,
                BorderBrush = BrushSubTileBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(14, 11, 14, 10),
                Margin = new Thickness(0, 14, 0, 0)
            };
            var brightStack = new StackPanel();

            var brightHdr = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            brightHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            brightHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var brightLabelRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var sunIcon = MakeVectorIcon("M 7 4 A 3 3 0 1 0 7 10 A 3 3 0 1 0 7 4 Z M 7 1 L 7 2.2 M 7 11.8 L 7 13 M 1 7 L 2.2 7 M 11.8 7 L 13 7 M 2.8 2.8 L 3.7 3.7 M 10.3 10.3 L 11.2 11.2 M 11.2 2.8 L 10.3 3.7 M 3.7 10.3 L 2.8 11.2", BrushTextSecondary, 1.25);
            sunIcon.Width = 15;
            sunIcon.Height = 15;
            sunIcon.Margin = new Thickness(0, 0, 8, 0);
            brightLabelRow.Children.Add(sunIcon);
            brightLabelRow.Children.Add(new TextBlock
            {
                Text = "屏幕亮度",
                FontSize = 13,
                Foreground = BrushTextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(brightLabelRow, 0);
            brightHdr.Children.Add(brightLabelRow);

            _brightnessValText = new TextBlock
            {
                Text = _settings.BrightnessPct == 0 ? "息屏 (0%)" : (_settings.BrightnessPct + "%"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushAccentCyan,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_brightnessValText, 1);
            brightHdr.Children.Add(_brightnessValText);
            brightStack.Children.Add(brightHdr);

            _brightnessSlider = new Slider
            {
                Style = (Style)FindResource("FluentSliderStyle"),
                Minimum = 0,
                Maximum = 100,
                Value = _settings.BrightnessPct
            };
            _brightnessSlider.ValueChanged += (s, e) => OnBrightnessChanged((int)Math.Round(_brightnessSlider.Value));
            brightStack.Children.Add(_brightnessSlider);

            brightBox.Child = brightStack;
            previewStack.Children.Add(brightBox);

            previewCard.Child = previewStack;
            Grid.SetColumn(previewCard, 0);
            body.Children.Add(previewCard);

            // --- Right Column: Settings Header + SettingsCard Stack ---
            var settingsStack = new StackPanel { VerticalAlignment = VerticalAlignment.Top };

            // Top row of right column: "显示分区" heading on left + sleek Fluent "设置" button on right
            var rightTopHdr = new Grid { Margin = new Thickness(2, 0, 0, 8) };
            rightTopHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rightTopHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            rightTopHdr.Children.Add(new TextBlock
            {
                Text = "显示分区",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushTextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });

            var gearBtnContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            gearBtnContent.Children.Add(new TextBlock
            {
                Text = "\uE713",
                FontFamily = new MediaFontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 13.5,
                Foreground = BrushTextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 6, 0)
            });
            gearBtnContent.Children.Add(new TextBlock { Text = "设置", VerticalAlignment = VerticalAlignment.Center });

            var settingsBtn = new Button
            {
                Style = (Style)FindResource("FluentSubtleButtonStyle"),
                Content = gearBtnContent,
                ToolTip = "启动与托盘设置"
            };
            settingsBtn.Click += (s, e) => OpenSettingsOverlay();
            Grid.SetColumn(settingsBtn, 1);
            rightTopHdr.Children.Add(settingsBtn);
            settingsStack.Children.Add(rightTopHdr);

            _leftBox = AddSettingsComboCard(settingsStack, MakeZoneGlyph(0), "左侧主区", "大字主显与五段温度条",
                MetricChoices, FindMetricIndex(_settings.LeftMetric), () =>
                {
                    _settings.LeftMetric = ((MetricChoice)_leftBox.SelectedItem).Kind;
                    SaveSettings();
                    RefreshImmediate();
                });

            _topRightBox = AddSettingsComboCard(settingsStack, MakeZoneGlyph(1), "右上分区", "右上角次要监控项",
                MetricChoices, FindMetricIndex(_settings.TopRightMetric), () =>
                {
                    _settings.TopRightMetric = ((MetricChoice)_topRightBox.SelectedItem).Kind;
                    SaveSettings();
                    RefreshImmediate();
                });

            _bottomRightBox = AddSettingsComboCard(settingsStack, MakeZoneGlyph(2), "右下分区", "右下角次要监控项",
                MetricChoices, FindMetricIndex(_settings.BottomRightMetric), () =>
                {
                    _settings.BottomRightMetric = ((MetricChoice)_bottomRightBox.SelectedItem).Kind;
                    SaveSettings();
                    RefreshImmediate();
                });

            settingsStack.Children.Add(MakeSectionHeader("设备与刷新", new Thickness(2, 12, 0, 8)));

            const string IconRefresh = "M 12 7 A 5 5 0 1 1 10.5 3.3 M 10.5 1 L 10.5 3.6 L 7.9 3.6";
            const string IconRotate  = "M 2 5 L 12 5 L 12 11 L 2 11 Z M 4.5 2.2 L 9.5 2.2";

            int intervalIdx = _settings.IntervalMs == 500 ? 0 : (_settings.IntervalMs == 2000 ? 2 : 1);
            _intervalBox = AddSettingsComboCard(settingsStack, MakeVectorIcon(IconRefresh, BrushTextSecondary, 1.3), "刷新频率", "画面采样与 USB 推送间隔",
                new object[] { "500 ms (2 FPS)", "1000 ms (1 FPS)", "2000 ms (0.5 FPS)" }, intervalIdx, () =>
                {
                    int[] ms = new int[] { 500, 1000, 2000 };
                    if (_intervalBox.SelectedIndex >= 0)
                    {
                        _settings.IntervalMs = ms[_intervalBox.SelectedIndex];
                        SaveSettings();
                        if (_timer != null) _timer.Interval = TimeSpan.FromMilliseconds(_settings.IntervalMs);
                    }
                });

            int rotIdx = _settings.RotateDeg == 180 ? 1 : 0;
            _rotateBox = AddSettingsComboCard(settingsStack, MakeVectorIcon(IconRotate, BrushTextSecondary, 1.3), "屏幕方向", "适配水冷头安装朝向",
                new object[] { "正常 (0°)", "倒置 (180°)" }, rotIdx, () =>
                {
                    _settings.RotateDeg = _rotateBox.SelectedIndex == 1 ? 180 : 0;
                    SaveSettings();
                    RefreshImmediate();
                });

            // Calm Win11 InfoTip card aligning cleanly with left card bottom
            var tipCard = new Border
            {
                Background = BrushSubTileBg,
                BorderBrush = BrushSubTileBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 4, 0, 0)
            };
            var tipRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var infoGlyph = MakeVectorIcon("M 7 1 A 6 6 0 1 0 7 13 A 6 6 0 1 0 7 1 Z M 7 6 L 7 10 M 7 4 L 7 4.2", BrushAccentCyan, 1.3);
            infoGlyph.Width = 14;
            infoGlyph.Height = 14;
            infoGlyph.Margin = new Thickness(0, 0, 9, 0);
            tipRow.Children.Add(infoGlyph);
            tipRow.Children.Add(new TextBlock
            {
                Text = "关闭窗口将退至系统托盘继续推送，右键托盘图标可暂停或退出。",
                FontSize = 11.5,
                Foreground = BrushTextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            });
            tipCard.Child = tipRow;
            settingsStack.Children.Add(tipCard);

            Grid.SetColumn(settingsStack, 2);
            body.Children.Add(settingsStack);

            hostGrid.Children.Add(body);

            // ---------------------------------------------------------
            // Fluent ContentDialog Modal Overlay for "设置"
            // ---------------------------------------------------------
            _settingsOverlay = new Grid
            {
                Background = new SolidColorBrush(MediaColor.FromArgb(148, 0, 0, 0)),
                Visibility = openSettingsInitially ? Visibility.Visible : Visibility.Collapsed
            };
            _settingsOverlay.MouseDown += (s, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, _settingsOverlay))
                    CloseSettingsOverlay();
            };

            var dialogCard = new Border
            {
                Width = 456,
                Background = new SolidColorBrush(MediaColor.FromRgb(40, 42, 48)),
                BorderBrush = new SolidColorBrush(MediaColor.FromArgb(44, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(20, 18, 20, 18),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 8, Opacity = 0.55, Color = Colors.Black }
            };

            var dlgStack = new StackPanel();

            // Dialog Header
            var dlgHdr = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            dlgHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dlgHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            dlgHdr.Children.Add(new TextBlock
            {
                Text = "常规设置",
                FontSize = 17,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushTextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });

            var closeDlgBtn = new Button
            {
                Style = (Style)FindResource("FluentCloseIconButtonStyle"),
                Content = MakeVectorIcon("M 2 2 L 10 10 M 10 2 L 2 10", BrushTextSecondary, 1.4)
            };
            closeDlgBtn.Click += (s, e) => CloseSettingsOverlay();
            Grid.SetColumn(closeDlgBtn, 1);
            dlgHdr.Children.Add(closeDlgBtn);
            dlgStack.Children.Add(dlgHdr);

            // Toggle 1: Auto-start at Windows Logon
            _autoStartToggle = AddDialogToggleRow(dlgStack,
                "M 7 1 L 7 7 M 3.5 3.3 A 5 5 0 1 0 10.5 3.3",
                "开机自启动",
                "登录 Windows 时以管理员权限自动启动（免弹窗）",
                false,
                OnAutoStartToggled);

            // Toggle 2: Silent start (minimized to tray)
            _silentStartToggle = AddDialogToggleRow(dlgStack,
                "M 2 10 L 12 10 M 7 2 L 7 8 M 4.5 5.5 L 7 8 L 9.5 5.5",
                "静默启动",
                "启动时直接最小化到系统托盘，不弹出主窗口",
                _settings.SilentStart,
                OnSilentStartToggled);

            // Status hint + Done button
            var dlgFooter = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            dlgFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dlgFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _settingsStatusText = new TextBlock
            {
                Text = "配置会自动保存至本地",
                FontSize = 11.5,
                Foreground = BrushTextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_settingsStatusText, 0);
            dlgFooter.Children.Add(_settingsStatusText);

            var doneBtn = new Button
            {
                Style = (Style)FindResource("FluentSubtleButtonStyle"),
                Content = "完成",
                Height = 30,
                Padding = new Thickness(18, 0, 18, 0)
            };
            doneBtn.Click += (s, e) => CloseSettingsOverlay();
            Grid.SetColumn(doneBtn, 1);
            dlgFooter.Children.Add(doneBtn);
            dlgStack.Children.Add(dlgFooter);

            dialogCard.Child = dlgStack;
            _settingsOverlay.Children.Add(dialogCard);
            hostGrid.Children.Add(_settingsOverlay);

            Content = hostGrid;
            KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape && _settingsOverlay.Visibility == Visibility.Visible)
                    CloseSettingsOverlay();
            };

            _initializing = false;

            if (!previewMode)
            {
                if (File.Exists(appIcoPath))
                {
                    try { _customTrayIcon = new System.Drawing.Icon(appIcoPath); } catch { }
                }

                _trayToggleItem = new WF.ToolStripMenuItem("暂停屏幕推送", null, (s, e) => Dispatcher.Invoke(TogglePush));
                var menu = new WF.ContextMenuStrip();
                menu.Items.Add(_trayToggleItem);
                menu.Items.Add(new WF.ToolStripSeparator());
                menu.Items.Add(new WF.ToolStripMenuItem("退出", null, (s, e) => Dispatcher.Invoke(ExitApp)));

                _trayIcon = new WF.NotifyIcon
                {
                    Icon = _customTrayIcon ?? SystemIcons.Application,
                    Text = "DeepCool Lite — 水冷监控屏",
                    Visible = true,
                    ContextMenuStrip = menu
                };
                _trayIcon.MouseClick += (s, e) =>
                {
                    if (e.Button == WF.MouseButtons.Left)
                        Dispatcher.Invoke(RestoreFromTray);
                };

                Closing += (s, e) =>
                {
                    if (!_reallyExit)
                    {
                        e.Cancel = true;
                        HideToTray();
                    }
                };

                if (_wakeupEvent != null)
                {
                    _wakeupThread = new Thread(() =>
                    {
                        while (!_reallyExit)
                        {
                            try
                            {
                                if (_wakeupEvent.WaitOne(500) && !_reallyExit)
                                {
                                    Dispatcher.BeginInvoke(new Action(RestoreFromTray));
                                }
                            }
                            catch { break; }
                        }
                    }) { IsBackground = true };
                    _wakeupThread.Start();
                }

                _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_settings.IntervalMs) };
                _timer.Tick += (s, e) => TickUpdate();
                _timer.Start();
                TickUpdate();
            }
            else
            {
                _lastSnap = new SensorSnapshot
                {
                    CpuTempC = 36, CpuPowerW = 23, GpuPowerW = 9,
                    CpuUsagePct = 14, GpuTempC = 42, RamUsagePct = 48,
                    PawnIoOk = true, NvmlOk = true
                };
                if (openSettingsInitially)
                {
                    _suppressToggleEvents = true;
                    _autoStartToggle.IsChecked = true;
                    _silentStartToggle.IsChecked = true;
                    _suppressToggleEvents = false;
                    _settingsStatusText.Text = "已开启开机自启动（计划任务）";
                    _settingsStatusText.Foreground = BrushGreen;
                }
                ApplySnapshotToUi(_lastSnap, true, "已连接");
            }
        }

        public bool ShouldStartSilent(bool cliSilentFlag)
        {
            return cliSilentFlag || _settings.SilentStart;
        }

        void OpenSettingsOverlay()
        {
            _suppressToggleEvents = true;
            _autoStartToggle.IsChecked = _previewMode ? true : AutoStartManager.IsEnabled();
            _silentStartToggle.IsChecked = _settings.SilentStart;
            _suppressToggleEvents = false;
            _settingsStatusText.Text = "配置会自动保存至本地";
            _settingsStatusText.Foreground = BrushTextSecondary;
            _settingsOverlay.Visibility = Visibility.Visible;
        }

        void CloseSettingsOverlay()
        {
            _settingsOverlay.Visibility = Visibility.Collapsed;
        }

        void OnAutoStartToggled()
        {
            if (_suppressToggleEvents || _previewMode) return;
            bool wantOn = _autoStartToggle.IsChecked == true;
            string exePath = Process.GetCurrentProcess().MainModule.FileName;
            string err;
            if (AutoStartManager.SetEnabled(wantOn, exePath, _settings.SilentStart, out err))
            {
                _settingsStatusText.Text = wantOn ? "已开启开机自启动（计划任务）" : "已关闭开机自启动";
                _settingsStatusText.Foreground = wantOn ? BrushGreen : BrushTextSecondary;
            }
            else
            {
                _suppressToggleEvents = true;
                _autoStartToggle.IsChecked = !wantOn;
                _suppressToggleEvents = false;
                _settingsStatusText.Text = err ?? "设置失败";
                _settingsStatusText.Foreground = BrushRed;
            }
        }

        void OnSilentStartToggled()
        {
            if (_suppressToggleEvents || _previewMode) return;
            bool wantSilent = _silentStartToggle.IsChecked == true;
            _settings.SilentStart = wantSilent;
            SaveSettings();

            // Sync Task Scheduler argument (--silent) if auto-start is currently enabled
            if (_autoStartToggle.IsChecked == true)
            {
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                string err;
                AutoStartManager.SetEnabled(true, exePath, wantSilent, out err);
            }

            _settingsStatusText.Text = wantSilent ? "已开启静默启动（启动直进托盘）" : "已关闭静默启动";
            _settingsStatusText.Foreground = wantSilent ? BrushGreen : BrushTextSecondary;
        }

        void SaveSettings()
        {
            if (!_initializing && !_previewMode)
                _settings.Save(_settingsPath);
        }

        static int FindMetricIndex(MetricKind kind)
        {
            for (int i = 0; i < MetricChoices.Length; i++)
                if (MetricChoices[i].Kind == kind) return i;
            return 0;
        }

        void OnBrightnessChanged(int pct)
        {
            _settings.BrightnessPct = pct;
            if (_brightnessValText != null)
                _brightnessValText.Text = pct == 0 ? "息屏 (0%)" : (pct + "%");

            if (_initializing || _previewMode) return;

            SaveSettings();
            _renderer.RenderFrame(_frameBmp, _lastSnap, _settings.LeftMetric, _settings.TopRightMetric, _settings.BottomRightMetric, _settings.RotateDeg, _settings.BrightnessPct);
            if (IsVisible)
            {
                CopyBitmapToWriteableBitmap(_frameBmp, _previewWbm);
            }

            long now = Stopwatch.GetTimestamp();
            double elapsedMs = (now - _lastSliderPushTicks) * 1000.0 / Stopwatch.Frequency;
            if (_pushEnabled && elapsedMs >= 80)
            {
                _lastSliderPushTicks = now;
                _usb.SendBitmap(_frameBmp);
            }
        }

        void RefreshImmediate()
        {
            if (!_initializing && !_previewMode && _timer != null) TickUpdate();
        }

        void TickUpdate()
        {
            _lastSnap = _sensors.Read();
            _renderer.RenderFrame(_frameBmp, _lastSnap, _settings.LeftMetric, _settings.TopRightMetric, _settings.BottomRightMetric, _settings.RotateDeg, _settings.BrightnessPct);

            bool usbOk = false;
            string statusMsg = "已暂停";
            if (_pushEnabled)
            {
                usbOk = _usb.SendBitmap(_frameBmp);
                statusMsg = usbOk ? "已连接" : "未连接";
            }

            if (IsVisible)
            {
                ApplySnapshotToUi(_lastSnap, usbOk, statusMsg);
            }
        }

        void ApplySnapshotToUi(SensorSnapshot snap, bool usbOk, string statusMsg)
        {
            if (_previewMode)
            {
                _renderer.RenderFrame(_frameBmp, snap, _settings.LeftMetric, _settings.TopRightMetric, _settings.BottomRightMetric, _settings.RotateDeg, _settings.BrightnessPct);
            }

            CopyBitmapToWriteableBitmap(_frameBmp, _previewWbm);

            if (!_pushEnabled)
            {
                _usbStatusDot.Background = BrushMuted;
                _usbStatusText.Text = "已暂停";
            }
            else if (usbOk)
            {
                _usbStatusDot.Background = BrushGreen;
                _usbStatusText.Text = statusMsg;
            }
            else
            {
                _usbStatusDot.Background = BrushRed;
                _usbStatusText.Text = statusMsg;
            }
        }

        void TogglePush()
        {
            _pushEnabled = !_pushEnabled;
            if (!_pushEnabled && _usb != null) _usb.Close();
            if (_trayToggleItem != null)
                _trayToggleItem.Text = _pushEnabled ? "暂停屏幕推送" : "恢复屏幕推送";
            if (!_previewMode) TickUpdate();
        }

        void HideToTray()
        {
            Hide();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            try { EmptyWorkingSet(Process.GetCurrentProcess().Handle); } catch { }
        }

        void RestoreFromTray()
        {
            Show();
            WindowState = WindowState.Normal;
            Topmost = true;
            Topmost = false;
            Activate();
            TickUpdate();
        }

        void ExitApp()
        {
            _reallyExit = true;
            if (_timer != null) _timer.Stop();
            if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); }
            if (_customTrayIcon != null) _customTrayIcon.Dispose();
            if (_usb != null) _usb.Dispose();
            if (_sensors != null) _sensors.Dispose();
            _renderer.Dispose();
            _frameBmp.Dispose();
            Close();
            Application.Current.Shutdown();
        }

        CheckBox AddDialogToggleRow(StackPanel parent, string iconData, string title, string subtitle, bool initial, Action onToggle)
        {
            var card = new Border
            {
                Background = BrushCardBg,
                BorderBrush = BrushCardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(14, 11, 14, 11),
                Margin = new Thickness(0, 0, 0, 8)
            };

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = MakeVectorIcon(iconData, BrushTextSecondary, 1.3);
            icon.Width = 15;
            icon.Height = 15;
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(icon, 0);
            row.Children.Add(icon);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            sp.Children.Add(new TextBlock { Text = title, FontSize = 13.5, Foreground = BrushTextPrimary });
            sp.Children.Add(new TextBlock { Text = subtitle, FontSize = 11.5, Foreground = BrushTextSecondary, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(sp, 1);
            row.Children.Add(sp);

            var toggle = new CheckBox
            {
                Style = (Style)FindResource("FluentToggleSwitchStyle"),
                IsChecked = initial,
                VerticalAlignment = VerticalAlignment.Center
            };
            toggle.Checked += (s, e) => onToggle();
            toggle.Unchecked += (s, e) => onToggle();
            Grid.SetColumn(toggle, 2);
            row.Children.Add(toggle);

            card.Child = row;
            parent.Children.Add(card);
            return toggle;
        }

        static TextBlock MakeSectionHeader(string title, Thickness margin)
        {
            return new TextBlock
            {
                Text = title,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushTextPrimary,
                Margin = margin
            };
        }

        static MediaPath MakeVectorIcon(string pathData, MediaBrush stroke, double thickness)
        {
            return new MediaPath
            {
                Data = Geometry.Parse(pathData),
                Stroke = stroke,
                StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = 13,
                Height = 13,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        static UIElement MakeZoneGlyph(int zone)
        {
            var canvas = new Canvas { Width = 16, Height = 12, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            var frame = new System.Windows.Shapes.Rectangle
            {
                Width = 16, Height = 12, RadiusX = 2, RadiusY = 2,
                Stroke = BrushTextSecondary, StrokeThickness = 1.1
            };
            canvas.Children.Add(frame);

            var fill = new System.Windows.Shapes.Rectangle { Fill = BrushAccentCyan, RadiusX = 1, RadiusY = 1 };
            if (zone == 0) { fill.Width = 7; fill.Height = 8; Canvas.SetLeft(fill, 2); Canvas.SetTop(fill, 2); }
            else if (zone == 1) { fill.Width = 4; fill.Height = 3.5; Canvas.SetLeft(fill, 10); Canvas.SetTop(fill, 2); }
            else { fill.Width = 4; fill.Height = 3.5; Canvas.SetLeft(fill, 10); Canvas.SetTop(fill, 6.5); }
            canvas.Children.Add(fill);
            return canvas;
        }

        ComboBox AddSettingsComboCard(StackPanel parent, UIElement iconElement, string title, string subtitle, object[] items, int defaultIdx, Action onChange)
        {
            var card = new Border
            {
                Background = BrushCardBg,
                BorderBrush = BrushCardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, 5)
            };

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(154) });

            var fe = iconElement as FrameworkElement;
            if (fe != null)
            {
                fe.HorizontalAlignment = HorizontalAlignment.Left;
                fe.VerticalAlignment = VerticalAlignment.Center;
            }
            Grid.SetColumn(iconElement, 0);
            row.Children.Add(iconElement);

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            textStack.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 13.5,
                Foreground = BrushTextPrimary
            });
            textStack.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 11.5,
                Foreground = BrushTextSecondary,
                Margin = new Thickness(0, 1, 0, 0)
            });
            Grid.SetColumn(textStack, 1);
            row.Children.Add(textStack);

            var cb = new ComboBox
            {
                Style = (Style)FindResource("FluentComboBoxStyle"),
                ItemsSource = items,
                SelectedIndex = defaultIdx,
                VerticalAlignment = VerticalAlignment.Center
            };
            cb.SelectionChanged += (s, e) => onChange();
            Grid.SetColumn(cb, 2);
            row.Children.Add(cb);

            card.Child = row;
            parent.Children.Add(card);
            return cb;
        }

        static void CopyBitmapToWriteableBitmap(Bitmap src, WriteableBitmap dst)
        {
            BitmapData bd = src.LockBits(
                new System.Drawing.Rectangle(0, 0, src.Width, src.Height),
                ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                dst.WritePixels(new Int32Rect(0, 0, src.Width, src.Height), bd.Scan0, bd.Stride * src.Height, bd.Stride);
            }
            finally { src.UnlockBits(bd); }
        }

        void ApplyWin11FluentBackdrop()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, 4); // DWMWA_USE_IMMERSIVE_DARK_MODE

                var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                int mica = 2; // DWMSBT_MAINWINDOW (Mica)
                if (DwmSetWindowAttribute(hwnd, 38, ref mica, 4) == 0 &&
                    DwmExtendFrameIntoClientArea(hwnd, ref margins) == 0)
                {
                    var src = HwndSource.FromHwnd(hwnd);
                    if (src != null && src.CompositionTarget != null)
                    {
                        src.CompositionTarget.BackgroundColor = Colors.Transparent;
                        Background = MediaBrushes.Transparent;
                    }
                }
            }
            catch { }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MARGINS { public int Left, Right, Top, Bottom; }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);

        [DllImport("psapi.dll")]
        static extern bool EmptyWorkingSet(IntPtr hProcess);
    }

    public static class EntryPoint
    {
        const string MutexName = "Local\\DeepCoolLite_SingleInstance_Mutex";
        const string WakeupEventName = "Local\\DeepCoolLite_Wakeup_Event";

        [STAThread]
        public static int Main(string[] args)
        {
            bool cliSilent = false;
            bool previewOnly = false;
            bool previewSettings = false;
            foreach (string a in args)
            {
                if (a.Equals("--silent", StringComparison.OrdinalIgnoreCase)) cliSilent = true;
                else if (a.Equals("--preview-only", StringComparison.OrdinalIgnoreCase)) previewOnly = true;
                else if (a.Equals("--preview-settings", StringComparison.OrdinalIgnoreCase)) previewSettings = true;
            }

            if (previewOnly || previewSettings)
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string outName = previewSettings ? "preview_settings.png" : "preview_ui.png";
                var previewApp = new Application();
                var win = new MainWindow(true, previewSettings, null);
                win.ShowInTaskbar = false;
                win.WindowStartupLocation = WindowStartupLocation.Manual;
                win.Left = -2000;
                win.Top = -2000;
                win.Loaded += (s, e) =>
                {
                    win.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
                    {
                        try
                        {
                            var root = (FrameworkElement)win.Content;
                            int w = (int)Math.Ceiling(root.ActualWidth);
                            int h = (int)Math.Ceiling(root.ActualHeight);
                            var dv = new DrawingVisual();
                            using (var dc = dv.RenderOpen())
                            {
                                dc.DrawRectangle(new SolidColorBrush(MediaColor.FromRgb(32, 32, 34)), null, new Rect(0, 0, w, h));
                                dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, w, h));
                            }
                            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                            rtb.Render(dv);
                            var enc = new PngBitmapEncoder();
                            enc.Frames.Add(BitmapFrame.Create(rtb));
                            string uiPath = IOPath.Combine(baseDir, outName);
                            using (var fs = File.Create(uiPath)) enc.Save(fs);
                            Console.WriteLine("Saved preview: " + uiPath);
                        }
                        catch (Exception ex) { Console.WriteLine("Preview err: " + ex); }
                        finally { win.Close(); previewApp.Shutdown(); }
                    }));
                };
                previewApp.Run(win);
                return 0;
            }

            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            using (var wakeup = new EventWaitHandle(false, EventResetMode.AutoReset, WakeupEventName))
            {
                if (!createdNew)
                {
                    // Another instance is already running — wake up its window cleanly
                    wakeup.Set();
                    return 0;
                }

                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var win = new MainWindow(false, false, wakeup);
                if (win.ShouldStartSilent(cliSilent))
                {
                    // Start directly hidden in system tray without flashing a window
                    app.Run();
                }
                else
                {
                    app.Run(win);
                }
                return 0;
            }
        }
    }
}
