using System;
using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("订阅阅读 · 额度台")]
[assembly: AssemblyProduct("Quota Desk RSS Reader")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace QuotaDesk
{
    internal static class ReaderProgram
    {
        [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);

        [STAThread]
        public static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            ServicePointManager.SecurityProtocol = SecurityProtocolType.SystemDefault;
            try
            {
                string instance = @"Local\QuotaDesk.Reader.v1." + WindowsIdentity.GetCurrent().User.Value + ReaderStore.InstanceSuffix;
                return Run(instance, new ReaderStore(), () => new FeedCollection());
            }
            catch (Exception err)
            {
                MessageBox.Show("阅读器未能启动。\n" + err.Message, "订阅阅读", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        internal static int Run(string instance, ReaderStore store, Func<FeedCollection> collections)
        {
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, instance + ".show"))
            using (var primary = new Mutex(false, instance))
            {
                bool owns;
                try { owns = primary.WaitOne(0); }
                catch (AbandonedMutexException) { owns = true; }
                if (!owns)
                {
                    GiveReaderForegroundPermission();
                    wake.Set();
                    return 0;
                }
                try
                {
                    using (var window = new ReaderForm(store, store.Load(), collections))
                    {
                        // Queue wake requests received during startup onto the UI thread.
                        window.CreateControl();
                        IntPtr handle = window.Handle;
                        var registration = ThreadPool.RegisterWaitForSingleObject(wake, delegate {
                            try { window.BeginInvoke(new Action(window.Wake)); }
                            catch (InvalidOperationException) { }
                        }, null, Timeout.Infinite, false);
                        try { Application.Run(window); }
                        finally { registration.Unregister(null); }
                    }
                    return 0;
                }
                finally { primary.ReleaseMutex(); }
            }
        }

        private static void GiveReaderForegroundPermission()
        {
            using (var self = Process.GetCurrentProcess())
            {
                foreach (var peer in Process.GetProcessesByName(self.ProcessName))
                using (peer)
                {
                    try
                    {
                        if (peer.Id != self.Id && peer.SessionId == self.SessionId &&
                            string.Equals(peer.MainModule.FileName, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                            AllowSetForegroundWindow(peer.Id);
                    }
                    catch (System.ComponentModel.Win32Exception) { }
                    catch (InvalidOperationException) { }
                }
            }
        }
    }
}
