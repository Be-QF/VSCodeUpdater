using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VSCodeUpdater
{
    /// <summary>
    /// 界面坐标都按 96 DPI 写死，运行到高 DPI 屏幕上时把控件的位置和尺寸等比放大。
    /// 字号本身会随 DPI 变化，所以这里只缩放坐标，避免字号被放大两次。
    /// </summary>
    internal static class UiScale
    {
        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        public static float Factor(Form form)
        {
            try
            {
                uint dpi = GetDpiForWindow(form.Handle);
                if (dpi >= 48 && dpi <= 960) return dpi / 96f;
            }
            catch
            {
            }
            try
            {
                using (Graphics graphics = form.CreateGraphics()) return graphics.DpiX / 96f;
            }
            catch
            {
            }
            return 1f;
        }

        public static void Apply(Form form)
        {
            float factor = Factor(form);
            if (Math.Abs(factor - 1f) < 0.01f) return;

            ScaleChildren(form, factor);
            form.ClientSize = new Size((int)Math.Round(form.ClientSize.Width * factor),
                (int)Math.Round(form.ClientSize.Height * factor));

            Rectangle area = Screen.FromControl(form).WorkingArea;
            form.Location = new Point(area.Left + Math.Max(0, (area.Width - form.Width) / 2),
                area.Top + Math.Max(0, (area.Height - form.Height) / 2));
        }

        private static void ScaleChildren(Control parent, float factor)
        {
            foreach (Control child in parent.Controls)
            {
                child.Location = new Point((int)Math.Round(child.Location.X * factor),
                    (int)Math.Round(child.Location.Y * factor));
                child.Size = new Size((int)Math.Round(child.Size.Width * factor),
                    (int)Math.Round(child.Size.Height * factor));
                ScaleChildren(child, factor);
            }
        }
    }
}
