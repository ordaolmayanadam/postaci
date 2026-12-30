using System.Text.RegularExpressions;

namespace ExchangeMail.Core.Tests;

/// <summary>
/// Windows' design guidelines in the app: no text below the type ramp's smallest size (Caption, 12), corners from the
/// Fluent set, a title bar that fades while the window is inactive, F6 between panes, Windows' animation setting and
/// high contrast colors respected, the full set of app icon sizes.
/// </summary>
public class DesignGuidelineTests
{
    // Full path: the test's own folder is under bin, which the sources below leave out.
    private static readonly string AppFolder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ExchangeMail.App"));

    private static IEnumerable<(string Name, string Text)> Sources(string pattern)
    {
        var sources = Directory.EnumerateFiles(AppFolder, pattern, SearchOption.AllDirectories)
            .Where(f => Path.GetRelativePath(AppFolder, f).Split(Path.DirectorySeparatorChar)[0] is not ("obj" or "bin"))
            .Select(f => (Path.GetFileName(f), File.ReadAllText(f)))
            .ToList();
        Assert.NotEmpty(sources);
        return sources;
    }

    [Fact]
    public void No_text_is_smaller_than_the_caption_size()
    {
        var small = new List<string>();
        foreach (var (name, text) in Sources("*.xaml"))
            foreach (Match m in Regex.Matches(text, @"<(TextBlock|Run)\b[^>]*?\bFontSize=""(\d+)"""))
                if (int.Parse(m.Groups[2].Value) < 12) small.Add($"{name}: {m.Groups[1].Value} {m.Groups[2].Value}");
        // Built in code: the calendar's hour labels and blocks, the availability rows.
        foreach (var (name, text) in Sources("*.cs"))
            foreach (Match m in Regex.Matches(text, @"FontSize = (\d+) \* Ui\.TextScale"))
                if (int.Parse(m.Groups[1].Value) < 12) small.Add($"{name}: {m.Groups[1].Value}");

        Assert.Empty(small);
    }

    [Fact]
    public void Corners_are_four_or_eight()
    {
        // 4 for what sits in a page, 8 for cards and overlays; 10 only rounds a short pill off completely.
        var odd = Sources("*.xaml")
            .SelectMany(s => Regex.Matches(s.Text, @"CornerRadius=""(\d+)""").Select(m => (s.Name, Value: int.Parse(m.Groups[1].Value))))
            .Where(c => c.Value is not (0 or 4 or 8 or 10))
            .Select(c => $"{c.Name}: {c.Value}");

        Assert.Empty(odd);
    }

    [Fact]
    public void The_title_bar_fades_while_another_window_is_active()
    {
        var code = File.ReadAllText(Path.Combine(AppFolder, "MainWindow.xaml.cs"));

        Assert.Contains("TitleContent.Opacity = e.WindowActivationState == WindowActivationState.Deactivated ? 0.5 : 1", code);
        Assert.Contains(@"x:Name=""TitleContent"" Orientation=""Horizontal"" Spacing=""16""", File.ReadAllText(Path.Combine(AppFolder, "MainWindow.xaml")));
    }

    private static string Source(params string[] path) => File.ReadAllText(Path.Combine([AppFolder, .. path]));

    [Theory]
    [InlineData("MailPage", "Mail", new[] { "FolderPane", "ListPane", "ReadingPane" })]
    [InlineData("ContactsPage", "Contacts", new[] { "ListPane", "DetailPane" })]
    [InlineData("CalendarPage", "Calendar", new[] { "MonthPane", "AgendaPane", "DetailPane" })]
    public void F6_and_shift_F6_move_between_the_panes_of_every_page(string page, string prefix, string[] panes)
    {
        var xaml = Source("Views", page + ".xaml");
        Assert.Contains(@"<KeyboardAccelerator Key=""F6"" Invoked=""OnPaneAccelerator"" />", xaml);
        Assert.Contains(@"<KeyboardAccelerator Key=""F6"" Modifiers=""Shift"" Invoked=""OnPaneAccelerator"" />", xaml);
        // Named for Narrator, and visited in this order by the one shared F6 helper.
        foreach (var pane in panes)
            Assert.Matches($@"x:Name=""{pane}""[^>]*AutomationProperties\.Name=""\{{h:L Key={prefix}_{pane}\}}""", xaml);
        Assert.Matches(@"Ui\.FocusNextPane\(XamlRoot, sender,\s*" + string.Join(@"[\s\S]*?", panes.Select(p => $@"\({p},")),
            Source("Views", page + ".xaml.cs"));
        // Listed in Settings' shortcut list, with the shortcuts for every page.
        var shortcuts = Source("Helpers", "Shortcuts.cs");
        var navigation = shortcuts[shortcuts.IndexOf("Shortcuts_GroupNavigation", StringComparison.Ordinal)..shortcuts.IndexOf("Strings.Nav_Mail,", StringComparison.Ordinal)];
        Assert.Contains(@"S(Strings.Shortcuts_NextPane, [""F6""])", navigation);
        Assert.Contains(@"S(Strings.Shortcuts_PreviousPane, [""Shift"", ""F6""])", navigation);
    }

