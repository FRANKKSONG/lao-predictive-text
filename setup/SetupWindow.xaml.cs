using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using PredictiveText.Ui;
using static PredictiveText.Setup.Installer;

namespace PredictiveText.Setup
{
    public partial class SetupWindow : Window
    {
        enum Step { Ready, Working, Done }

        readonly bool uninstall;
        Step step = Step.Ready;
        bool ready;

        public SetupWindow(bool uninstall)
        {
            this.uninstall = uninstall;
            InitializeComponent();
            SourceInitialized += delegate { Fluent.EnableMica(this); };
            try
            {
                var frames = BitmapDecoder.Create(new Uri("pack://application:,,,/app.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
                Logo.Source = frames.OrderByDescending(f => f.PixelWidth).First();
                Icon = frames.First(f => f.PixelWidth >= 32);
            }
            catch { }

            // Lao by default; English when started from the project folder (development on this PC).
            Installer.Language = Installer.ForcedLanguage ?? (Installer.RunFromProject() ? "en" : "lo");
            (Installer.Language == "lo" ? LangLao : LangEnglish).IsChecked = true;

            if (uninstall)
            {
                InstallPage.Visibility = Visibility.Collapsed;
                UninstallPage.Visibility = Visibility.Visible;
            }
            else
            {
                StartupToggle.IsChecked = Installer.StartsWithWindows;
                FooterText.Text = Installer.Dir;
                FooterText.ToolTip = Installer.Dir;
                // Off unless you turned it on before (then it stays on).
                StartMenuToggle.IsChecked = Installer.CertificateTrusted();
            }
            ready = true;
            ApplyText();
        }

        void Language_Checked(object sender, RoutedEventArgs e)
        {
            if (!ready || step != Step.Ready) return;
            Installer.Language = LangLao.IsChecked == true ? "lo" : "en";
            ApplyText();
        }

        /// <summary>The words on the first page, in the chosen language.</summary>
        void ApplyText()
        {
            SecondaryButton.Content = L("Cancel", "ຍົກເລີກ");
            Resources["SwitchOnText"] = L("On", "ເປີດ");
            Resources["SwitchOffText"] = L("Off", "ປິດ");
            if (uninstall)
            {
                Title = CaptionText.Text = Heading.Text = L("Uninstall ຄໍານໍາ", "ຖອນການຕິດຕັ້ງ ຄໍານໍາ");
                SubHeading.Text = L("Version ", "ເວີຊັນ ") + Installer.Version;
                PrimaryButton.Content = L("Uninstall", "ຖອນການຕິດຕັ້ງ");
                UninstallIntro.Text = L("This stops ຄໍານໍາ and removes it from this PC.", "ອັນນີ້ຈະປິດ ຄໍານໍາ ແລະ ລຶບມັນອອກຈາກ PC ນີ້.");
                DeleteTitle.Text = L("Also delete my learned words and settings", "ລຶບຄຳທີ່ຮຽນຮູ້ແລ້ວ ແລະ ການຕັ້ງຄ່າຂອງຂ້ອຍນຳ");
                DeleteDesc.Text = L("Leave this off to keep them for a later reinstall", "ປິດໄວ້ ເພື່ອເກັບໄວ້ໃຊ້ ເມື່ອຕິດຕັ້ງໃໝ່");
                return;
            }
            Title = CaptionText.Text = L("ຄໍານໍາ - Lao Predictive Text Setup", "ຕິດຕັ້ງ ຄໍານໍາ - Lao Predictive Text");
            Heading.Text = "ຄໍານໍາ - Lao Predictive Text";
            SubHeading.Text = L("Beta ", "ເບຕ້າ ") + Installer.Version + (Installer.IsInstalled ? L(" · already installed", " · ຕິດຕັ້ງແລ້ວ") : "");
            PrimaryButton.Content = Installer.IsInstalled ? L("Update", "ອັບເດດ") : L("Install", "ຕິດຕັ້ງ");
            IntroText.Text = L("Type Lao in karaoke and get real Lao, turn Thai letters into Lao, and get word suggestions and spelling fixes in every app. It learns from how you write and keeps everything on this PC.",
                               "ພິມ karaoke ໄດ້ພາສາລາວ, ປ່ຽນຕົວໜັງສືໄທເປັນລາວ, ແນະນຳຄຳ ແລະ ແກ້ຄຳຜິດໃຫ້ ໃນທຸກແອັບ. ມັນຮຽນຮູ້ຈາກວິທີທີ່ທ່ານຂຽນ ແລະ ເກັບທຸກຢ່າງໄວ້ໃນ PC ນີ້.");
            StartupTitle.Text = L("Start with Windows", "ເປີດພ້ອມ Windows");
            StartupDesc.Text = L("Runs hidden in the background", "ເຮັດວຽກແບບເຊື່ອງໄວ້ຢູ່ເບື້ອງຫຼັງ");
            OpenTitle.Text = L("Open settings when done", "ເປີດການຕັ້ງຄ່າ ເມື່ອຕິດຕັ້ງແລ້ວ");
            StartTitle.Text = L("Start menu support (optional)", "ສະແດງໃນ Start (ບໍ່ບັງຄັບ)");
            StartDesc.Text = L("Suggestions also above Start, Search and admin apps. Trusts this app's certificate on this PC.",
                               "ແນະນຳຄຳ ໃນ Start, Search ແລະ ແອັບຂອງຜູ້ດູແລລະບົບນຳ. ຈະເຊື່ອໃບຮັບຮອງຂອງແອັບນີ້ ໃນ PC ນີ້.");
        }

        async void Primary_Click(object sender, RoutedEventArgs e)
        {
            if (step == Step.Done)
            {
                if (!uninstall) Installer.Launch(true);
                Close();
                return;
            }

            step = Step.Working;
            PrimaryButton.IsEnabled = SecondaryButton.IsEnabled = LangLao.IsEnabled = LangEnglish.IsEnabled = false;
            PrimaryButton.Content = uninstall ? L("Removing…", "ກຳລັງລຶບ…") : L("Installing…", "ກຳລັງຕິດຕັ້ງ…");
            bool startup = StartupToggle.IsChecked == true;
            bool open = OpenToggle.IsChecked == true;
            bool deleteData = DeleteDataBox.IsChecked == true;
            bool startMenu = StartMenuToggle.IsChecked == true;
            string error = null;
            bool uiAccess = false;
            await Task.Run(() =>
            {
                try
                {
                    // Start menu support: trust the certificate here (setup already runs as admin); if that fails, it
                    // simply installs the normal way.
                    if (!uninstall && startMenu && !Installer.CertificateTrusted())
                        try { Installer.TrustCertificate(); } catch { }
                    if (uninstall) Installer.Uninstall(deleteData);
                    else uiAccess = Installer.Install(startup, text => Dispatcher.Invoke(() => PrimaryButton.Content = text));
                }
                catch (Exception ex) { error = ex.Message; }
            });

            step = Step.Done;
            InstallPage.Visibility = UninstallPage.Visibility = Visibility.Collapsed;
            DonePage.Visibility = Visibility.Visible;
            FooterText.Text = "";
            PrimaryButton.IsEnabled = SecondaryButton.IsEnabled = true;
            if (error != null)
            {
                DoneCircle.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Danger");
                DoneGlyph.Text = "";
                DoneText.Text = uninstall ? L("Couldn't finish removing it", "ລຶບບໍ່ສຳເລັດ") : L("Couldn't install", "ຕິດຕັ້ງບໍ່ສຳເລັດ");
                DoneDetail.Text = error;
                PrimaryButton.Visibility = Visibility.Collapsed;
                SecondaryButton.Content = L("Close", "ປິດ");
                return;
            }

            if (uninstall)
            {
                DoneText.Text = L("ຄໍານໍາ was removed", "ລຶບ ຄໍານໍາ ແລ້ວ");
                DoneDetail.Text = deleteData ? L("Your learned words and settings were deleted too.", "ຄຳທີ່ຮຽນຮູ້ແລ້ວ ແລະ ການຕັ້ງຄ່າ ຖືກລຶບນຳແລ້ວ.")
                                             : L("Your learned words are kept in case you reinstall.", "ຄຳທີ່ຮຽນຮູ້ແລ້ວ ຍັງເກັບໄວ້ ເຜື່ອທ່ານຕິດຕັ້ງໃໝ່.");
                PrimaryButton.Visibility = Visibility.Collapsed;
                SecondaryButton.Content = L("Close", "ປິດ");
            }
            else
            {
                DoneText.Text = L("You're all set", "ພ້ອມໃຊ້ແລ້ວ");
                DoneDetail.Text = L("ຄໍານໍາ is running" + (startup ? " and will start with Windows" : "") + ". Open it from Start any time to change settings.",
                                    "ຄໍານໍາ ກຳລັງເຮັດວຽກ" + (startup ? " ແລະ ຈະເປີດພ້ອມ Windows" : "") + ". ເປີດມັນຈາກ Start ໄດ້ທຸກເວລາ ເພື່ອປ່ຽນການຕັ້ງຄ່າ.");
                try { Installer.Launch(open); }
                catch (Exception ex) { DoneDetail.Text = L("Installed, but it couldn't start: ", "ຕິດຕັ້ງແລ້ວ ແຕ່ເປີດບໍ່ໄດ້: ") + ex.Message; }
                if (open) PrimaryButton.Visibility = Visibility.Collapsed;
                else PrimaryButton.Content = L("Open settings", "ເປີດການຕັ້ງຄ່າ");
                SecondaryButton.Content = L("Close", "ປິດ");
            }
        }

        void Secondary_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
