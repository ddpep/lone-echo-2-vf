using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using Le2Fr.Core;

namespace Le2Fr.App;

sealed class MainForm : Form
{
    // Lone Echo 2 palette: deep navy panel, cyan glow, cold white text, amber warning.
    static readonly Color Back = Color.FromArgb(7, 14, 20);
    static readonly Color Card = Color.FromArgb(13, 26, 36);
    static readonly Color CardEdge = Color.FromArgb(24, 52, 66);
    static readonly Color Ink = Color.FromArgb(220, 236, 245);
    static readonly Color Muted = Color.FromArgb(154, 186, 202);
    static readonly Color Accent = Color.FromArgb(64, 208, 234);
    static readonly Color AccentDim = Color.FromArgb(38, 122, 142);
    static readonly Color Ok = Color.FromArgb(96, 214, 160);
    static readonly Color Warn = Color.FromArgb(236, 186, 92);
    static readonly Color Bad = Color.FromArgb(232, 104, 100);

    readonly TextBox gamePath = new TextBox();
    readonly Label gameState = new Label();
    readonly Label packageLabel = new Label();
    readonly Label versionLabel = new Label();
    readonly TextBox log = new TextBox();
    readonly FlatButton install = new FlatButton();
    readonly FlatButton restore = new FlatButton();
    readonly FlatButton browse = new FlatButton();
    readonly ProgressBar bar = new ProgressBar();

    string gameDir;
    string packageDir;
    Package package;
    bool busy;

    public MainForm()
    {
        Text = "Lone Echo II — Doublage français";
        ClientSize = new Size(760, 470);
        MinimumSize = new Size(700, 444);
        StartPosition = FormStartPosition.Manual;
        Location = new Point(24, 24);
        BackColor = Back;
        ForeColor = Ink;
        Font = new Font("Segoe UI", 9.75F);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        DoubleBuffered = true;

        BuildUi();
        Shown += (s, e) => LoadState();
    }

