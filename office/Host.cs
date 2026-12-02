using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace KhamNam.Office
{
    /// <summary>What the add-in does in one Office app: find the issues, fix one, show where one is.</summary>
    public abstract class Host : IDisposable
    {
        protected readonly dynamic App;
        protected readonly Control Ui; // runs work back on Office's own thread
        public List<Issue> Issues = new List<Issue>();
        public readonly HashSet<string> Ignored = new HashSet<string>();
        public event Action Changed;
        public string Status = "";
        protected volatile bool Checking;

        protected Host(object app, Control ui) { App = app; Ui = ui; }

        public abstract string Mode { get; }
        /// <summary>Check now (gathers the text here, Asks ຄໍານໍາ in the background).</summary>
        public abstract void Check();
        public abstract bool Fix(Issue issue);
        public abstract void Show(Issue issue);
        public virtual void Tick() { }
        public virtual void Dispose() { }

        public void Ignore(Issue issue)
        {
            Ignored.Add(issue.Key);
            Issues.Remove(issue);
            RaiseChanged();
        }

        /// <summary>Fixes every sure mistake (not the style suggestions), last first so earlier places don't move.</summary>
        public virtual void FixAll()
        {
            foreach (var i in Issues.Where(x => !x.Style).OrderByDescending(x => x.DocStart).ThenByDescending(x => x.Start).ToList())
                try { Fix(i); } catch { }
            Check();
        }

        protected void RaiseChanged()
        {
            try { Changed?.Invoke(); } catch { }
        }

        /// <summary>Asks ຄໍານໍາ about <paramref name="text"/> in the background, then hands the issues to <paramref name="done"/> here.</summary>
        protected void CheckInBackground(string text, Action<List<Issue>> done)
        {
            Checking = true;
            Status = "ກຳລັງກວດ…";
            RaiseChanged();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<Issue> found = null;
                try { found = Checker.Check(text, Mode); } catch { }
                try
                {
                    Ui.BeginInvoke(new Action(() =>
                    {
                        Checking = false;
                        if (found == null) { Status = "ຕິດຕໍ່ ຄໍານໍາ ບໍ່ໄດ້ (Can't reach ຄໍານໍາ: is it running?)"; RaiseChanged(); return; }
                        try { done(found); } catch (Exception ex) { Status = ex.Message; }
                        Status = Issues.Count == 0 ? "ບໍ່ພົບບັນຫາ ✓" : "ພົບ " + Issues.Count + " ບ່ອນ";
                        RaiseChanged();
                    }));
                }
                catch { Checking = false; }
            });
        }

        /// <summary>Where <paramref name="original"/> really is, near <paramref name="expected"/> in <paramref name="text"/> (-1 = gone).</summary>
        public static int Near(string text, int expected, string original, string context, int contextOffset)
        {
            if (!string.IsNullOrEmpty(context))
            {
                int best = -1;
                for (int i = text.IndexOf(context, StringComparison.Ordinal); i >= 0; i = text.IndexOf(context, i + 1, StringComparison.Ordinal))
                    if (best < 0 || Math.Abs(i + contextOffset - expected) < Math.Abs(best + contextOffset - expected)) best = i;
                if (best >= 0) return best + contextOffset;
            }
            if (string.IsNullOrEmpty(original)) return -1;
            int b2 = -1;
            for (int i = text.IndexOf(original, StringComparison.Ordinal); i >= 0; i = text.IndexOf(original, i + 1, StringComparison.Ordinal))
                if (b2 < 0 || Math.Abs(i - expected) < Math.Abs(b2 - expected)) b2 = i;
            return b2;
        }
    }
}