    [Fact]
    public void The_apps_own_animations_follow_windows_animation_effects()
    {
        Assert.Contains("if (ViewModel.ShowListSkeleton && Ui.AnimationsEnabled) pulse.Begin();", Source("Views", "MailPage.xaml.cs"));
        Assert.Contains("_view.OpacityTransition = Ui.AnimationsEnabled ?", Source("Helpers", "HtmlViewer.cs"));
        // The conversation chevron's turn, and no fixed transition left in the markup.
        Assert.Contains(@"RotationTransition=""{x:Bind h:Ui.ChevronTurn()}""", Source("Views", "MailPage.xaml"));
        Assert.Contains("ChevronTurn() => AnimationsEnabled ?", Source("Helpers", "Ui.cs"));
        Assert.DoesNotContain(Sources("*.xaml"), s => s.Text.Contains("<ScalarTransition", StringComparison.Ordinal));
    }

    [Fact]
    public void High_contrast_themes_get_system_colors_for_search_marks_and_caption_buttons()
    {
        var marks = Source("Helpers", "SearchMarks.cs");
        Assert.Contains(@"Palette.SystemColor(""SystemColorHighlightColor"")", marks);
        Assert.Contains(@"Palette.SystemColor(""SystemColorHighlightTextColor"")", marks);

        var ui = Source("Helpers", "Ui.cs");
        var caption = ui[ui.IndexOf("public static void ApplyCaptionTheme", StringComparison.Ordinal)..];
        Assert.StartsWith("if (Palette.IsHighContrast)", caption[caption.IndexOf("var bar = window.AppWindow.TitleBar;", StringComparison.Ordinal)..]
            .Split('\n', 2)[1].TrimStart());
        Assert.Contains("Palette.HighContrastChanged += OnHighContrastChanged;", ui);
        // Both windows follow it, not only the theme.
        Assert.Contains("WindowHelper.FollowCaptionTheme(this, themed);", Source("MainWindow.xaml.cs"));
        Assert.Contains("WindowHelper.FollowCaptionTheme(this, _view);", Source("Views", "ComposeWindow.cs"));
    }

    [Fact]
    public void Confirmations_name_their_action_and_cancel_never_yes_or_no()
    {
        var ui = Source("Helpers", "Ui.cs");
        Assert.Contains("public static async Task<bool> ConfirmAsync(XamlRoot root, string title, string message, string confirm)", ui);
        Assert.Contains("PrimaryButtonText = confirm,", ui);
        Assert.Contains("CloseButtonText = Strings.Common_Cancel,", ui);
        var strings = File.ReadAllText(Path.Combine(AppFolder, "..", "ExchangeMail.Core", "Localization", "Strings.resx"));
        Assert.DoesNotContain(@"name=""Common_Yes""", strings);
        Assert.DoesNotContain(@"name=""Common_No""", strings);
    }

