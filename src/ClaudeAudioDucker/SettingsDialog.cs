namespace ClaudeAudioDucker;

internal sealed class SettingsDialog : Form
{
    private readonly Options original;
    private readonly CheckBox speech;
    private readonly NumericUpDown reduction;
    private readonly NumericUpDown maximumVolume;
    private readonly NumericUpDown fade;

    public SettingsDialog(Options options)
    {
        original = options;
        Text = "Claude Audio Ducker";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Font;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        AutoSize = true;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;

        speech = new CheckBox { Text = "BETA: Lower volume while Claude &speaks (read aloud)", AutoSize = true,
            Checked = options.DuckForSpeech };
        reduction = new NumericUpDown { Maximum = 100, Increment = 5, Value = options.Reduction, Width = 90,
            AccessibleName = "Volume reduction in percent" };
        maximumVolume = new NumericUpDown { Maximum = 100, Increment = 5, Value = options.MaximumVolume,
            Width = 90, AccessibleName = "Maximum volume for other apps in percent" };
        fade = new NumericUpDown { Minimum = 100, Maximum = 2000, Increment = 50, Value = options.FadeMilliseconds,
            Width = 90, AccessibleName = "Transition duration in milliseconds" };
        var content = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            Padding = new Padding(16)
        };
        content.Controls.Add(speech, 0, 0);
        content.SetColumnSpan(speech, 2);
        content.Controls.Add(new Label { Text = "&Reduction (%)", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        content.Controls.Add(reduction, 1, 1);
        content.Controls.Add(new Label { Text = "&Maximum volume (%)", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 2);
        content.Controls.Add(maximumVolume, 1, 2);
        var maximumHint = new Label { Text = "100% leaves the volume limit unrestricted.", AutoSize = true };
        content.Controls.Add(maximumHint, 0, 3);
        content.SetColumnSpan(maximumHint, 2);
        content.Controls.Add(new Label { Text = "&Transition (ms)", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 4);
        content.Controls.Add(fade, 1, 4);

        var ok = new Button { Text = "Save", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, WrapContents = false };
        buttons.Controls.AddRange([ok, cancel]);
        content.Controls.Add(buttons, 0, 5);
        content.SetColumnSpan(buttons, 2);
        Controls.Add(content);

        AcceptButton = ok;
        CancelButton = cancel;
    }

    public Options Selection => original with
    {
        DuckForSpeech = speech.Checked,
        Reduction = (int)reduction.Value,
        MaximumVolume = (int)maximumVolume.Value,
        FadeMilliseconds = (int)fade.Value
    };
}
