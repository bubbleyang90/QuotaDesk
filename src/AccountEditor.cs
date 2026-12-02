using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;

namespace QuotaDesk
{
    internal static class AccountEditor
    {
        public static Account Show(Window owner, Account existing, Provider initial)
        {
            Provider source = existing == null ? (initial ?? Catalog.All[0]) : Catalog.Find(existing.Provider);
            if (source == null)
            {
                MessageBox.Show(owner, "此账户使用的数据源当前不可用。", "编辑账户");
                return null;
            }
            var editor = new Editor(existing, source);
            if (owner != null) editor.Owner = owner;
            return editor.ShowDialog() == true ? editor.Result : null;
        }

        internal sealed class Editor : Window
        {
            private static Brush Ink { get { return Palette.Brush("Ink"); } }
            private static Brush Edge { get { return Palette.Brush("Line"); } }
            private static Brush Field { get { return Palette.Brush("Surface"); } }
            private static readonly Thickness FieldPadding = new Thickness(8, 5, 8, 5);
            private static readonly string[] Units = { "%", "USD", "CNY", "tokens", "次", "条", "点数", "自定义" };

            // Keep the native text host, ComboBox keyboard model and dropdown scroll behavior.
            private const string InputStyles = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <ControlTemplate x:Key='EditorInput' TargetType='Control'>
    <Border x:Name='Field' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
            BorderThickness='1' CornerRadius='5'>
      <ScrollViewer x:Name='PART_ContentHost' Focusable='False' HorizontalScrollBarVisibility='Hidden'
                    VerticalScrollBarVisibility='Hidden' VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property='IsKeyboardFocusWithin' Value='True'><Setter TargetName='Field' Property='BorderBrush' Value='{DynamicResource Focus}'/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>
  <Style x:Key='EditorOption' TargetType='ComboBoxItem'>
    <Setter Property='Foreground' Value='{DynamicResource Ink}'/>
    <Setter Property='Background' Value='{DynamicResource Surface}'/>
    <Setter Property='HorizontalContentAlignment' Value='Stretch'/>
    <Setter Property='Template'><Setter.Value>
      <ControlTemplate TargetType='ComboBoxItem'>
        <Border x:Name='Fill' CornerRadius='3' Background='{TemplateBinding Background}' Padding='9,5'>
          <ContentPresenter/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsSelected' Value='True'><Setter TargetName='Fill' Property='Background' Value='{DynamicResource TabFill}'/></Trigger>
          <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Fill' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
  <ControlTemplate x:Key='EditorCombo' TargetType='ComboBox'>
    <Grid>
      <Border x:Name='Field' CornerRadius='5' BorderThickness='1'
              BorderBrush='{TemplateBinding BorderBrush}' Background='{TemplateBinding Background}'/>
      <ToggleButton Focusable='False' ClickMode='Press'
                    IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
        <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border Background='Transparent'/></ControlTemplate></ToggleButton.Template>
      </ToggleButton>
      <Grid Margin='{TemplateBinding Padding}' IsHitTestVisible='False'>
        <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='18'/></Grid.ColumnDefinitions>
        <ContentPresenter x:Name='Choice' VerticalAlignment='Center' Content='{TemplateBinding SelectionBoxItem}'
                          ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' ContentTemplateSelector='{TemplateBinding ItemTemplateSelector}'/>
        <Path Grid.Column='1' Stroke='{DynamicResource Secondary}' StrokeThickness='1.5' Data='M 1 1 L 5 5 L 9 1'
              VerticalAlignment='Center' HorizontalAlignment='Center'/>
      </Grid>
      <Popup x:Name='PART_Popup' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' Focusable='False'
             AllowsTransparency='True' PlacementTarget='{Binding ElementName=Field}'>
        <Border MinWidth='{Binding ActualWidth, ElementName=Field}' MaxHeight='{TemplateBinding MaxDropDownHeight}'
                CornerRadius='5' Padding='3' Background='{DynamicResource Surface}' BorderBrush='{DynamicResource Line}' BorderThickness='1'>
          <ScrollViewer CanContentScroll='True' HorizontalScrollBarVisibility='Disabled' VerticalScrollBarVisibility='Auto'>
            <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/>
          </ScrollViewer>
        </Border>
      </Popup>
    </Grid>
    <ControlTemplate.Triggers>
      <Trigger Property='IsKeyboardFocusWithin' Value='True'><Setter TargetName='Field' Property='BorderBrush' Value='{DynamicResource Focus}'/></Trigger>
      <Trigger Property='IsEnabled' Value='False'>
        <Setter TargetName='Field' Property='Background' Value='{DynamicResource Raised}'/>
        <Setter Property='Foreground' Value='{DynamicResource Secondary}'/>
      </Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>
</ResourceDictionary>";

