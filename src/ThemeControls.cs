using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Xml;
using Path = System.Windows.Shapes.Path;

namespace CodexLongxiaSwitcher
{
    /// <summary>
    /// 现代双主题工作台视觉控件库：内置「浅色雅白 / 曜石极夜」两套动态色板、纯矢量 SVG 几何图标、无套框输入框占位符与圆角按钮样式。
    /// </summary>
    internal static class ThemeControls
    {
        // Crisp 24x24 / 16x16 SVG path geometries
        public const string IconClawSpark = "M 12,2 C 7.5,2 4,5.4 4,9.8 C 4,13.2 6.1,16.1 9.2,17.2 L 8.3,21.2 L 12.6,18.6 C 17.4,18.3 20.5,14.6 20.5,9.8 C 20.5,5.4 16.8,2 12,2 Z M 13,6.2 L 10.2,11.2 L 13.1,11.2 L 11.4,15.4 L 15.6,10.1 L 12.6,10.1 Z";
        public const string IconKeySwitch = "M 15.5,3 C 12.5,3 10,5.5 10,8.5 C 10,9.4 10.2,10.2 10.6,10.9 L 3,18.5 L 3,21 L 6,21 L 6,19 L 8,19 L 8,17 L 10,17 L 12.1,14.9 C 13.1,15.6 14.2,16 15.5,16 C 18.5,16 21,13.5 21,10.5 C 21,6.4 18.5,3 15.5,3 Z M 16.5,7.5 C 17.3,7.5 18,8.2 18,9 C 18,9.8 17.3,10.5 16.5,10.5 C 15.7,10.5 15,9.8 15,9 C 15,8.2 15.7,7.5 16.5,7.5 Z";
        public const string IconWallet = "M 4,5 C 2.9,5 2,5.9 2,7 L 2,18 C 2,19.1 2.9,20 4,20 L 20,20 C 21.1,20 22,19.1 22,18 L 22,9 C 22,7.9 21.1,7 20,7 L 6,7 L 6,5 L 18,5 L 18,3.5 L 4,5 Z M 17.5,12 C 18.3,12 19,12.7 19,13.5 C 19,14.3 18.3,15 17.5,15 C 16.7,15 16,14.3 16,13.5 C 16,12.7 16.7,12 17.5,12 Z";
        public const string IconSearch = "M 10.5,3 C 6.36,3 3,6.36 3,10.5 C 3,14.64 6.36,18 10.5,18 C 12.3,18 13.95,17.36 15.24,16.3 L 19.47,20.53 L 20.53,19.47 L 16.3,15.24 C 17.36,13.95 18,12.3 18,10.5 C 18,6.36 14.64,3 10.5,3 Z M 10.5,4.5 C 13.82,4.5 16.5,7.18 16.5,10.5 C 16.5,13.82 13.82,16.5 10.5,16.5 C 7.18,16.5 4.5,13.82 4.5,10.5 C 4.5,7.18 7.18,4.5 10.5,4.5 Z";
        public const string IconEye = "M 12,5 C 7,5 2.73,8.11 1,12.5 C 2.73,16.89 7,20 12,20 C 17,20 21.27,16.89 23,12.5 C 21.27,8.11 17,5 12,5 Z M 12,17 C 9.52,17 7.5,14.98 7.5,12.5 C 7.5,10.02 9.52,8 12,8 C 14.48,8 16.5,10.02 16.5,12.5 C 16.5,14.98 14.48,17 12,17 Z M 12,10 C 10.62,10 9.5,11.12 9.5,12.5 C 9.5,13.88 10.62,15 12,15 C 13.38,15 14.5,13.88 14.5,12.5 C 14.5,11.12 13.38,10 12,10 Z";
        public const string IconEyeOff = "M 3.27,2 L 2,3.27 L 5.1,6.37 C 3.3,7.72 1.88,9.5 1,11.6 C 2.73,16 7,19.1 12,19.1 C 14.1,19.1 16.08,18.54 17.77,17.56 L 20.73,20.52 L 22,19.25 L 3.27,2 Z M 12,16.6 C 9.52,16.6 7.5,14.58 7.5,12.1 C 7.5,11.28 7.73,10.52 8.12,9.86 L 14.24,15.98 C 13.58,16.37 12.82,16.6 12,16.6 Z M 12,4.1 C 9.95,4.1 8.03,4.63 6.36,5.56 L 7.87,7.07 C 9.07,6.45 10.48,6.1 12,6.1 C 17,6.1 21.27,9.2 23,13.6 C 22.17,15.58 20.82,17.27 19.12,18.52 L 20.58,19.98 C 22.3,18.42 23.63,16.4 24.4,14.1 C 22.67,9.2 17.8,4.1 12,4.1 Z";
        public const string IconRefresh = "M 17.65,6.35 C 16.2,4.9 14.21,4 12,4 C 7.58,4 4.01,7.58 4.01,12 C 4.01,16.42 7.58,20 12,20 C 15.73,20 18.84,17.45 19.73,14 L 17.65,14 C 16.83,16.33 14.61,18 12,18 C 8.69,18 6,15.31 6,12 C 6,8.69 8.69,6 12,6 C 13.66,6 15.14,6.69 16.22,7.78 L 13,11 L 20,11 L 20,4 L 17.65,6.35 Z";
        public const string IconSun = "M 12,7 C 9.24,7 7,9.24 7,12 C 7,14.76 9.24,17 12,17 C 14.76,17 17,14.76 17,12 C 17,9.24 14.76,7 12,7 Z M 11,1 L 13,1 L 13,4 L 11,4 Z M 11,20 L 13,20 L 13,23 L 11,23 Z M 3.51,4.93 L 4.93,3.51 L 7.05,5.63 L 5.63,7.05 Z M 16.95,18.37 L 18.37,16.95 L 20.49,19.07 L 19.07,20.49 Z M 1,11 L 4,11 L 4,13 L 1,13 Z M 20,11 L 23,11 L 23,13 L 20,13 Z M 5.63,16.95 L 7.05,18.37 L 4.93,20.49 L 3.51,19.07 Z M 19.07,3.51 L 20.49,4.93 L 18.37,7.05 L 16.95,5.63 Z";
        public const string IconMoon = "M 12.3,4.9 C 12.7,4.2 13,3.4 13,2.5 C 13,2.3 13,2.1 12.9,2 C 8.4,2.5 5,6.3 5,11 C 5,16 9,20 14,20 C 17.7,20 20.9,17.8 22.3,14.6 C 21.6,14.9 20.8,15 20,15 C 15.6,15 12,11.4 12,7 C 12,6.3 12.1,5.6 12.3,4.9 Z";
        public const string IconExternal = "M 14,3 L 14,5 L 17.59,5 L 9.76,12.83 L 11.17,14.24 L 19,6.41 L 19,10 L 21,10 L 21,3 Z M 19,19 L 5,19 L 5,5 L 12,5 L 12,3 L 5,3 C 3.89,3 3,3.9 3,5 L 3,19 C 3,20.1 3.89,21 5,21 L 19,21 C 20.1,21 21,20.1 21,19 L 21,12 L 19,12 Z";
        public const string IconCheck = "M 2.5,6.5 L 5.2,9.2 L 10.8,3.2";
        public const string IconBolt = "M 13,2 L 4.5,13.5 L 11,13.5 L 10,22 L 19.5,10.5 L 13,10.5 Z";
        public const string IconFolder = "M 10,4 L 4,4 C 2.9,4 2,4.9 2,6 L 2,18 C 2,19.1 2.9,20 4,20 L 20,20 C 21.1,20 22,19.1 22,18 L 22,8 C 22,6.9 21.1,6 20,6 L 12,6 L 10,4 Z";
        public const string IconDownload = "M 19,9 L 15,9 L 15,3 L 9,3 L 9,9 L 5,9 L 12,16 L 19,9 Z M 5,18 L 5,20 L 19,20 L 19,18 L 5,18 Z";