    [Fact]
    public void Mail_contacts_and_calendar_show_the_same_undo_bar()
    {
        // In the same place on each: the bottom row, right over the count.
        foreach (var page in new[] { "MailPage.xaml", "ContactsPage.xaml", "CalendarPage.xaml" })
            Assert.Matches(@"<StackPanel Grid\.Row=""3"">\s*<!--[^>]*-->\s*<controls:UndoBar Margin=""12,8,12,0"" Offer=""\{x:Bind ViewModel\.Undo(, Mode=OneWay)?\}"" />\s*<!--\s*The count",
                Source("Views", page));
        // One bar: no page draws its own or handles Ctrl+Z for it.
        Assert.DoesNotContain(Sources("*.xaml"), s => s.Name != "UndoBar.xaml" && s.Text.Contains("Key=Mail_Undo}", StringComparison.Ordinal));
        Assert.DoesNotContain(Sources("*.cs"), s => s.Name != "UndoBar.xaml.cs" && s.Text.Contains("OnUndoAccelerator", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("MailPage.xaml", "h:Ui.VisibleIfTextAndNot(ViewModel.StatusText, ViewModel.IsSearchActive)")]
    [InlineData("ContactsPage.xaml", "h:Ui.VisibleIfText(ViewModel.StatusText)")]
    [InlineData("CalendarPage.xaml", "h:Ui.VisibleIfText(ViewModel.StatusText)")]
    public void The_count_strip_is_gone_while_there_is_no_count(string page, string visibility)
    {
        // An empty folder, the directory before a search, an empty week: no bar with a line and nothing in it.
        Assert.Contains($@"<Border BorderBrush=""{{ThemeResource DividerStrokeColorDefaultBrush}}"" BorderThickness=""0,1,0,0"" Visibility=""{{x:Bind {visibility}, Mode=OneWay, FallbackValue=Collapsed}}"">",
            Source("Views", page));
    }

    [Fact]
    public void The_weeks_all_day_row_is_labelled()
    {
        var grid = Source("Controls", "WeekGridView.cs");
        var label = grid.IndexOf("Text = ExchangeMail.Core.Localization.Strings.Calendar_AllDay,", StringComparison.Ordinal);
        Assert.True(label > 0);
        // In the hours' column (column 0 of the all-day row), in the hour labels' size.
        Assert.Contains("_allDay.Children.Add(new TextBlock", grid[(label - 200)..label]);
        Assert.Contains("FontSize = 12 * Ui.TextScale,", grid[label..(label + 200)]);
    }

    [Fact]
    public void Every_dialog_with_choices_has_a_cancel_button()
    {
        // Dialogs built in code: a primary choice comes with Cancel (or Close), so none is left to Escape alone.
        foreach (var (name, text) in Sources("*.cs"))
            foreach (Match m in Regex.Matches(text, @"new ContentDialog\b(?<body>.*?)\}\s*(;|\.ShowAsync)", RegexOptions.Singleline))
                if (m.Groups["body"].Value.Contains("PrimaryButtonText", StringComparison.Ordinal))
                    Assert.True(m.Groups["body"].Value.Contains("CloseButtonText", StringComparison.Ordinal), $"{name}: a dialog without Cancel");
    }

    [Fact]
    public void A_closed_undo_bar_leaves_no_gap_under_the_count_strips()
    {
        // Its visibility binding applies before the first layout, so the closed bar never reserves room under the strip.
        Assert.Matches(@"InitializeComponent\(\);[\s\S]*?Bindings\.Initialize\(\);", Source("Controls", "UndoBar.xaml.cs"));
        Assert.Contains(@"Visibility=""{x:Bind Offer.IsOpen, Mode=OneWay, FallbackValue=Collapsed}""", Source("Controls", "UndoBar.xaml"));
    }

    [Fact]
    public void Ended_and_cancelled_events_fade_in_the_month_agenda_as_in_the_week_view()
    {
        Assert.Contains(@"<StackPanel Padding=""0,4"" Opacity=""{x:Bind h:Ui.FullInHighContrast(RestingOpacity)}"">", Source("Views", "CalendarPage.xaml"));
        Assert.Contains("RestingOpacity(CalendarEntryViewModel entry) => Ui.FullInHighContrast(entry.RestingOpacity);", Source("Controls", "WeekGridView.cs"));
        Assert.Contains("FullInHighContrast(double opacity) => Palette.IsHighContrast ? 1 : opacity;", Source("Helpers", "Ui.cs"));
    }

    [Fact]
    public void The_month_view_names_weekdays_as_the_week_view_does_on_the_cards_own_background()
    {
        Assert.Contains(@"DayOfWeekFormat=""{}{dayofweek.abbreviated}""", Source("Views", "CalendarPage.xaml"));
        // The dark theme's own calendar background is near black, darker than every other card.
        Assert.Matches(@"x:Name=""MonthView""\s+HorizontalAlignment=""Stretch""\s+Background=""\{ThemeResource CardBackgroundFillColorDefaultBrush\}""", Source("Views", "CalendarPage.xaml"));
        // The translucent dark background laid over itself made the weekday row a darker band.
        Assert.Contains(@"<Grid x:Name=""WeekDayNames"" Background=""Transparent""", Source("Views", "MonthViewStyle.xaml"));
    }

    [Fact]
    public void The_message_lists_day_headings_start_where_the_folder_name_does()
    {
        Assert.Matches(@"<DataTemplate x:DataType=""vm:MessageGroup"">\s*<TextBlock\s+Margin=""12,12,12,2""", Source("Views", "MailPage.xaml"));
    }

    [Fact]
    public void A_message_row_leads_with_the_sender_and_marks_unread_with_the_dot_alone()
    {
        var xaml = Source("Views", "MailPage.xaml");

        // Sender semibold read or not, then a smaller subject, then two gray lines of preview.
        Assert.Matches(@"x:Name=""SenderText""\s+Text=""\{x:Bind Sender, Mode=OneWay\}""\s+FontWeight=""SemiBold""", xaml);
        Assert.Matches(@"x:Name=""SubjectText""[^>]*Style=""\{StaticResource CaptionTextBlockStyle\}""[^>]*TextWrapping=""NoWrap""", xaml);
        Assert.DoesNotMatch(@"x:Name=""SubjectText""[^>]*FontWeight", xaml);
        Assert.Matches(@"x:Name=""PreviewText""[^>]*MaxLines=""2""[^>]*TextWrapping=""Wrap""", xaml);
        Assert.Matches(@"<Ellipse[^>]*Fill=""\{ThemeResource UnreadCountSolidBrush\}""[^>]*Visibility=""\{x:Bind IsUnread, Mode=OneWay\}""", xaml);
    }

    [Fact]
    public void Accepting_a_meeting_that_is_over_is_not_the_suggested_answer()
    {
        Assert.Matches(@"CommandParameter=""Accept""\s+Style=""\{x:Bind h:Ui\.AccentUnless\(ViewModel\.IsInvitationOver\), Mode=OneWay\}""", Source("Views", "MailPage.xaml"));
    }

    [Fact]
    public void The_reply_outside_the_organization_has_an_example_and_the_width_of_the_one_inside()
    {
        var page = Source("Views", "SettingsPage.xaml");
        Assert.Contains(@"PlaceholderText=""{h:L Key=Settings_ExternalReplyPlaceholder}""", page);
        Assert.Matches(@"<toolkit:SettingsCard\s+Padding=""58,8,16,16""\s+HorizontalContentAlignment=""Stretch""\s+ContentAlignment=""Vertical"">\s*<StackPanel Spacing=""8"">\s*<Grid>\s*<RadioButtons", page);
    }

    [Fact]
    public void The_all_day_label_fits_on_one_line_in_the_time_column()
    {
        Assert.Contains("private const double TimeColumnWidth = 60;", Source("Controls", "WeekGridView.cs"));
    }

    [Fact]
    public void The_reading_pane_placeholder_has_the_empty_lists_round_icon_tile()
    {
        var page = Source("Views", "MailPage.xaml");
        var placeholder = Regex.Match(page, @"Visibility=""\{x:Bind ViewModel\.ShowPlaceholder, Mode=OneWay\}"">(.*?)<TextBlock", RegexOptions.Singleline);
        Assert.True(placeholder.Success);
        Assert.Contains(@"<Ellipse Fill=""{ThemeResource ControlAltFillColorTertiaryBrush}"" />", placeholder.Groups[1].Value);
        Assert.Matches(@"<FontIcon\s+FontSize=""26""\s+Foreground=""\{ThemeResource TextFillColorSecondaryBrush\}""\s+Glyph=""&#xE715;"" />", placeholder.Groups[1].Value);
    }

    [Fact]
    public void The_agenda_marks_the_selected_event_without_a_bar_beside_its_color_bar()
    {
        var agenda = Regex.Match(Source("Views", "CalendarPage.xaml"), @"x:Name=""AgendaList"".*?</ListView.Resources>", RegexOptions.Singleline).Value;
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
            Assert.Contains($@"<SolidColorBrush x:Key=""ListViewItemSelectionIndicator{state}Brush"" Color=""Transparent"" />", agenda);
    }

    public static TheoryData<string, int, int> AppIcons()
    {
        var icons = new TheoryData<string, int, int>();
        foreach (var size in new[] { 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256 })
            foreach (var alt in new[] { "", "_altform-unplated", "_altform-lightunplated" })
                icons.Add($"Square44x44Logo.targetsize-{size}{alt}.png", size, size);
        foreach (var (scale, k) in new[] { (100, 1.0), (125, 1.25), (150, 1.5), (200, 2.0), (400, 4.0) })
        {
            int R(int n) => (int)Math.Round(n * k, MidpointRounding.AwayFromZero);
            icons.Add($"Square44x44Logo.scale-{scale}.png", R(44), R(44));
            icons.Add($"Square150x150Logo.scale-{scale}.png", R(150), R(150));
            icons.Add($"Wide310x150Logo.scale-{scale}.png", R(310), R(150));
            icons.Add($"StoreLogo.scale-{scale}.png", R(50), R(50));
            icons.Add($"SplashScreen.scale-{scale}.png", R(620), R(300));
        }
        return icons;
    }

    [Theory]
    [MemberData(nameof(AppIcons))]
    public void Every_app_icon_size_windows_asks_for_is_there(string file, int width, int height)
    {
        var path = Path.Combine(AppFolder, "Assets", file);
        Assert.True(File.Exists(path), $"{file} is missing");
        // A PNG's size is in its header chunk: width and height as big-endian ints from byte 16.
        var header = new byte[24];
        using (var stream = File.OpenRead(path)) stream.ReadExactly(header);
        Assert.Equal((width, height), (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(16)),
            System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(20))));
    }

