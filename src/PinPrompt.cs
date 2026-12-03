using System;
using System.Drawing;
using System.Windows.Forms;

namespace YandexGamesGuard
{
    /// <summary>Small modal PIN dialog used by the parent to dismiss the alarm.</summary>
    internal sealed class PinPrompt : Form
    {
        private readonly TextBox _input;
        private readonly Label _error;
        private readonly string _expected;

        public PinPrompt(string expected)
        {
            _expected = expected ?? string.Empty;

            Text = "Подтверждение родителя";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            TopMost = true;
            ClientSize = new Size(360, 150);
            BackColor = Color.FromArgb(28, 28, 30);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 10f);

            var label = new Label
            {
                Text = "Введите PIN родителя:",
                ForeColor = Color.White,
                AutoSize = true,
                Location = new Point(18, 18)
            };

            _input = new TextBox
            {
                UseSystemPasswordChar = true,
                Location = new Point(18, 46),
                Width = 320,
                Font = new Font("Segoe UI", 14f)
            };

            _error = new Label
            {
                Text = string.Empty,
                ForeColor = Color.OrangeRed,
                AutoSize = true,
                Location = new Point(18, 78)
            };

            var ok = new Button
            {
                Text = "Снять блокировку",
                DialogResult = DialogResult.OK,
                Location = new Point(18, 108),
                Size = new Size(200, 30)
            };

            var cancel = new Button
            {
                Text = "Отмена",
                DialogResult = DialogResult.Cancel,
                Location = new Point(228, 108),
                Size = new Size(110, 30)
            };

            Controls.Add(label);
            Controls.Add(_input);
            Controls.Add(_error);
            Controls.Add(ok);
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;

            ok.Click += delegate(object sender, EventArgs e)
            {
                if (_input.Text == _expected)
                {
                    DialogResult = DialogResult.OK;
                    Close();
                    return;
                }
                _error.Text = "Неверный PIN";
                _input.SelectAll();
                _input.Focus();
                DialogResult = DialogResult.None;
            };

            Shown += delegate { _input.Focus(); };
        }
    }
}
