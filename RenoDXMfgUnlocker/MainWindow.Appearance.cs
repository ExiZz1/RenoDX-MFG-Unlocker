using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Path = System.Windows.Shapes.Path;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private Border BuildAppearanceCard()
    {
        var applied = AppearanceResources.Resolve(applicationPreferences.Appearance);
        var panel = new StackPanel();
        panel.Children.Add(PageSectionHeading("Appearance", "Icon_tune"));

        var font = new ComboBox { Name = "AppearanceFont", Style = (Style)FindResource("MfgDarkComboBox") };
        var scale = new ComboBox { Name = "AppearanceScale", Style = font.Style };
        var density = new ComboBox { Name = "AppearanceDensity", Style = font.Style };
        var selectors = new WrapPanel();
        void AddSelector(string title, ComboBox selector)
        {
            var column = new StackPanel { Width = 190, Margin = new Thickness(0, 0, 10, 8) };
            var label = ToolText(title);
            selector.SetValue(AutomationProperties.LabeledByProperty, label);
            column.Children.Add(label);
            column.Children.Add(selector);
            selectors.Children.Add(column);
        }
        AddSelector("Interface font", font);
        AddSelector("Text scale", scale);
        AddSelector("Interface density", density);
        panel.Children.Add(selectors);

        var previewBody = new StackPanel();
        var preview = PageSurface(previewBody);
        preview.Name = "AppearancePreview";
        preview.Background = SetupWizardView.Brush("#11131A");
        preview.SetResourceReference(TextBlock.FontFamilyProperty, "InterfaceFont");
        preview.SetResourceReference(MarginProperty, "DensitySectionGap");
        previewBody.Children.Add(PageSectionHeading("Appearance preview", "Icon_tune"));
        var name = new DockPanel { LastChildFill = true };
        var icon = new Path { Width = 19, Height = 19, Margin = new Thickness(0, 0, 8, 0) };
        icon.SetResourceReference(StyleProperty, "ShellOutline");
        icon.SetResourceReference(Path.DataProperty, "Icon_star");
        name.Children.Add(icon);
        var sampleName = ToolText("Frame generation", 15);
        sampleName.FontWeight = FontWeights.SemiBold;
        name.Children.Add(sampleName);
        previewBody.Children.Add(name);
        previewBody.Children.Add(ToolText("Changes apply after restarting the game.", 13));
        var caption = ToolText("Saved value", 11);
        caption.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        previewBody.Children.Add(caption);
        var sample = new ComboBox { Style = font.Style, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 140 };
        sample.SetValue(AutomationProperties.LabeledByProperty, caption);
        sample.Items.Add(new ComboBoxItem { Content = "Enabled" });
        sample.Items.Add(new ComboBoxItem { Content = "Disabled" });
        sample.SelectedIndex = 0;
        previewBody.Children.Add(sample);
        panel.Children.Add(preview);

        var buttons = new WrapPanel();
        Button AddButton(string label)
        {
            var button = new Button { Content = label, Margin = new Thickness(0, 0, 8, 4) };
            buttons.Children.Add(button);
            return button;
        }
        var apply = AddButton("Apply appearance");
        var discard = AddButton("Discard appearance changes");
        var reset = AddButton("Reset appearance to defaults");
        apply.Name = "ApplyAppearance";
        discard.Name = "DiscardAppearance";
        reset.Name = "ResetAppearance";
        panel.Children.Add(buttons);

        font.Items.Add(new ComboBoxItem { Content = "Default" });
        foreach (var family in AppearanceResources.InstalledFonts)
        {
            var item = new ComboBoxItem { Content = family, Tag = family };
            LocalizedPresentation.SetPreserveOriginal(item, true);
            font.Items.Add(item);
        }
        foreach (var percent in AppearanceSettings.Scales)
        {
            var item = new ComboBoxItem { Content = $"{percent}%", Tag = percent };
            LocalizedPresentation.SetPreserveOriginal(item, true);
            scale.Items.Add(item);
        }
        foreach (var mode in Enum.GetValues<InterfaceDensity>())
            density.Items.Add(new ComboBoxItem { Content = mode.ToString(), Tag = mode });
        foreach (var selector in new[] { font, scale, density })
            selector.SelectedValuePath = nameof(FrameworkElement.Tag);

        bool settingSelection = false;
        AppearanceSettings Draft() => new(font.SelectedValue as string,
            scale.SelectedValue is int percent ? percent : 100,
            density.SelectedValue is InterfaceDensity mode ? mode : InterfaceDensity.Normal);
        void Refresh()
        {
            var draft = Draft();
            AppearanceResources.Apply(preview.Resources, draft);
            apply.IsEnabled = discard.IsEnabled = draft != applied;
            reset.IsEnabled = draft != AppearanceSettings.Default || applied != AppearanceSettings.Default;
        }
        void Select(AppearanceSettings value)
        {
            settingSelection = true;
            try
            {
                if (value.Typeface is null) font.SelectedIndex = 0;
                else font.SelectedValue = value.Typeface;
                scale.SelectedValue = value.Scale;
                density.SelectedValue = value.Density;
            }
            finally { settingSelection = false; }
            Refresh();
        }
        foreach (var selector in new[] { font, scale, density })
            selector.SelectionChanged += (_, _) => { if (!settingSelection) Refresh(); };
        discard.Click += (_, _) => Select(applied);
        void Commit(AppearanceSettings value)
        {
            var next = AppearanceResources.Resolve(value);
            try { applicationPreferences.SetAppearance(next); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                ShowThemeDialog("Appearance", "Could not save appearance settings.", true);
                return;
            }
            applied = next;
            AppearanceResources.Apply(Application.Current.Resources, next);
            Select(next);
        }
        reset.Click += (_, _) => Commit(AppearanceSettings.Default);
        apply.Click += (_, _) => Commit(Draft());
        Select(applied);

        var card = PageSurface(panel);
        card.SetResourceReference(MarginProperty, "DensitySectionGap");
        return card;
    }
}