            private readonly Account existing;
            private readonly ComboBox provider = new ComboBox();
            private readonly TextBox alias = Box();
            private readonly TextBlock hint = new TextBlock();
            private readonly Button portal = new Button();
            private readonly StackPanel credentials = new StackPanel();
            private readonly PasswordBox password = new PasswordBox();
            private readonly StackPanel manual = new StackPanel();
            private readonly ComboBox unit = new ComboBox();
            private readonly TextBox customUnit = Box();
            private readonly TextBox remaining = Box();
            private readonly TextBox limit = Box();
            private readonly DatePicker date = new DatePicker();
            private readonly TextBox time = Box();
            private readonly TextBlock error = new TextBlock();
            private string previousDefault;
            private string previousLimit = "";
            private bool invalidDate;
            internal Account Result;

            internal Editor(Account account, Provider initial)
            {
                existing = account;
                Language = XmlLanguage.GetLanguage("zh-CN");
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
                FontSize = 13;
                Foreground = Ink;
                Background = Palette.Brush("Canvas");
                Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(InputStyles));
                Resources[SystemColors.HighlightBrushKey] = Palette.Brush("Primary");
                Resources[SystemColors.HighlightTextBrushKey] = Palette.Brush("OnPrimary");
                Resources[SystemColors.WindowBrushKey] = Field;
                Resources[SystemColors.WindowTextBrushKey] = Ink;
                SourceInitialized += delegate { Palette.ApplyChrome(this); };
                Title = existing == null ? "添加账户" : "编辑账户";
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
                Width = Math.Min(478, SystemParameters.WorkArea.Width - 12);
                MinWidth = Math.Min(340, Width);
                MaxHeight = Math.Max(200, SystemParameters.WorkArea.Height - 18);
                SizeToContent = SizeToContent.Height;
                ShowInTaskbar = false;
                UseLayoutRounding = true;

                var layout = new Grid { Background = Background };
                layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Content = layout;
                var heading = new TextBlock { Text = Title, FontSize = 25, FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(22, 16, 22, 6) };
                layout.Children.Add(heading);

                var fields = new StackPanel { Margin = new Thickness(22, 0, 22, 13) };
                var scroll = new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
                Grid.SetRow(scroll, 1);
                layout.Children.Add(scroll);
                ComboStyle(provider);
                provider.ItemsSource = Catalog.All;
                provider.IsEnabled = existing == null;
                AddField(fields, "数据源", provider);
                var info = new StackPanel();
                hint.Foreground = Palette.Brush("Secondary");
                hint.TextWrapping = TextWrapping.Wrap;
                hint.FontSize = 12;
                info.Children.Add(hint);
                portal.Content = "打开官方页面 ↗";
                portal.Foreground = Palette.Brush("Accent");
                portal.Background = Brushes.Transparent;
                portal.BorderBrush = Brushes.Transparent;
                portal.BorderThickness = new Thickness(1);
                portal.FontSize = 12;
                portal.Padding = new Thickness(3, 2, 3, 2);
                portal.HorizontalAlignment = HorizontalAlignment.Left;
                portal.Cursor = System.Windows.Input.Cursors.Hand;
                portal.Click += delegate { OpenPortal(); };
                info.Children.Add(portal);
                fields.Children.Add(new Border { Background = Palette.Brush("Header"), Padding = new Thickness(10, 7, 10, 7),
                    CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 7, 0, 0), Child = info });
                AddField(fields, "账户名称", alias);
                password.Padding = FieldPadding;
                password.Foreground = Ink;
                password.Background = Field;
                password.BorderBrush = Edge;
                password.CaretBrush = Ink;
                password.SelectionBrush = Palette.Brush("Primary");
                password.SelectionTextBrush = Palette.Brush("OnPrimary");
                password.SelectionOpacity = 1;
                password.SetResourceReference(Control.TemplateProperty, "EditorInput");
                password.MinHeight = 31;
                AddField(credentials, existing == null || string.IsNullOrEmpty(existing.Secret) ? "API 密钥" : "API 密钥（留空保留原密钥）", password);
                fields.Children.Add(credentials);

