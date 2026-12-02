using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace QuotaDesk
{
    internal sealed class ReaderTheme
    {
        public readonly Color Canvas, Surface, Ink, Muted, Accent, Tint, Line, Warning;
        public ReaderTheme(bool dark)
        {
            Canvas = C(dark ? "#2E3440" : "#F6F7FA"); Surface = C(dark ? "#333A48" : "#FFFFFF");
            Ink = C(dark ? "#ECEFF4" : "#202329"); Muted = C(dark ? "#C0CAD9" : "#5F636C");
            Accent = C(dark ? "#98CED7" : "#514AB8"); Tint = C(dark ? "#435263" : "#ECECFF");
            Line = C(dark ? "#495468" : "#DBDDE5"); Warning = C(dark ? "#F2A7B0" : "#A03753");
        }
        private static Color C(string value) { return ColorTranslator.FromHtml(value); }
        public Button Command(string text, string name, bool primary = false)
        {
            var button = new Button { Text = text, AccessibleName = name, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlatStyle = FlatStyle.Flat, ForeColor = primary ? Accent : Ink, BackColor = primary ? Tint : Surface,
                Padding = new Padding(8, 3, 8, 3), Margin = new Padding(3, 0, 3, 0),
                Cursor = Cursors.Hand, UseVisualStyleBackColor = false };
            button.FlatAppearance.BorderColor = Line;
            button.FlatAppearance.MouseOverBackColor = Tint;
            return button;
        }
    }

    internal sealed class ReaderSources : Form
    {
        public ReaderSources(ReaderTheme theme, IList<string> sources, Func<List<string>, string> save)
        {
            Text = "订阅源"; AccessibleName = Text;
            Font = SystemFonts.MessageBoxFont; ForeColor = theme.Ink; BackColor = theme.Canvas;
            AutoScaleMode = AutoScaleMode.Font; AutoScaleDimensions = new SizeF(6, 13);
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            MinimizeBox = false; MaximizeBox = false;
            MinimumSize = new Size(355, 290); ClientSize = new Size(490, 313);
            var frame = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 4 };
            frame.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            frame.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            frame.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var hint = new Label { AutoSize = true, Text = "每行一个 RSS 或 Atom 网址，最多 " + FeedCollection.MaxSources + " 个。", Margin = new Padding(0, 0, 0, 8) };
            frame.Controls.Add(hint, 0, 0);
            var input = new TextBox { AccessibleName = "订阅源地址", Multiline = true, Dock = DockStyle.Fill, AcceptsReturn = true,
                WordWrap = false, ScrollBars = ScrollBars.Both, BackColor = theme.Surface, ForeColor = theme.Ink,
                BorderStyle = BorderStyle.FixedSingle, Lines = sources.ToArray(), Margin = new Padding(0) };
            frame.Controls.Add(input, 0, 1);
            var message = new Label { AutoSize = true, ForeColor = theme.Warning, Margin = new Padding(0, 5, 0, 4) };
            frame.Controls.Add(message, 0, 2);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false,
                FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 3, 0, 0) };
            var ok = theme.Command("保存", "保存订阅源", true);
            var cancel = theme.Command("取消", "取消编辑订阅源"); cancel.DialogResult = DialogResult.Cancel;
            ok.Click += delegate {
                var valid = new List<string>();
                foreach (string line in input.Lines)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    string url;
                    if (!FeedCollection.ValidUrl(line, out url)) { message.Text = "请输入有效的 HTTP 或 HTTPS 网址。"; input.Focus(); return; }
                    if (!valid.Contains(url)) valid.Add(url);
                }
                if (valid.Count > FeedCollection.MaxSources) { message.Text = "订阅源数量超过上限。"; return; }
                string failure = save(valid);
                if (failure != null) { message.Text = failure; return; }
                DialogResult = DialogResult.OK;
            };
            buttons.Controls.Add(ok); buttons.Controls.Add(cancel); frame.Controls.Add(buttons, 0, 3);
            Controls.Add(frame); CancelButton = cancel; AcceptButton = ok;
            Shown += delegate { input.Focus(); input.SelectionLength = 0; };
        }
    }
}
