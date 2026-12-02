using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace QuotaDesk
{
    internal sealed class LoginStartup
    {
        private readonly string shortcut, executable;

        public LoginStartup() : this(Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            typeof(Program).Assembly.Location) { }

        internal LoginStartup(string folder, string executable)
        {
            if (string.IsNullOrEmpty(folder)) throw new DirectoryNotFoundException("找不到当前用户的启动文件夹。");
            shortcut = Path.Combine(folder, "QuotaDesk - Tray.lnk");
            this.executable = Path.GetFullPath(executable);
        }

        public bool Enabled { get { return File.Exists(shortcut); } }

        public void SetEnabled(bool enable)
        {
            if (!enable) { File.Delete(shortcut); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(shortcut));
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            object link = null;
            try
            {
                link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcut });
                Set(link, "TargetPath", executable);
                Set(link, "Arguments", "--background");
                Set(link, "WorkingDirectory", Path.GetDirectoryName(executable));
                Set(link, "Description", "登录 Windows 时在系统托盘运行额度台");
                link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            }
            finally
            {
                if (link != null) Marshal.FinalReleaseComObject(link);
                Marshal.FinalReleaseComObject(shell);
            }
        }

        private static void Set(object link, string name, string value)
        {
            link.GetType().InvokeMember(name, BindingFlags.SetProperty, null, link, new object[] { value });
        }
    }
}
