using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using PredictiveText.Ui;

namespace PredictiveText.Setup
{
    public partial class SetupWindow : Window
    {
        enum Step { Ready, Working, Done }

        readonly bool uninstall;
        Step step = Step.Ready;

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

            if (uninstall)
            {
                Title = CaptionText.Text = "Uninstall ຄໍານໍາ";
                Heading.Text = "Uninstall ຄໍານໍາ";
                SubHeading.Text = "Version " + Installer.Version;
                InstallPage.Visibility = Visibility.Collapsed;
                UninstallPage.Visibility = Visibility.Visible;
                PrimaryButton.Content = "Uninstall";
            }
            else
            {
                Heading.Text = "ຄໍານໍາ - Lao Predictive Text";
                SubHeading.Text = "Beta " + Installer.Version + (Installer.IsInstalled ? " · already installed" : "");
                PrimaryButton.Content = Installer.IsInstalled ? "Update" : "Install";
                StartupToggle.IsChecked = Installer.StartsWithWindows;
                FooterText.Text = Installer.Dir;
                FooterText.ToolTip = Installer.Dir;
                // Off unless you turned it on before (then it stays on).
                StartMenuToggle.IsChecked = Installer.CertificateTrusted();
            }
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
            PrimaryButton.IsEnabled = SecondaryButton.IsEnabled = false;
            PrimaryButton.Content = uninstall ? "Removing…" : "Installing…";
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
                DoneGlyph.Text = "";
                DoneText.Text = uninstall ? "Couldn't finish removing it" : "Couldn't install";
                DoneDetail.Text = error;
                PrimaryButton.Visibility = Visibility.Collapsed;
                SecondaryButton.Content = "Close";
                return;
            }

            if (uninstall)
            {
                DoneText.Text = "ຄໍານໍາ was removed";
                DoneDetail.Text = deleteData ? "Your learned words and settings were deleted too." : "Your learned words are kept in case you reinstall.";
                PrimaryButton.Visibility = Visibility.Collapsed;
                SecondaryButton.Content = "Close";
            }
            else
            {
                DoneText.Text = "You're all set";
                DoneDetail.Text = "ຄໍານໍາ is running" + (startup ? " and will start with Windows" : "") + ". Open it from Start any time to change settings.";
                try { Installer.Launch(open); }
                catch (Exception ex) { DoneDetail.Text = "Installed, but it couldn't start: " + ex.Message; }
                if (open) PrimaryButton.Visibility = Visibility.Collapsed;
                else PrimaryButton.Content = "Open settings";
                SecondaryButton.Content = "Close";
            }
        }

        void Secondary_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