                ComboStyle(unit);
                unit.ItemsSource = Units;
                var unitLine = new Grid();
                unitLine.ColumnDefinitions.Add(new ColumnDefinition());
                unitLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                unitLine.Children.Add(unit);
                customUnit.Width = 145;
                customUnit.Margin = new Thickness(8, 0, 0, 0);
                customUnit.ToolTip = "填写自定义单位，如「积分」。";
                Grid.SetColumn(customUnit, 1);
                unitLine.Children.Add(customUnit);
                AddField(manual, "额度单位", unitLine);
                manual.Children.Add(Pair("当前剩余", remaining, "总额度（可选）", limit));
                StyleDate(date);
                date.SelectedDateFormat = DatePickerFormat.Short;
                date.DateValidationError += delegate { invalidDate = true; };
                date.SelectedDateChanged += delegate { invalidDate = false; };
                time.Text = "00:00";
                time.ToolTip = "24 小时制，例如 18:30。";
                manual.Children.Add(Pair("重置日期（可选）", date, "当地时间（HH:mm）", time));
                fields.Children.Add(manual);

                var footer = new StackPanel { Margin = new Thickness(22, 10, 22, 14) };
                error.Foreground = Palette.Brush("Warning");
                error.TextWrapping = TextWrapping.Wrap;
                error.Margin = new Thickness(0, 0, 0, 6);
                error.Visibility = Visibility.Collapsed;
                footer.Children.Add(error);
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                var cancel = ActionButton("取消", false);
                cancel.IsCancel = true;
                var save = ActionButton("保存账户", true);
                save.Margin = new Thickness(8, 0, 0, 0);
                save.IsDefault = true;
                save.Click += delegate { Commit(); };
                buttons.Children.Add(cancel);
                buttons.Children.Add(save);
                footer.Children.Add(buttons);
                var bottom = new Border { BorderBrush = Edge, BorderThickness = new Thickness(0, 1, 0, 0), Child = footer };
                Grid.SetRow(bottom, 2);
                layout.Children.Add(bottom);

                provider.SelectionChanged += delegate { ProviderChanged(); };
                unit.SelectionChanged += delegate { UnitChanged(); };
                provider.SelectedItem = initial;
                if (existing != null)
                {
                    alias.Text = existing.Name;
                    if (initial.Manual) RestoreManual();
                }
            }