        public static SolidColorBrush Brush(string hex)
        {
            SolidColorBrush b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            if (b.CanFreeze) b.Freeze();
            return b;
        }

        public static LinearGradientBrush BrandGradient()
        {
            LinearGradientBrush lg = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString("#FF5A36"),
                (Color)ColorConverter.ConvertFromString("#E11D48"),
                new Point(0, 0),
                new Point(1, 1));
            if (lg.CanFreeze) lg.Freeze();
            return lg;
        }

        public static Path CreateIcon(string pathData, double size, Brush fillBrush)
        {
            Path p = new Path
            {
                Data = Geometry.Parse(pathData),
                Stretch = Stretch.Uniform,
                Width = size,
                Height = size,
                Fill = fillBrush,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                SnapsToDevicePixels = true
            };
            return p;
        }

        public static Path CreateDynamicIcon(string pathData, double size, string brushResourceKey)
        {
            Path p = new Path
            {
                Data = Geometry.Parse(pathData),
                Stretch = Stretch.Uniform,
                Width = size,
                Height = size,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                SnapsToDevicePixels = true
            };
            p.SetResourceReference(Shape.FillProperty, brushResourceKey);
            return p;
        }

        public static void ApplyPalette(ResourceDictionary res, bool isDark)
        {
            Dictionary<string, string> map = isDark
                ? new Dictionary<string, string>
                {
                    { "WindowBg", "#141417" },
                    { "WindowBorder", "#28282E" },
                    { "SidebarBg", "#101013" },
                    { "SidebarBorder", "#222227" },
                    { "NavHoverBg", "#1B1B20" },
                    { "NavActiveBg", "#232329" },
                    { "NavActiveText", "#FAFAFA" },
                    { "NavIdleText", "#9E9EA8" },
                    { "CardBg", "#1B1B20" },
                    { "CardBorder", "#282830" },
                    { "SubtleBg", "#141418" },
                    { "SubtleBorder", "#26262E" },
                    { "Divider", "#24242B" },
                    { "InputBg", "#121216" },
                    { "InputBorder", "#2C2C35" },
                    { "InputHoverBorder", "#3F3F4B" },
                    { "InputFocusBorder", "#FF5A36" },
                    { "PlaceholderText", "#5E5E6A" },
                    { "TextPrimary", "#F4F4F6" },
                    { "TextSecondary", "#A1A1AA" },
                    { "TextMuted", "#71717A" },
                    { "PrimaryBtnBg", "#F4F4F6" },
                    { "PrimaryBtnHoverBg", "#FFFFFF" },
                    { "PrimaryBtnText", "#111114" },
                    { "PrimaryBtnDisabledBg", "#26262C" },
                    { "PrimaryBtnDisabledText", "#5A5A66" },
                    { "SecondaryBtnBg", "#24242B" },
                    { "SecondaryBtnHoverBg", "#2E2E37" },
                    { "SecondaryBtnBorder", "#32323C" },
                    { "SecondaryBtnText", "#E4E4E7" },
                    { "AccentCoral", "#FF5A36" },
                    { "AccentCoralHover", "#FF7052" },
                    { "AccentSoftBg", "#2C1918" },
                    { "AccentSoftBorder", "#6E2B25" },
                    { "TileIdleBg", "#16161B" },
                    { "TileIdleBorder", "#26262F" },
                    { "TileHoverBorder", "#3D3D4A" },
                    { "TileSelectedBg", "#291817" },
                    { "TileSelectedBorder", "#FF5A36" },
                    { "SuccessText", "#34D399" },
                    { "SuccessSoftBg", "#112920" },
                    { "SuccessBorder", "#1E4E3B" },
                    { "WarningText", "#FBBF24" },
                    { "DangerText", "#F87171" },
                    { "TagRecBg", "#2D1C1A" },
                    { "TagRecText", "#FF8A70" },
                    { "TagAuxBg", "#25252D" },
                    { "TagAuxText", "#9E9EA8" },
                    { "ScrollThumb", "#34343E" },
                    { "ScrollThumbHover", "#4D4D5C" },
                    { "PopupBg", "#1E1E24" },
                    { "PopupHoverBg", "#2A2A33" },
                    { "WindowBtnHoverBg", "#27272F" }
                }
                : new Dictionary<string, string>
                {
                    { "WindowBg", "#F7F8FA" },
                    { "WindowBorder", "#DFE2E8" },
                    { "SidebarBg", "#F0F1F5" },
                    { "SidebarBorder", "#E3E5EC" },
                    { "NavHoverBg", "#E6E8EF" },
                    { "NavActiveBg", "#FFFFFF" },
                    { "NavActiveText", "#111827" },
                    { "NavIdleText", "#525866" },
                    { "CardBg", "#FFFFFF" },
                    { "CardBorder", "#E6E8EE" },
                    { "SubtleBg", "#F4F5F8" },
                    { "SubtleBorder", "#E5E7EB" },
                    { "Divider", "#ECEEF2" },
                    { "InputBg", "#F4F5F8" },
                    { "InputBorder", "#E2E4EA" },
                    { "InputHoverBorder", "#C8CCD6" },
                    { "InputFocusBorder", "#18181B" },
                    { "PlaceholderText", "#9CA3AF" },
                    { "TextPrimary", "#111827" },
                    { "TextSecondary", "#525866" },
                    { "TextMuted", "#8A909E" },
                    { "PrimaryBtnBg", "#18181B" },
                    { "PrimaryBtnHoverBg", "#2E2E33" },
                    { "PrimaryBtnText", "#FFFFFF" },
                    { "PrimaryBtnDisabledBg", "#E5E7EB" },
                    { "PrimaryBtnDisabledText", "#9CA3AF" },
                    { "SecondaryBtnBg", "#F3F4F6" },
                    { "SecondaryBtnHoverBg", "#E5E7EB" },
                    { "SecondaryBtnBorder", "#E2E4EA" },
                    { "SecondaryBtnText", "#1F2937" },
                    { "AccentCoral", "#EA4328" },
                    { "AccentCoralHover", "#D9381E" },
                    { "AccentSoftBg", "#FFF3F0" },
                    { "AccentSoftBorder", "#FDBAAD" },
                    { "TileIdleBg", "#F8F9FB" },
                    { "TileIdleBorder", "#EAECEF" },
                    { "TileHoverBorder", "#CBD0DC" },
                    { "TileSelectedBg", "#FFF5F2" },
                    { "TileSelectedBorder", "#F05A3E" },
                    { "SuccessText", "#059669" },
                    { "SuccessSoftBg", "#ECFDF5" },
                    { "SuccessBorder", "#A7F3D0" },
                    { "WarningText", "#D97706" },
                    { "DangerText", "#DC2626" },
                    { "TagRecBg", "#FFF1EE" },
                    { "TagRecText", "#E04427" },
                    { "TagAuxBg", "#EEF0F4" },
                    { "TagAuxText", "#6B7280" },
                    { "ScrollThumb", "#D1D5DB" },
                    { "ScrollThumbHover", "#9CA3AF" },
                    { "PopupBg", "#FFFFFF" },
                    { "PopupHoverBg", "#F3F4F6" },
                    { "WindowBtnHoverBg", "#E5E7EB" }
                };

            foreach (KeyValuePair<string, string> kv in map)
            {
                res[kv.Key] = Brush(kv.Value);
            }
        }

