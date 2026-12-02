using System;
using System.Net;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle("额度台 · Quota Desk")]
[assembly: AssemblyProduct("Quota Desk")]
[assembly: AssemblyDescription("Windows 桌面组件、订阅阅读与 AI 额度看板")]
[assembly: AssemblyVersion("1.11.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace QuotaDesk
{
    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            bool background = Array.Exists(args, arg => string.Equals(arg, "--background", StringComparison.OrdinalIgnoreCase));
            try
            {
                string instance = @"Local\QuotaDesk.v1." + WindowsIdentity.GetCurrent().User.Value;
                return Run(background, instance, new Store());
            }
            catch (Exception ex)
            {
                if (!background)
                    MessageBox.Show("额度台无法启动。\n" + ex.Message, "额度台", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }

        internal static int Run(bool background, string instance, Store store)
        {
            bool first;
            // Publish the event first so a simultaneous launch can always wake the eventual primary.
            using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset, instance + ".show"))
            using (var mutex = new Mutex(false, instance, out first))
            {
                if (!first)
                {
                    if (!background) activate.Set();
                    return 0;
                }
                ServicePointManager.SecurityProtocol = SecurityProtocolType.SystemDefault;
                var prefs = store.Load();
                // The reader can also start directly from Explorer after an upgrade.
                // A failed migration can be retried from the reader card without blocking the dashboard.
                try { Dashboard.PrepareReader(prefs); }
                catch (System.IO.IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (System.Security.Cryptography.CryptographicException) { }
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources = (ResourceDictionary)Ui.LoadXaml("Skin.xaml");
                using (var dashboard = new Dashboard(store, prefs, true))
                {
                    app.Startup += delegate { dashboard.Start(background); };
                    var wake = ThreadPool.RegisterWaitForSingleObject(activate, delegate {
                        if (!app.Dispatcher.HasShutdownStarted)
                            app.Dispatcher.BeginInvoke(new Action(dashboard.Open));
                    }, null, Timeout.Infinite, false);
                    try { return app.Run(); }
                    finally { wake.Unregister(null); }
                }
            }
        }
    }
}
