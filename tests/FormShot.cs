// 설정 창을 띄워 그림으로 저장(리눅스 mono + 가상 화면에서 배치만 확인)
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using DesktopGCal;

static class FormShot
{
    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        if (args.Length > 1 && args[1] == "add")
        {
            AddEventDialog ad = new AddEventDialog(null);
            ad.Show();
            Application.Run(ad);
            return;
        }
        if (args.Length > 1 && args[1] == "refreshwin")
        {
            RefreshDialog rd2 = new RefreshDialog(null, 5);
            rd2.Show();
            Application.Run(rd2);
            return;
        }
        if (args.Length > 1 && args[1] == "refresh")
        {
            RefreshDialog rd = new RefreshDialog(null, 5);
            rd.Show();
            Timer rt = new Timer();
            rt.Interval = 3000;
            rt.Tick += delegate(object o, EventArgs e)
            {
                using (Bitmap bmp = new Bitmap(rd.Width, rd.Height))
                {
                    rd.DrawToBitmap(bmp, new Rectangle(0, 0, rd.Width, rd.Height));
                    bmp.Save(args[0] + "_refresh.png", ImageFormat.Png);
                }
                Application.Exit();
            };
            rt.Start();
            Application.Run();
            return;
        }
        Settings s = new Settings();
        if (args.Length > 1 && args[1] == "ical")
        {
            s.Mode = "ical";
            FeedConfig f = new FeedConfig(); f.Name = "내 일정"; f.Color = "#D50000"; f.UrlProtected = "x";
            s.Feeds.Add(f);
        }
        if (args.Length > 2 && args[2] == "many")
        {
            for (int i = 2; i <= 9; i++)
            {
                FeedConfig g = new FeedConfig(); g.Name = "캘린더 " + i; g.Color = "#3F51B5"; g.UrlProtected = "x" + i;
                s.Feeds.Add(g);
            }
        }
        SettingsForm form = new SettingsForm(s, null, "마지막으로 읽은 시각 12월 21일 09:30 · 일정 34개");
        form.Show();
        if (args.Length > 3) form.Size = new Size(int.Parse(args[3]), int.Parse(args[4]));
        Timer t = new Timer();
        int step = 0;
        t.Interval = 6000;
        t.Tick += delegate(object o, EventArgs e)
        {
            step++;
            using (Bitmap bmp = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
                bmp.Save(args[0] + "_" + step + ".png", ImageFormat.Png);
            }
            if (step == 1)
            {
                foreach (Control c in form.Controls)
                {
                    TabControl tc = c as TabControl;
                    if (tc != null) tc.SelectedIndex = 1;
                }
            }
            else { t.Stop(); Application.Exit(); }
        };
        t.Start();
        Application.Run(form);
    }
}