        public static ResourceDictionary BuildThemeResources(bool isDark = false)
        {
            const string xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>

  <!-- Ultra-slim modern ScrollBar -->
  <Style TargetType='{x:Type ScrollBar}'>
    <Setter Property='Width' Value='6'/>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='{x:Type ScrollBar}'>
          <Grid Background='Transparent' Width='6' Margin='0,2,0,2'>
            <Track x:Name='PART_Track' IsDirectionReversed='true'>
              <Track.Thumb>
                <Thumb>
                  <Thumb.Template>
                    <ControlTemplate TargetType='{x:Type Thumb}'>
                      <Border x:Name='ThumbBd' Background='{DynamicResource ScrollThumb}' CornerRadius='3'/>
                      <ControlTemplate.Triggers>
                        <Trigger Property='IsMouseOver' Value='True'>
                          <Setter TargetName='ThumbBd' Property='Background' Value='{DynamicResource ScrollThumbHover}'/>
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

  <!-- Modern ComboBoxItem -->
  <Style TargetType='{x:Type ComboBoxItem}'>
    <Setter Property='SnapsToDevicePixels' Value='True'/>
    <Setter Property='Foreground' Value='{DynamicResource TextPrimary}'/>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='Padding' Value='10,7'/>
    <Setter Property='FontSize' Value='12.5'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='{x:Type ComboBoxItem}'>
          <Border x:Name='Bd' Background='{TemplateBinding Background}' CornerRadius='6' Margin='3,1' Padding='{TemplateBinding Padding}'>
            <ContentPresenter VerticalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsHighlighted' Value='True'>
              <Setter TargetName='Bd' Property='Background' Value='{DynamicResource PopupHoverBg}'/>
            </Trigger>
            <Trigger Property='IsSelected' Value='True'>
              <Setter TargetName='Bd' Property='Background' Value='{DynamicResource AccentSoftBg}'/>
              <Setter Property='FontWeight' Value='SemiBold'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- Modern Studio ComboBox -->
  <Style TargetType='{x:Type ComboBox}'>
    <Setter Property='Foreground' Value='{DynamicResource TextPrimary}'/>
    <Setter Property='Background' Value='{DynamicResource InputBg}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource InputBorder}'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Padding' Value='12,7'/>
    <Setter Property='FontSize' Value='13'/>
    <Setter Property='SnapsToDevicePixels' Value='True'/>
    <Setter Property='ScrollViewer.HorizontalScrollBarVisibility' Value='Disabled'/>
    <Setter Property='ScrollViewer.VerticalScrollBarVisibility' Value='Auto'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='{x:Type ComboBox}'>
          <Grid>
            <ToggleButton x:Name='ToggleButton'
                          Focusable='False'
                          ClickMode='Press'
                          Cursor='Hand'
                          IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
              <ToggleButton.Template>
                <ControlTemplate TargetType='{x:Type ToggleButton}'>
                  <Border x:Name='Border'
                          Background='{DynamicResource InputBg}'
                          BorderBrush='{DynamicResource InputBorder}'
                          BorderThickness='1'
                          CornerRadius='8'>
                    <Grid>
                      <Grid.ColumnDefinitions>
                        <ColumnDefinition Width='*'/>
                        <ColumnDefinition Width='30'/>
                      </Grid.ColumnDefinitions>
                      <Path Grid.Column='1'
                            HorizontalAlignment='Center'
                            VerticalAlignment='Center'
                            Data='M 0,0 L 4.5,4.5 L 9,0'
                            Stroke='{DynamicResource TextMuted}'
                            StrokeThickness='1.5'
                            Fill='Transparent'/>
                    </Grid>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property='IsMouseOver' Value='True'>
                      <Setter TargetName='Border' Property='BorderBrush' Value='{DynamicResource InputHoverBorder}'/>
                    </Trigger>
                    <Trigger Property='IsChecked' Value='True'>
                      <Setter TargetName='Border' Property='BorderBrush' Value='{DynamicResource InputFocusBorder}'/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </ToggleButton.Template>
            </ToggleButton>
            <ContentPresenter x:Name='ContentSite'
                              IsHitTestVisible='False'
                              Content='{TemplateBinding SelectionBoxItem}'
                              ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}'
                              Margin='12,7,30,7'
                              VerticalAlignment='Center'
                              HorizontalAlignment='Left'/>
            <Popup x:Name='Popup'
                   Placement='Bottom'
                   IsOpen='{TemplateBinding IsDropDownOpen}'
                   AllowsTransparency='True'
                   Focusable='False'
                   PopupAnimation='Fade'>
              <Border x:Name='DropDownBorder'
                      MinWidth='{TemplateBinding ActualWidth}'
                      MaxHeight='260'
                      Margin='0,4,0,0'
                      Background='{DynamicResource PopupBg}'
                      BorderBrush='{DynamicResource CardBorder}'
                      BorderThickness='1'
                      CornerRadius='9'
                      Padding='2,4'>
                <ScrollViewer SnapsToDevicePixels='True'>
                  <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Contained'/>
                </ScrollViewer>
              </Border>
            </Popup>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property='IsEnabled' Value='False'>
              <Setter Property='Opacity' Value='0.52'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

</ResourceDictionary>";