    [Fact]
    public void A_bar_or_line_shown_for_a_text_goes_away_when_the_text_is_cleared()
    {
        // x:Bind does not call a function again when its argument becomes null: the error bar stayed open and empty
        // once the error was cleared. Its fallback value is what such a binding gives then.
        var missing = Sources("*.xaml")
            .SelectMany(s => Regex.Matches(s.Text, @"\{x:Bind h:Ui\.(HasText|VisibleIfText|VisibleIfTextAndNot)\([^}]*\}")
                .Where(m => !m.Value.Contains("FallbackValue=", StringComparison.Ordinal))
                .Select(m => $"{s.Name}: {m.Value}"));

        Assert.Empty(missing);
    }

    [Fact]
    public void The_search_scope_is_created_with_the_scope_of_its_search()
    {
        // The toolkit's Segmented goes back to its very first index when it is first shown: created with the page, it
        // turned a person's "show all" from all folders back to the open one.
        Assert.Matches(@"x:Name=""SearchScope""\s+x:Load=""\{x:Bind ViewModel\.IsSearchActive, Mode=OneWay\}""", Source("Views", "MailPage.xaml"));
    }

    [Fact]
    public void Save_is_ready_when_a_contact_dialog_opens_filled_in()
    {
        // Text set before the dialog is on screen raises no TextChanged, which left Save disabled until a name was typed.
        var code = Source("Views", "ContactDialog.xaml.cs");
        var filled = code.IndexOf("MobilePhoneBox.Text = existing.MobilePhone", StringComparison.Ordinal);
        Assert.Contains("UpdatePreview();", code[filled..code.IndexOf("/// <summary>", filled, StringComparison.Ordinal)]);
    }

    [Fact]
    public void Every_dialog_of_our_own_has_the_look_of_the_other_dialogs()
    {
        // A class derived from ContentDialog does not get WinUI's style by itself: it had square corners, and the page
        // behind it turned pale instead of dark.
        var dialogs = Sources("*.xaml").Where(s => Regex.IsMatch(s.Text, @"<ContentDialog\s+x:Class=")).ToList();

        Assert.NotEmpty(dialogs);
        Assert.Empty(dialogs.Where(s => !s.Text.Contains(@"Style=""{StaticResource DefaultContentDialogStyle}""", StringComparison.Ordinal)).Select(s => s.Name));
    }
}
