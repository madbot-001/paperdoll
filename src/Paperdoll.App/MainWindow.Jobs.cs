using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace Paperdoll.App;

/// <summary>The cells of the Jobs table: the name, a priority button for each priority, and a link to preview the job.</summary>
public partial class MainWindow
{
    // The buttons in a row, in the order the filter bar lists them; "–" is Never.
    private static readonly (string Priority, string Label, string Class)[] PriorityButtons =
        [("High", "H", "high"), ("Medium", "M", "medium"), ("Low", "L", "low"), ("Never", "–", "never")];

    private void SetUpJobColumns()
    {
        var columns = JobGrid.Columns.OfType<DataGridTemplateColumn>().ToList();
        columns[0].CellTemplate = new FuncDataTemplate<JobRow>((row, _) => JobNameCell(row));
        columns[1].CellTemplate = new FuncDataTemplate<JobRow>((row, _) => PriorityCell(row));
        columns[2].CellTemplate = new FuncDataTemplate<JobRow>((row, _) => PreviewCell(row));
    }

    // A job the character can be given is in bold; one set to Never is left plain.
    private static Control JobNameCell(JobRow? row) => new TextBlock
    {
        Text = row?.Name,
        FontWeight = row?.Priority is null or "Never" ? FontWeight.Normal : FontWeight.SemiBold,
        Margin = new Thickness(4, 0),
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private Control PriorityCell(JobRow? row)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0) };
        if (row == null)
            return panel;
        foreach (var (priority, label, name) in PriorityButtons)
        {
            // Not in the tab order: the arrow keys move through the rows and the buttons above the table set the priority.
            var button = new Button { Classes = { "prio" }, Content = label, Focusable = false };
            if (row.Priority == priority)
                button.Classes.Add(name);
            // A quick second click is not a double-click on the row, which previews the job.
            button.DoubleTapped += (_, e) => e.Handled = true;
            ToolTip.SetTip(button, priority == "Never" ? "Never: do not give this job" : $"{priority} priority");
            Avalonia.Automation.AutomationProperties.SetName(button, $"{row.Name}: {priority}");
            button.Click += (_, e) =>
            {
                e.Handled = true;
                JobGrid.SelectedItem = row;
                if (row.Priority != priority)
                {
                    Apply(s => s.SetJobPriority(row.Id, priority));
                    SetStatus($"{row.Name}: {priority}.");
                }
            };
            panel.Children.Add(button);
        }
        return panel;
    }

    private Control PreviewCell(JobRow? row)
    {
        var link = new Button { Classes = { "link" }, Content = "Preview", Focusable = false, Margin = new Thickness(4, 0), VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(link, "Show this job's clothes in the preview (double-click the row does the same)");
        link.Click += (_, e) =>
        {
            e.Handled = true;
            JobGrid.SelectedItem = row;
            PreviewSelectedJob();
        };
        return link;
    }
}