            using (StringReader sr = new StringReader(xaml))
            using (XmlReader xr = XmlReader.Create(sr))
            {
                ResourceDictionary rd = (ResourceDictionary)XamlReader.Load(xr);
                ApplyPalette(rd, isDark);
                return rd;
            }
        }

        // backward-compat overload for existing SelfTestRunner call
        public static ResourceDictionary BuildThemeResources()
        {
            return BuildThemeResources(false);
        }

        public static Border CreateStudioCard(Thickness margin, Thickness padding)
        {
            Border b = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = padding,
                Margin = margin,
                SnapsToDevicePixels = true
            };
            b.SetResourceReference(Border.BackgroundProperty, "CardBg");
            b.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
            return b;
        }

        public static TextBox CreateStudioTextBox(string placeholderHint = null, Thickness? customPadding = null)
        {
            Thickness pad = customPadding ?? new Thickness(12, 8, 12, 8);
            TextBox tb = new TextBox
            {
                Padding = pad,
                VerticalContentAlignment = VerticalAlignment.Center,
                FontSize = 13,
                SelectionBrush = Brush("#FF5A36")
            };
            tb.SetResourceReference(Control.BackgroundProperty, "InputBg");
            tb.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
            tb.SetResourceReference(TextBoxBase.CaretBrushProperty, "AccentCoral");

            ControlTemplate tpl = new ControlTemplate(typeof(TextBox));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));

            FrameworkElementFactory innerGrid = new FrameworkElementFactory(typeof(Grid));
            FrameworkElementFactory sv = new FrameworkElementFactory(typeof(ScrollViewer));
            sv.Name = "PART_ContentHost";
            sv.SetValue(FrameworkElement.MarginProperty, new Thickness(0));
            innerGrid.AppendChild(sv);

            if (!string.IsNullOrEmpty(placeholderHint))
            {
                FrameworkElementFactory ph = new FrameworkElementFactory(typeof(TextBlock));
                ph.Name = "PART_Placeholder";
                ph.SetValue(TextBlock.TextProperty, placeholderHint);
                ph.SetValue(TextBlock.ForegroundProperty, new DynamicResourceExtension("PlaceholderText"));
                ph.SetValue(FrameworkElement.MarginProperty, new Thickness(pad.Left + 2, 0, pad.Right, 0));
                ph.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                ph.SetValue(UIElement.IsHitTestVisibleProperty, false);
                ph.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
                innerGrid.AppendChild(ph);
            }

            bd.AppendChild(innerGrid);
            tpl.VisualTree = bd;

            if (!string.IsNullOrEmpty(placeholderHint))
            {
                Trigger emptyTrigger = new Trigger { Property = TextBox.TextProperty, Value = string.Empty };
                emptyTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "PART_Placeholder"));
                tpl.Triggers.Add(emptyTrigger);
            }

            Style st = new Style(typeof(TextBox));
            st.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("InputBorder")));
            st.Setters.Add(new Setter(Control.TemplateProperty, tpl));

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("InputHoverBorder")));
            st.Triggers.Add(hover);

            Trigger focus = new Trigger { Property = UIElement.IsKeyboardFocusWithinProperty, Value = true };
            focus.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("InputFocusBorder")));
            st.Triggers.Add(focus);

            tb.Style = st;
            if (!string.IsNullOrEmpty(placeholderHint)) tb.ToolTip = placeholderHint;
            return tb;
        }

        public static PasswordBox CreateStudioPasswordBox(string placeholderHint = null, Thickness? customPadding = null)
        {
            PasswordBox pb = new PasswordBox
            {
                Padding = customPadding ?? new Thickness(12, 8, 12, 8),
                VerticalContentAlignment = VerticalAlignment.Center,
                FontSize = 13,
                SelectionBrush = Brush("#FF5A36")
            };
            pb.SetResourceReference(Control.BackgroundProperty, "InputBg");
            pb.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
            pb.SetResourceReference(PasswordBox.CaretBrushProperty, "AccentCoral");

            ControlTemplate tpl = new ControlTemplate(typeof(PasswordBox));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));

            FrameworkElementFactory innerGrid = new FrameworkElementFactory(typeof(Grid));
            FrameworkElementFactory sv = new FrameworkElementFactory(typeof(ScrollViewer));
            sv.Name = "PART_ContentHost";
            sv.SetValue(FrameworkElement.MarginProperty, new Thickness(0));
            innerGrid.AppendChild(sv);

            if (!string.IsNullOrEmpty(placeholderHint))
            {
                FrameworkElementFactory ph = new FrameworkElementFactory(typeof(TextBlock));
                ph.Name = "PART_Placeholder";
                ph.SetValue(TextBlock.TextProperty, placeholderHint);
                ph.SetValue(TextBlock.ForegroundProperty, new DynamicResourceExtension("PlaceholderText"));
                ph.SetValue(FrameworkElement.MarginProperty, new Thickness(13, 0, 13, 0));
                ph.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                ph.SetValue(UIElement.IsHitTestVisibleProperty, false);
                ph.SetValue(UIElement.VisibilityProperty, Visibility.Visible);
                innerGrid.AppendChild(ph);
            }

            bd.AppendChild(innerGrid);
            tpl.VisualTree = bd;

            Style st = new Style(typeof(PasswordBox));
            st.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("InputBorder")));
            st.Setters.Add(new Setter(Control.TemplateProperty, tpl));

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("InputHoverBorder")));
            st.Triggers.Add(hover);

            Trigger focus = new Trigger { Property = UIElement.IsKeyboardFocusWithinProperty, Value = true };
            focus.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("InputFocusBorder")));
            st.Triggers.Add(focus);

            pb.Style = st;
            if (!string.IsNullOrEmpty(placeholderHint))
            {
                pb.ToolTip = placeholderHint;
                RoutedEventHandler syncPh = delegate
                {
                    if (pb.Template == null) return;
                    TextBlock phBlock = pb.Template.FindName("PART_Placeholder", pb) as TextBlock;
                    if (phBlock != null)
                    {
                        phBlock.Visibility = string.IsNullOrEmpty(pb.Password) ? Visibility.Visible : Visibility.Collapsed;
                    }
                };
                pb.Loaded += syncPh;
                pb.PasswordChanged += syncPh;
            }
            return pb;
        }

        public static Button CreatePrimaryButton(string text, Thickness padding, double radius = 8)
        {
            Button btn = new Button
            {
                Content = text,
                Padding = padding,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                Cursor = Cursors.Hand
            };
            ApplyDynamicButtonStyle(
                btn,
                "PrimaryBtnBg",
                "PrimaryBtnHoverBg",
                "PrimaryBtnBg",
                "PrimaryBtnDisabledBg",
                "PrimaryBtnText",
                "PrimaryBtnDisabledText",
                radius,
                0);
            return btn;
        }

        public static Button CreateAccentCoralButton(string text, Thickness padding, double radius = 8)
        {
            Button btn = new Button
            {
                Content = text,
                Padding = padding,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                Cursor = Cursors.Hand
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Style st = new Style(typeof(Button));
            st.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("AccentCoral")));
            st.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            st.Setters.Add(new Setter(Control.TemplateProperty, tpl));

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("AccentCoralHover")));
            st.Triggers.Add(hover);

            Trigger disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("PrimaryBtnDisabledBg")));
            disabled.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("PrimaryBtnDisabledText")));
            st.Triggers.Add(disabled);

            btn.Style = st;
            return btn;
        }

        public static Button CreateSecondaryButton(string text, Thickness padding, double radius = 8)
        {
            Button btn = new Button
            {
                Content = text,
                Padding = padding,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                Cursor = Cursors.Hand
            };
            ApplyDynamicButtonStyle(
                btn,
                "SecondaryBtnBg",
                "SecondaryBtnHoverBg",
                "SecondaryBtnBorder",
                "SubtleBg",
                "SecondaryBtnText",
                "TextMuted",
                radius,
                1);
            return btn;
        }

        public static Button CreateCompactChipButton(string text)
        {
            Button btn = CreateSecondaryButton(text, new Thickness(10, 4, 10, 4), 6);
            btn.FontSize = 12;
            return btn;
        }

        public static Button CreateWindowIconButton(string strokePathData, bool isClose)
        {
            Path icon = new Path
            {
                Data = Geometry.Parse(strokePathData),
                Width = 10,
                Height = 10,
                Stretch = Stretch.None,
                StrokeThickness = 1.35,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                SnapsToDevicePixels = true
            };
            icon.SetResourceReference(Shape.StrokeProperty, "TextSecondary");

            Button btn = new Button
            {
                Content = icon,
                Width = 32,
                Height = 28,
                Cursor = Cursors.Hand,
                Focusable = false
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Style st = new Style(typeof(Button));
            st.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            st.Setters.Add(new Setter(Control.TemplateProperty, tpl));

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            if (isClose)
            {
                hover.Setters.Add(new Setter(Control.BackgroundProperty, Brush("#E11D48")));
            }
            else
            {
                hover.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("WindowBtnHoverBg")));
            }
            st.Triggers.Add(hover);
            btn.Style = st;

            if (isClose)
            {
                btn.MouseEnter += delegate { icon.Stroke = Brushes.White; };
                btn.MouseLeave += delegate { icon.SetResourceReference(Shape.StrokeProperty, "TextSecondary"); };
            }

            return btn;
        }

        private static void ApplyDynamicButtonStyle(
            Button btn,
            string bgKey,
            string hoverBgKey,
            string borderKey,
            string disabledBgKey,
            string fgKey,
            string disabledFgKey,
            double cornerRadius,
            double borderThickness)
        {
            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(borderThickness));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Style st = new Style(typeof(Button));
            st.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension(bgKey)));
            st.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension(borderKey)));
            st.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension(fgKey)));
            st.Setters.Add(new Setter(Control.TemplateProperty, tpl));

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension(hoverBgKey)));
            st.Triggers.Add(hover);

            Trigger disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension(disabledBgKey)));
            disabled.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
            disabled.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension(disabledFgKey)));
            st.Triggers.Add(disabled);

            btn.Style = st;
        }

        public static Border CreateVectorCheckIndicator(bool isChecked)
        {
            Border box = new Border
            {
                Width = 17,
                Height = 17,
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1.4),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 9, 0),
                SnapsToDevicePixels = true
            };

            Path tick = new Path
            {
                Data = Geometry.Parse(IconCheck),
                Stroke = Brushes.White,
                StrokeThickness = 1.9,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            box.Child = tick;
            UpdateVectorCheckIndicator(box, isChecked);
            return box;
        }

        public static void UpdateVectorCheckIndicator(Border box, bool isChecked)
        {
            if (isChecked)
            {
                box.SetResourceReference(Border.BackgroundProperty, "AccentCoral");
                box.SetResourceReference(Border.BorderBrushProperty, "AccentCoral");
            }
            else
            {
                box.Background = Brushes.Transparent;
                box.SetResourceReference(Border.BorderBrushProperty, "InputHoverBorder");
            }
            if (box.Child != null)
            {
                box.Child.Visibility = isChecked ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }
}