    // Dark title bar and dark scrollbars: the native chrome must match the panel.
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int on = 1;
            DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int));   // DWMWA_USE_IMMERSIVE_DARK_MODE
            DwmSetWindowAttribute(Handle, 19, ref on, sizeof(int));   // older Win10 builds
        }
        catch (Exception) { }
    }

    void BuildUi()
    {
        // header
        var brand = new Label
        {
            Text = "LONE ECHO II", ForeColor = Ink, BackColor = Back,
            Font = new Font("Segoe UI Semibold", 22F, FontStyle.Bold), AutoSize = true, Location = new Point(24, 10),
        };
        var sub = new Label
        {
            Text = "Doublage français", ForeColor = Accent,
            BackColor = Back, Font = new Font("Segoe UI Semibold", 8.5F, FontStyle.Bold),
            AutoSize = true, Location = new Point(27, 60),
        };
        Controls.Add(brand);
        Controls.Add(sub);
        var rule = new Panel { BackColor = AccentDim, Location = new Point(24, 86), Size = new Size(712, 1) };
        Controls.Add(rule);

        // card 1: game
        var c1 = NewCard(24, 98, 712, 108);
        AddLabel(c1, "JEU", 18, 12, Muted, 8.5F, true);
        gamePath.Location = new Point(18, 38);
        gamePath.Size = new Size(538, 28);
        gamePath.BackColor = Color.FromArgb(8, 18, 26);
        gamePath.ForeColor = Ink;
        gamePath.BorderStyle = BorderStyle.FixedSingle;
        gamePath.Font = new Font("Consolas", 9.5F);
        gamePath.ReadOnly = true;
        c1.Controls.Add(gamePath);

        browse.Text = "Parcourir…";
        browse.Location = new Point(566, 36);
        browse.Size = new Size(130, 32);
        browse.BackColor = Card;
        browse.Click += (s, e) => BrowseGame();
        c1.Controls.Add(browse);

        gameState.Location = new Point(18, 74);
        gameState.AutoSize = true;
        gameState.ForeColor = Muted;
        c1.Controls.Add(gameState);

        // card 2: package
        var c2 = NewCard(24, 214, 712, 84);
        AddLabel(c2, "PAQUET", 18, 12, Muted, 8.5F, true);
        packageLabel.Location = new Point(18, 36);
        packageLabel.AutoSize = true;
        packageLabel.ForeColor = Ink;
        c2.Controls.Add(packageLabel);
        versionLabel.Location = new Point(18, 58);
        versionLabel.AutoSize = true;
        versionLabel.ForeColor = Ok;
        c2.Controls.Add(versionLabel);

        // actions
        install.Text = "INSTALLER";
        install.Location = new Point(24, 308);
        install.Size = new Size(196, 42);
        install.Click += async (s, e) => await DoInstall();
        Controls.Add(install);

        restore.Text = "RESTAURER L'ORIGINAL";
        restore.Location = new Point(228, 308);
        restore.Size = new Size(220, 42);
        restore.BackColorIdle = Color.FromArgb(20, 32, 42);
        restore.BorderColor = Color.FromArgb(70, 96, 110);
        restore.Click += async (s, e) => await DoRestore();
        Controls.Add(restore);

        bar.Location = new Point(456, 324);
        bar.Size = new Size(280, 10);
        bar.Style = ProgressBarStyle.Blocks;
        bar.Visible = false;
        Controls.Add(bar);

        // log
        var lg = new Panel { Location = new Point(24, 362), Size = new Size(712, 94), BackColor = Card };
        lg.Paint += (s, e) =>
        {
            using (var pen = new Pen(CardEdge)) e.Graphics.DrawRectangle(pen, 0, 0, lg.Width - 1, lg.Height - 1);
        };
        log.Multiline = true;
        log.ReadOnly = true;
        log.ScrollBars = ScrollBars.Vertical;
        log.BorderStyle = BorderStyle.None;
        log.BackColor = Card;
        log.ForeColor = Color.FromArgb(168, 198, 212);
        log.Font = new Font("Consolas", 9F);
        log.Location = new Point(10, 26);
        log.Size = new Size(692, 58);
        log.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        log.HandleCreated += (s, e) => { try { SetWindowTheme(log.Handle, "DarkMode_Explorer", null); } catch (Exception) { } };
        AddLabel(lg, "JOURNAL", 18, 6, Muted, 8.5F, true);
        lg.Controls.Add(log);
        Controls.Add(lg);
    }

    Panel NewCard(int x, int y, int w, int h)
    {
        var p = new Panel { Location = new Point(x, y), Size = new Size(w, h), BackColor = Card };
        p.Paint += (s, e) =>
        {
            using (var pen = new Pen(CardEdge)) e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
            using (var pen = new Pen(Accent, 2F)) e.Graphics.DrawLine(pen, 0, 0, 0, p.Height);
        };
        Controls.Add(p);
        return p;
    }

    static void AddLabel(Control parent, string text, int x, int y, Color color, float size, bool bold = false)
    {
        parent.Controls.Add(new Label
        {
            Text = text, Location = new Point(x, y), AutoSize = true, ForeColor = color,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI Semibold", size, bold ? FontStyle.Bold : FontStyle.Regular),
        });
    }

    void AppendLog(string line)
    {
        if (InvokeRequired) { BeginInvoke(new Action<string>(AppendLog), line); return; }
        log.AppendText(line + Environment.NewLine);
    }

    void LoadState()
    {
        gameDir = GameLocator.Find(null);
        packageDir = NewestPackage(AppContext.BaseDirectory);
        RefreshUi();
        AppendLog("Prêt.");
    }

    string NewestPackage(string baseDir)
    {
        try
        {
            var dirs = Directory.GetDirectories(baseDir, "LE2-VF-pkg-*")
                .Select(d => new { Dir = d, N = int.TryParse(Path.GetFileName(d).Substring("LE2-VF-pkg-".Length), out var n) ? n : -1 })
                .OrderBy(x => x.N).ToList();
            return dirs.Count > 0 ? dirs[dirs.Count - 1].Dir : null;
        }
        catch (Exception) { return null; }
    }

    void RefreshUi()
    {
        if (gameDir != null) gamePath.Text = gameDir;
        else gamePath.Text = "(jeu introuvable)";

        package = null;
        string pkgErr = null;
        if (packageDir == null)
        {
            packageLabel.Text = "Aucun dossier LE2-VF-pkg-* à côté de l'installeur.";
            packageLabel.ForeColor = Bad;
        }
        else
        {
            try
            {
                package = Package.Load(packageDir);
                packageLabel.Text = Path.GetFileName(packageDir);
                packageLabel.ForeColor = Ink;
                pkgErr = null;
            }
            catch (Exception e)
            {
                packageLabel.Text = Path.GetFileName(packageDir) + "  ·  paquet invalide : " + e.Message;
                packageLabel.ForeColor = Bad;
                pkgErr = e.Message;
            }
        }

        if (gameDir == null)
        {
            gameState.Text = "Jeu Lone Echo II introuvable (manifestes Meta, registre, dossiers usuels). Utilise « Parcourir… ».";
            gameState.ForeColor = Bad;
        }
        else if (package != null)
        {
            var kind = package.Stages.Count > 0 ? new Installer(gameDir).Classify(package.Stages[0], package) : FileState.Missing;
            var ver = new Installer(gameDir).InstalledVersion;
            string label;
            Color color;
            switch (kind)
            {
                case FileState.Pristine:
                    label = "Jeu dans son état d'origine — prêt à installer"; color = Ok; break;
                case FileState.Vf:
                    if (ver == package.Version) { label = "À jour — version " + package.Version + " installée"; color = Ok; }
                    else { label = "Doublage installé (version " + (ver ?? "?") + ") — mise à jour disponible"; color = Accent; }
                    break;
                default:
                    label = "État inconnu — installation refusée par sécurité"; color = Warn; break;
            }
            gameState.Text = label;
            gameState.ForeColor = color;
            versionLabel.Text = ver != null ? "Version installée : " + ver : "Aucune version installée";
            versionLabel.ForeColor = ver != null ? Ok : Muted;
        }
        else
        {
            gameState.Text = "";
            gameState.ForeColor = Muted;
            versionLabel.Text = "";
        }

        // the main button says what it will actually do
        bool upToDate = false;
        if (gameDir != null && package != null)
        {
            var kind = new Installer(gameDir).Classify(package.Stages[0], package);
            var ver = new Installer(gameDir).InstalledVersion;
            upToDate = kind == FileState.Vf && ver == package.Version;
            install.Text = kind == FileState.Pristine ? "INSTALLER"
                         : upToDate ? "DÉJÀ INSTALLÉ"
                         : kind == FileState.Vf ? "METTRE À JOUR"
                         : "INSTALLER";
        }
        else install.Text = "INSTALLER";

        bool ready = !busy && gameDir != null && package != null && !upToDate;
        install.Enabled = ready;
        restore.Enabled = !busy && gameDir != null && new Installer(gameDir).InstalledVersion != null;
    }

    void BrowseGame()
    {
        using (var dlg = new FolderBrowserDialog { Description = "Dossier de Lone Echo II (celui qui contient _data et bin)" })
        {
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                if (GameLocator.IsGameDir(dlg.SelectedPath))
                {
                    gameDir = dlg.SelectedPath;
                    AppendLog("Jeu indiqué : " + gameDir);
                }
                else
                {
                    AppendLog("Ce dossier ne ressemble pas à Lone Echo II (_data\\5932408047\\rad16\\win10 ou bin\\win10\\loneecho2.exe absent).");
                }
                RefreshUi();
            }
        }
    }

    async Task DoInstall()
    {
        if (package == null || gameDir == null) return;
        busy = true; SetBusy(true);
        bool ok = false;
        await Task.Run(() =>
        {
            try
            {
                var inst = new Installer(gameDir, AppendLog);
                ok = inst.Install(package);
            }
            catch (Exception e)
            {
                AppendLog("Erreur : " + e.Message);
            }
        });
        busy = false; SetBusy(false);
        if (!ok) AppendLog("Installation non effectuée.");
        RefreshUi();
    }

    async Task DoRestore()
    {
        if (gameDir == null) return;
        busy = true; SetBusy(true);
        bool ok = false;
        await Task.Run(() =>
        {
            var inst = new Installer(gameDir, AppendLog);
            ok = inst.Uninstall();
        });
        busy = false; SetBusy(false);
        AppendLog(ok ? "Jeu restauré dans son état d'origine." : "Restauration non effectuée.");
        RefreshUi();
    }

    void SetBusy(bool on)
    {
        install.Enabled = !on && gameDir != null && package != null && install.Text != "DÉJÀ INSTALLÉ";
        restore.Enabled = !on && gameDir != null && new Installer(gameDir).InstalledVersion != null;
        browse.Enabled = !on;
        bar.Visible = on;
        Cursor = on ? Cursors.WaitCursor : Cursors.Default;
    }
}
