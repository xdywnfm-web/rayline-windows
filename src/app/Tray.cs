using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Rayline
{
    /// The sign beside the clock.
    sealed class Tray : IDisposable
    {
        readonly Model m;
        readonly Action show;
        readonly NotifyIcon icon = new NotifyIcon { Text = Names.App, Visible = false };
        string shape;
        public Tray(Model model, Action show)
        {
            m = model;
            this.show = show;
            icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) show(); };
            icon.ContextMenuStrip = new ContextMenuStrip();
            icon.ContextMenuStrip.Opening += (s, e) => { Fill(); e.Cancel = false; };
            m.Changed += Refresh;
            Refresh();
            icon.Visible = true;
        }
        static bool LightTaskbar
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return key != null && key.GetValue("SystemUsesLightTheme") is int && (int)key.GetValue("SystemUsesLightTheme") == 1;
            }
        }
        void Refresh()
        {
            bool trouble = m.Concern != null || m.Problem != null, full = m.Active, light = LightTaskbar;
            string text = Names.App + " · " + (m.Problem != null ? m.Problem.Title : m.Headline);
            text = text.Length > 63 ? text.Substring(0, 62) + "…" : text;
            if (icon.Text != text) icon.Text = text;
            string now = trouble + "|" + full + "|" + light;
            if (now == shape) return;
            shape = now;
            var old = icon.Icon;
            icon.Icon = Drops.TrayIcon(full, trouble, light);
            if (old != null) old.Dispose();
        }
        void Fill()
        {
            var menu = icon.ContextMenuStrip.Items;
            menu.Clear();
            menu.Add(new ToolStripMenuItem(m.Problem != null ? m.Problem.Title : m.Headline) { Enabled = false });
            menu.Add("Показать Rayline", null, (s, e) => show());
            if (m.Current == null) menu.Add("Добавить профиль…", null, (s, e) => { show(); m.Choose(); });
            else
            {
                bool on = m.Active || m.Phase == Phase.Starting;
                menu.Add(new ToolStripMenuItem(on ? "Отключить" : "Подключить", null, (s, e) =>
                {
                    // With an open message the window comes to the front and shows it.
                    if (on) m.Stop(); else if (m.CanToggle) m.Toggle(); else show();
                }) { Enabled = m.Phase != Phase.Stopping && !m.Importing });
                menu.Add(new ToolStripSeparator());
                foreach (var way in new[] { Tuple.Create(Reach.All, "Весь трафик"), Tuple.Create(Reach.Sites, "Только сайты"), Tuple.Create(Reach.Chosen, "Вручную") })
                {
                    var reach = way.Item1;
                    menu.Add(new ToolStripMenuItem(way.Item2, null, (s, e) => m.Choose(reach)) { Checked = m.Reach == reach, Enabled = m.Free || m.Active });
                }
                menu.Add("Скопировать адрес прокси", null, (s, e) => m.CopyAddress());
            }
            menu.Add(new ToolStripSeparator());
            menu.Add("Выйти", null, (s, e) => m.Quit());
        }
        public void Dispose() { icon.Visible = false; icon.Dispose(); }
    }
}
