using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VSCodeUpdater
{
    /// <summary>下载设置：选择内置下载还是交给本机的 Gopeed。</summary>
    internal sealed class GopeedForm : Form
    {
        private static readonly Color Accent = Color.FromArgb(0, 120, 212);
        private static readonly Color Muted = Color.FromArgb(110, 116, 124);

        private readonly Settings _settings;
        private readonly CheckBox _chkUseGopeed;
        private readonly TextBox _txtUrl;
        private readonly TextBox _txtToken;
        private readonly CheckBox _chkFallback;
        private readonly Label _lblTest;
        private readonly Button _btnTest;
        private readonly Button _btnOk;
        private readonly Button _btnCancel;
        private CancellationTokenSource _testCancel;

        public GopeedForm(Settings settings)
        {
            _settings = settings ?? new Settings();

            Text = "下载设置";
            ClientSize = new Size(520, 316);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.FromArgb(250, 251, 253);
            Font = new Font("Microsoft YaHei UI", 9F, GraphicsUnit.Point);
            AutoScaleMode = AutoScaleMode.None;
            Icon = AppIcon.Load();

            MakeLabel("下载方式", 20, 16, 480, 28, new Font("Microsoft YaHei UI", 12F, FontStyle.Bold),
                Color.FromArgb(30, 30, 30));

            _chkUseGopeed = MakeCheck("把下载交给 Gopeed（本机已运行的下载器）", 20, 52, 480, 24, _settings.GopeedEnabled);

            MakeLabel("Gopeed 地址", 20, 88, 480, 18, new Font("Microsoft YaHei UI", 8.25F), Muted);
            _txtUrl = new TextBox
            {
                Location = new Point(20, 108),
                Size = new Size(340, 26),
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Microsoft YaHei UI", 9F),
                Text = string.IsNullOrWhiteSpace(_settings.GopeedUrl) ? "http://127.0.0.1:9999" : _settings.GopeedUrl
            };
            Controls.Add(_txtUrl);

            _btnTest = MakeButton("测试连接", 372, 106, 128, 28, false, OnTest);
            Controls.Add(_btnTest);

            MakeLabel("API 令牌（Gopeed 里没设置就留空）", 20, 144, 480, 18, new Font("Microsoft YaHei UI", 8.25F), Muted);
            _txtToken = new TextBox
            {
                Location = new Point(20, 164),
                Size = new Size(480, 26),
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Microsoft YaHei UI", 9F),
                UseSystemPasswordChar = true,
                Text = _settings.GopeedToken ?? ""
            };
            Controls.Add(_txtToken);

            _chkFallback = MakeCheck("Gopeed 连不上或下载失败时，自动改用内置下载", 20, 200, 480, 24,
                _settings.GopeedFallback);

            _lblTest = MakeLabel("", 20, 230, 480, 40, new Font("Microsoft YaHei UI", 8.25F), Muted);

            _btnOk = MakeButton("确定", 20, 268, 120, 34, true, OnOk);
            _btnCancel = MakeButton("取消", 152, 268, 100, 34, false, delegate { DialogResult = DialogResult.Cancel; Close(); });

            _chkUseGopeed.CheckedChanged += delegate { UpdateEnabled(); };
            UpdateEnabled();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            UiScale.Apply(this);
        }

        private void UpdateEnabled()
        {
            bool on = _chkUseGopeed.Checked;
            _txtUrl.Enabled = on;
            _txtToken.Enabled = on;
            _chkFallback.Enabled = on;
            _btnTest.Enabled = on;
            _lblTest.Text = on
                ? "需要 Gopeed 里 设置 → 高级 → 通讯协议 选 TCP，并记住端口（默认 9999）。"
                : "当前使用程序内置的下载器（直接连官方服务器）。";
            _lblTest.ForeColor = Muted;
        }

        private async void OnTest(object sender, EventArgs e)
        {
            if (_testCancel != null)
            {
                _testCancel.Cancel();
                return;
            }

            string url = _txtUrl.Text.Trim();
            string token = _txtToken.Text;
            _btnTest.Text = "取消测试";
            _lblTest.ForeColor = Muted;
            _lblTest.Text = "正在连接 " + GopeedClient.NormalizeBaseUrl(url) + " …";
            _testCancel = new CancellationTokenSource();

            try
            {
                string version;
                using (var client = new GopeedClient(url, token, TimeSpan.FromSeconds(10)))
                {
                    version = await Task.Run(() => client.GetVersionAsync(_testCancel.Token));
                }
                _lblTest.ForeColor = Color.FromArgb(0, 120, 60);
                _lblTest.Text = "连接成功：Gopeed " + version + "。之后的下载会交给它处理。";
            }
            catch (OperationCanceledException)
            {
                _lblTest.Text = "已取消测试。";
            }
            catch (Exception ex)
            {
                _lblTest.ForeColor = Color.FromArgb(190, 40, 40);
                _lblTest.Text = ex.Message;
            }
            finally
            {
                if (_testCancel != null)
                {
                    _testCancel.Dispose();
                    _testCancel = null;
                }
                _btnTest.Text = "测试连接";
            }
        }

        private void OnOk(object sender, EventArgs e)
        {
            _settings.GopeedEnabled = _chkUseGopeed.Checked;
            _settings.GopeedUrl = GopeedClient.NormalizeBaseUrl(_txtUrl.Text);
            _settings.GopeedToken = _txtToken.Text.Trim();
            _settings.GopeedFallback = _chkFallback.Checked;
            _settings.Save();
            DialogResult = DialogResult.OK;
            Close();
        }

        private Label MakeLabel(string text, int x, int y, int width, int height, Font font, Color color)
        {
            var label = new Label
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(width, height),
                ForeColor = color,
                Font = font,
                BackColor = Color.Transparent,
                AutoSize = false,
                TextAlign = ContentAlignment.TopLeft
            };
            Controls.Add(label);
            return label;
        }

        private CheckBox MakeCheck(string text, int x, int y, int width, int height, bool isChecked)
        {
            var check = new CheckBox
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(width, height),
                AutoSize = false,
                Checked = isChecked,
                BackColor = Color.Transparent,
                ForeColor = Color.FromArgb(40, 40, 40),
                Font = new Font("Microsoft YaHei UI", 9F),
                TextAlign = ContentAlignment.MiddleLeft
            };
            Controls.Add(check);
            return check;
        }

        private Button MakeButton(string text, int x, int y, int width, int height, bool primary, EventHandler onClick)
        {
            var button = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(width, height),
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                Cursor = Cursors.Hand,
                Font = new Font("Microsoft YaHei UI", 9F),
                BackColor = primary ? Accent : Color.White,
                ForeColor = primary ? Color.White : Color.FromArgb(40, 40, 40)
            };
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(210, 215, 221);
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0, 103, 184) : Color.FromArgb(238, 242, 246);
            button.Click += onClick;
            Controls.Add(button);
            return button;
        }
    }
}
