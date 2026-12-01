using System.Drawing;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>
/// A window showing every component of the catalog that has a sample, in the style in force. It is the quickest way to see a new
/// control (and to test one: open the gallery off-screen and capture it), and proves that a control works on its own.
/// </summary>
[KitComponent("Tools", "A window that shows every component with a sample, in the current style (for seeing and testing the kit).")]
public static class KitGallery
{
    public static Form Create()
    {
        Form form = new()
        {
            Text = "UI kit gallery",
            ClientSize = new Size(Kit.Style.Scale(760), Kit.Style.Scale(640)),
            StartPosition = FormStartPosition.CenterScreen,
            BackColor = Kit.Style.Back,
            ForeColor = Kit.Style.Text,
            Font = Kit.Style.Font(9f)
        };

        FlowLayoutPanel list = new()
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(Kit.Style.Scale(14))
        };

        foreach (KitEntry entry in KitCatalog.All)
        {
            Label title = new()
            {
                AutoSize = true,
                Text = $"{entry.Group}  /  {entry.Name}",
                Font = Kit.Style.Font(10f, FontStyle.Bold),
                ForeColor = Kit.Style.Strong,
                Margin = new Padding(0, Kit.Style.Scale(12), 0, 0)
            };

            Label summary = new()
            {
                AutoSize = true,
                MaximumSize = new Size(Kit.Style.Scale(700), 0),
                Text = entry.Summary,
                ForeColor = Kit.Style.Text,
                Margin = new Padding(0, 0, 0, Kit.Style.Scale(6))
            };

            list.Controls.Add(title);
            list.Controls.Add(summary);

            if (entry.Sample == null)
                continue;

            Control sample = entry.Sample();
            sample.Margin = new Padding(0, 0, 0, Kit.Style.Scale(4));
            list.Controls.Add(sample);
        }

        form.Controls.Add(list);

        return form;
    }
}
