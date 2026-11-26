using System.Globalization;
using System.IO;
using JetQueries.Provider.Oracle;
using JetQueries.Provider.PostgreSql;
using JetQueries.Provider.Sqlite;
using JetQueries.Provider.SqlServer;
using JetQueries.Wpf.Views;
using UiKit.Theming;

namespace JetQueries.Wpf.Tests;

/// <summary>The connection editor's two steps, rendered in both themes.</summary>
[Collection(WpfUi.Name)]
public sealed class ConnectionDialogTests
{
    [Fact]
    public async Task The_type_list_the_form_and_the_connection_string_box_render()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(directory);

        var colours = await WpfTestHost.RunAsync(async () =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr");
            await using var env = new TestEnvironment();
            var editor = new ConnectionEditorViewModel(
                null, [new SqlServerProvider(), new OracleProvider(), new PostgreSqlProvider(), new SqliteProvider()], env.Store, env.Credentials, env.Manager, env.Jobs);
            var dialog = new ConnectionDialog(editor) { Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            dialog.Show();

            var results = new Dictionary<string, int>();
            async Task Shoot(string name)
            {
                foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                {
                    ThemeManager.Apply(theme, save: false);
                    await EditorActionsTests.Idle();
                    var suffix = theme == AppTheme.Dark ? "dark" : "light";
                    results[$"{name}-{suffix}"] = ResultGridViewTests.Capture(dialog, Path.Combine(directory, $"wpf-connection-{name}-{suffix}.png"));
                }
            }

            Assert.True(editor.IsChoosingType);
            await Shoot("types");

            editor.ChooseTypeCommand.Execute(editor.Providers.Single(static p => p.Provider is SqlServerProvider));
            editor.IsConnectionStringMode = true;
            editor.ConnectionString = "Server=10.20.30.40,1433;Database=Cards;User Id=app_reader;Password=x;TrustServerCertificate=True";
            await Shoot("string");

            editor.ApplyConnectionStringCommand.Execute(null);
            Assert.True(editor.IsFormMode);
            await Shoot("form");
            File.WriteAllText(Path.Combine(directory, "wpf-connection-form-layout.txt"), FormLayout.Describe(dialog));

            // Every row's boxes start on the same two columns, and their text starts the same distance inside.
            var inputs = FormLayout.Inputs(dialog).Where(static i => i.Width < 400).ToList();
            var columns = inputs.Select(static i => Math.Round(i.Left)).Distinct().Order().ToList();
            Assert.True(columns.Count == 2, FormLayout.Describe(dialog));
            Assert.All(inputs.GroupBy(static i => Math.Round(i.Left)), static column => Assert.True(
                column.Max(static i => i.Width) - column.Min(static i => i.Width) < 1, $"Widths differ in the column at {column.Key}."));
            var insets = inputs.Where(static i => !double.IsNaN(i.TextLeft)).Select(static i => i.TextLeft - i.Left).ToList();
            Assert.True(insets.Max() - insets.Min() < 2.5, FormLayout.Describe(dialog));
            var chips = (System.Windows.FrameworkElement)dialog.FindName("EnvironmentChips");
            var needed = ((System.Windows.FrameworkElement)System.Windows.Media.VisualTreeHelper.GetChild(chips, 0)).DesiredSize.Width;
            chips.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.True(chips.ActualWidth >= chips.DesiredSize.Width - 0.5, $"The environment chips are cut: {chips.ActualWidth:0} of {chips.DesiredSize.Width:0} ({needed:0}).");

            // Through an SSH server.
            editor.UseSsh = true;
            editor.SshHost = "bastion.example";
            editor.SshUser = "jump";
            await Shoot("ssh");
            editor.UseSsh = false;

            // Oracle by TNS alias: the alias list and the two folders, one to a row.
            editor.ChangeTypeCommand.Execute(null);
            editor.ChooseTypeCommand.Execute(editor.Providers.Single(static p => p.Provider is OracleProvider));
            var type = editor.Fields.Single(static f => f.Key == "connectionType");
            type.SelectedOption = type.OptionFor("tns");
            editor.Fields.Single(static f => f.Key == "tnsAlias").Value = "PRODDB";
            await Shoot("oracle-tns");

            ThemeManager.Apply(AppTheme.Dark, save: false);
            dialog.Close();
            return results;
        });

        Assert.All(colours, static pair => Assert.True(pair.Value > 12, $"{pair.Key} rendered only {pair.Value} distinct colours."));
    }
}