            // The platform calendar contains light backgrounds in its month and year templates.
            // Keep that native popup and its text field on one explicit light palette in either mode.
            private static void StyleDate(DatePicker picker)
            {
                Brush darkInk = new SolidColorBrush(Color.FromRgb(32, 41, 58));
                Brush select = new SolidColorBrush(Color.FromRgb(78, 88, 163));
                picker.MinHeight = 31;
                picker.Foreground = darkInk;
                picker.Background = Brushes.White;
                picker.BorderBrush = Edge;
                picker.Resources[SystemColors.WindowBrushKey] = Brushes.White;
                picker.Resources[SystemColors.WindowTextBrushKey] = darkInk;
                picker.Resources[SystemColors.ControlTextBrushKey] = darkInk;
                picker.Resources[SystemColors.HighlightBrushKey] = select;
                picker.Resources[SystemColors.HighlightTextBrushKey] = Brushes.White;
                var calendar = new Style(typeof(System.Windows.Controls.Calendar));
                calendar.Setters.Add(new Setter(Control.ForegroundProperty, darkInk));
                calendar.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.White));
                picker.CalendarStyle = calendar;
                var input = new Style(typeof(DatePickerTextBox));
                input.Setters.Add(new Setter(Control.ForegroundProperty, darkInk));
                input.Setters.Add(new Setter(TextBoxBase.CaretBrushProperty, darkInk));
                input.Setters.Add(new Setter(TextBoxBase.SelectionBrushProperty, select));
                input.Setters.Add(new Setter(TextBoxBase.SelectionTextBrushProperty, Brushes.White));
                input.Setters.Add(new Setter(TextBoxBase.SelectionOpacityProperty, 1d));
                picker.Resources[typeof(DatePickerTextBox)] = input;
            }

            private static TextBox Box()
            {
                var field = new TextBox { Foreground = Ink, Background = Field, BorderBrush = Edge,
                    SelectionBrush = Palette.Brush("Primary"), SelectionTextBrush = Palette.Brush("OnPrimary"),
                    SelectionOpacity = 1, CaretBrush = Ink, Padding = FieldPadding, MinHeight = 31,
                    VerticalContentAlignment = VerticalAlignment.Center };
                field.SetResourceReference(Control.TemplateProperty, "EditorInput");
                return field;
            }

            private static void ComboStyle(ComboBox field)
            {
                field.BorderBrush = Edge;
                field.Background = Field;
                field.Foreground = Ink;
                field.Padding = FieldPadding;
                field.MinHeight = 32;
                field.VerticalContentAlignment = VerticalAlignment.Center;
                field.SetResourceReference(Control.TemplateProperty, "EditorCombo");
                field.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "EditorOption");
            }

            private static void AddField(Panel panel, string caption, UIElement control)
            {
                panel.Children.Add(new TextBlock { Text = caption, FontWeight = FontWeights.SemiBold, FontSize = 12,
                    Margin = new Thickness(0, 10, 0, 4) });
                System.Windows.Automation.AutomationProperties.SetName(control, caption);
                panel.Children.Add(control);
            }

            private static Grid Pair(string leftTitle, UIElement left, string rightTitle, UIElement right)
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                var first = new StackPanel { Margin = new Thickness(0, 0, 5, 0) };
                var second = new StackPanel { Margin = new Thickness(5, 0, 0, 0) };
                AddField(first, leftTitle, left);
                AddField(second, rightTitle, right);
                Grid.SetColumn(second, 1);
                grid.Children.Add(first);
                grid.Children.Add(second);
                return grid;
            }

            private static Button ActionButton(string label, bool primary)
            {
                return new Button { Content = label, Foreground = primary ? Palette.Brush("OnPrimary") : Ink,
                    Background = primary ? Palette.Brush("Primary") : Field, BorderBrush = primary ? Palette.Brush("Primary") : Edge,
                    Padding = new Thickness(14, 6, 14, 6), MinWidth = 70, Cursor = System.Windows.Input.Cursors.Hand };
            }

            private void ProviderChanged()
            {
                var source = provider.SelectedItem as Provider;
                if (source == null) return;
                if (string.IsNullOrWhiteSpace(alias.Text) || alias.Text == previousDefault) alias.Text = source.Name;
                previousDefault = source.Name;
                password.Clear();
                hint.Text = source.Help;
                portal.Visibility = string.IsNullOrEmpty(source.Link) ? Visibility.Collapsed : Visibility.Visible;
                manual.Visibility = source.Manual ? Visibility.Visible : Visibility.Collapsed;
                credentials.Visibility = source.UsesKey ? Visibility.Visible : Visibility.Collapsed;
                if (source.Manual) unit.SelectedItem = source.Plan ? "%" : "USD";
                error.Visibility = Visibility.Collapsed;
            }

            private void UnitChanged()
            {
                bool percent = (string)unit.SelectedItem == "%";
                if (percent && !limit.IsReadOnly) { previousLimit = limit.Text; limit.Text = "100"; }
                if (!percent && limit.IsReadOnly) limit.Text = previousLimit;
                limit.IsReadOnly = percent;
                limit.Background = percent ? Palette.Brush("Raised") : Field;
                customUnit.Visibility = (string)unit.SelectedItem == "自定义" ? Visibility.Visible : Visibility.Collapsed;
            }

            private void RestoreManual()
            {
                string stored = existing.ManualUnit;
                if (!string.IsNullOrEmpty(stored))
                {
                    unit.SelectedItem = Units.Contains(stored) ? stored : "自定义";
                    if ((string)unit.SelectedItem == "自定义") customUnit.Text = stored;
                }
                remaining.Text = existing.ManualRemaining.HasValue ? existing.ManualRemaining.Value.ToString(CultureInfo.CurrentCulture) : "";
                if (!limit.IsReadOnly && existing.ManualLimit.HasValue) limit.Text = existing.ManualLimit.Value.ToString(CultureInfo.CurrentCulture);
                if (existing.ManualReset.HasValue)
                {
                    DateTime local = existing.ManualReset.Value;
                    if (local.Kind == DateTimeKind.Utc) local = local.ToLocalTime();
                    date.SelectedDate = local.Date;
                    time.Text = local.ToString("HH:mm", CultureInfo.InvariantCulture);
                }
            }

            private void OpenPortal()
            {
                string url = ((Provider)provider.SelectedItem).Link;
                if (string.IsNullOrEmpty(url)) return;
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception) { Fail("系统未能打开默认浏览器。", portal); }
            }

            private bool Fail(string message, UIElement control)
            {
                error.Text = message;
                error.Visibility = Visibility.Visible;
                control.Focus();
                return false;
            }

            private void Commit()
            {
                var source = (Provider)provider.SelectedItem;
                var item = new Account { Id = existing == null ? Guid.NewGuid().ToString("N") : existing.Id,
                    Provider = source.Id, Name = alias.Text.Trim() };
                if (item.Name.Length == 0) { Fail("请填写账户名称。", alias); return; }
                if (source.UsesKey)
                {
                    string key = password.Password.Trim();
                    if (key.Length == 0 && existing != null) key = existing.Secret ?? "";
                    if (key.Length == 0) { Fail("请填写此数据源对应的密钥。", password); return; }
                    if (key.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) { Fail("请检查密钥中的空格或换行。", password); return; }
                    item.Secret = key;
                }
                if (source.Manual)
                {
                    if (!ReadManual(item, source)) return;
                }
                else if (existing != null && source.Id == existing.Provider && (!source.UsesKey || item.Secret == existing.Secret))
                    item.Last = existing.Last;
                Result = item;
                DialogResult = true;
            }

            private static bool TryAmount(string value, out decimal amount)
            {
                const NumberStyles format = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
                return decimal.TryParse(value.Trim(), format, CultureInfo.CurrentCulture, out amount) ||
                    decimal.TryParse(value.Trim(), format, CultureInfo.InvariantCulture, out amount);
            }

            private bool ReadManual(Account item, Provider source)
            {
                item.ManualUnit = (string)unit.SelectedItem == "自定义" ? customUnit.Text.Trim() : (string)unit.SelectedItem;
                if (string.IsNullOrEmpty(item.ManualUnit)) return Fail("请填写额度单位。", customUnit);
                decimal value;
                if (!TryAmount(remaining.Text, out value)) return Fail("请填写有效的剩余额度。", remaining);
                bool percent = item.ManualUnit == "%";
                if (percent && (value < 0 || value > 100)) return Fail("百分比剩余额度应在 0 到 100 之间。", remaining);
                if (value < 0 && (source.Plan || (item.ManualUnit != "USD" && item.ManualUnit != "CNY")))
                    return Fail("剩余额度应大于或等于零。", remaining);
                item.ManualRemaining = value;
                decimal cap;
                if (percent) item.ManualLimit = 100;
                else if (!string.IsNullOrWhiteSpace(limit.Text))
                {
                    if (!TryAmount(limit.Text, out cap) || cap <= 0) return Fail("总额度应为大于零的数值。", limit);
                    if (value > cap) return Fail("剩余额度超出了总额度，请检查两个数值。", remaining);
                    item.ManualLimit = cap;
                }
                if (invalidDate) return Fail("请选择有效的重置日期。", date);
                if (date.SelectedDate.HasValue)
                {
                    DateTime parsedTime;
                    string clock = string.IsNullOrWhiteSpace(time.Text) ? "00:00" : time.Text.Trim();
                    if (!DateTime.TryParseExact(clock, new string[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture,
                        DateTimeStyles.NoCurrentDateDefault, out parsedTime)) return Fail("重置时间请使用 24 小时制，例如 18:30。", time);
                    DateTime local = DateTime.SpecifyKind(date.SelectedDate.Value.Date + parsedTime.TimeOfDay, DateTimeKind.Local);
                    if (TimeZoneInfo.Local.IsInvalidTime(local)) return Fail("当地时区跳过此时间，请选择其他重置时间。", time);
                    item.ManualReset = local;
                }
                else if (!string.IsNullOrWhiteSpace(time.Text) && time.Text.Trim() != "00:00")
                    return Fail("填写了重置时间，请同时选择日期。", date);
                item.Last = new Snapshot { FetchedUtc = DateTime.UtcNow };
                item.Last.Metrics.Add(new Metric { Label = source.Plan ? "套餐剩余" : "可用额度", Value = value,
                    Unit = item.ManualUnit, Limit = item.ManualLimit,
                    ResetUtc = item.ManualReset.HasValue ? item.ManualReset.Value.ToUniversalTime() : (DateTime?)null });
                return true;
            }
        }
    }
}
