using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KhamNam.Office
{
    /// <summary>
    /// The ຄໍານໍາ side panel (an Office task pane): what was found, each with the fix, why (in Lao), the book page,
    /// Fix and Ignore. Clicking an item shows it in the document.
    /// </summary>
    [ComVisible(true)]
    [Guid("7A3F5C21-4B8E-4D2A-9C61-2E8B7D4F1A02")]
    [ProgId("KhamNam.Pane")]
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    public class Pane : UserControl
    {
        static readonly Color Ink = Color.FromArgb(31, 29, 25), Brass = Color.FromArgb(184, 155, 94), Paper = Color.FromArgb(247, 244, 238);
        static readonly Font Lao = new Font("Leelawadee UI", 10f), LaoBold = new Font("Leelawadee UI", 11f, FontStyle.Bold), Small = new Font("Segoe UI", 8.5f);

        Host host;
        readonly Label status = new Label();
        readonly Button check = new Button(), fixAll = new Button();
        readonly FlowLayoutPanel list = new FlowLayoutPanel();

        public Pane()
        {
            BackColor = Paper;
            var top = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Paper };
            var title = new Label { Text = "ຄໍານໍາ · ກວດພາສາລາວ", Font = LaoBold, ForeColor = Ink, AutoSize = true, Location = new Point(10, 8) };
            status.Font = Lao; status.ForeColor = Color.FromArgb(90, 90, 90); status.AutoSize = true; status.Location = new Point(10, 34);
            Style(check, "ກວດ", true); check.SetBounds(10, 58, 80, 28);
            Style(fixAll, "ແກ້ທັງໝົດ", false); fixAll.SetBounds(96, 58, 110, 28);
            check.Click += delegate { host?.Check(); };
            fixAll.Click += delegate { host?.FixAll(); };
            top.Controls.AddRange(new Control[] { title, status, check, fixAll });
            list.Dock = DockStyle.Fill;
            list.FlowDirection = FlowDirection.TopDown;
            list.WrapContents = false;
            list.AutoScroll = true;
            list.BackColor = Paper;
            list.Padding = new Padding(6, 0, 6, 6);
            Controls.Add(list);
            Controls.Add(top);
            list.Resize += delegate { foreach (Control c in list.Controls) c.Width = ItemWidth; };
        }

        int ItemWidth { get { return Math.Max(160, list.ClientSize.Width - 16); } }

        static void Style(Button b, string text, bool accent)
        {
            b.Text = text;
            b.Font = Lao;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = accent ? 0 : 1;
            b.FlatAppearance.BorderColor = Color.FromArgb(200, 195, 185);
            b.BackColor = accent ? Brass : Color.White;
            b.ForeColor = Ink;
            b.Cursor = Cursors.Hand;
        }

        public void Bind(Host h)
        {
            if (host == h) { Render(); return; }
            if (host != null) host.Changed -= OnChanged;
            host = h;
            host.Changed += OnChanged;
            Render();
        }

        void OnChanged()
        {
            if (IsDisposed) return;
            if (InvokeRequired) BeginInvoke(new Action(Render)); else Render();
        }

        void Render()
        {
            if (host == null) return;
            status.Text = host.Status.Length > 0 ? host.Status : (host.Issues.Count == 0 ? "ກົດ ກວດ ເພື່ອເລີ່ມ" : "ພົບ " + host.Issues.Count + " ບ່ອນ");
            fixAll.Enabled = host.Issues.Any(i => !i.Style);
            list.SuspendLayout();
            foreach (Control c in list.Controls) c.Dispose();
            list.Controls.Clear();
            foreach (var issue in host.Issues.Take(200)) list.Controls.Add(Item(issue));
            if (host.Issues.Count > 200)
                list.Controls.Add(new Label { Text = "… ແລະ ອີກ " + (host.Issues.Count - 200) + " ບ່ອນ (ແກ້ບ່ອນເທິງກ່ອນ)", Font = Lao, AutoSize = true, Margin = new Padding(4, 8, 4, 8) });
            list.ResumeLayout();
        }

        Control Item(Issue i)
        {
            var card = new Panel { Width = ItemWidth, Height = 112, BackColor = Color.White, Margin = new Padding(0, 0, 0, 6), Cursor = Cursors.Hand };
            card.Paint += (s, e) =>
            {
                using (var p = new Pen(i.Style ? Color.FromArgb(60, 120, 220) : Color.FromArgb(220, 60, 50), 3)) e.Graphics.DrawLine(p, 1, 0, 1, card.Height);
            };
            var title = new Label { Text = i.Title, Font = LaoBold, ForeColor = Ink, AutoSize = false, Location = new Point(10, 6), Height = 26, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
            title.Width = card.Width - 20;
            var why = new Label { Text = i.Lao, Font = Lao, ForeColor = Color.FromArgb(60, 60, 60), AutoSize = false, Location = new Point(10, 32), Height = 22, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
            why.Width = card.Width - 20;
            string meta = (string.IsNullOrEmpty(i.Where) ? "" : i.Where + "  ·  ") + (string.IsNullOrEmpty(i.Page) ? "" : "ປຶ້ມໄວຍາກອນ ໜ້າ " + i.Page + "  ·  ") + i.English;
            var info = new Label { Text = meta, Font = Small, ForeColor = Color.FromArgb(120, 120, 120), AutoSize = false, Location = new Point(10, 54), Height = 18, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
            info.Width = card.Width - 20;
            var fix = new Button(); Style(fix, "ແກ້", true); fix.SetBounds(10, 76, 70, 28);
            var ignore = new Button(); Style(ignore, "ບໍ່ສົນໃຈ", false); ignore.SetBounds(86, 76, 86, 28);
            fix.Click += delegate { try { host?.Fix(i); } catch (Exception ex) { MessageBox.Show(ex.Message, "ຄໍານໍາ"); } };
            ignore.Click += delegate { host?.Ignore(i); };
            EventHandler show = delegate { try { host?.Show(i); } catch { } };
            card.Click += show; title.Click += show; why.Click += show; info.Click += show;
            card.Controls.AddRange(new Control[] { title, why, info, fix, ignore });
            return card;
        }
    }
}
