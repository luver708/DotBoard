using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DotBoard
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        private static void LogError(string kind, object exObj)
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "DotBoard"
                );
                Directory.CreateDirectory(dir);
                string logPath = Path.Combine(dir, "error.log");
                string entry = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}: {2}{3}{3}",
                    DateTime.Now, kind, exObj, Environment.NewLine);
                File.AppendAllText(logPath, entry);
            }
            catch { }
        }

        [STAThread]
        private static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) =>
            {
                LogError("ThreadException", e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                LogError("UnhandledException", e.ExceptionObject);
            };

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string initialFile = (args != null && args.Length > 0 && File.Exists(args[0])) ? args[0] : null;
            Application.Run(new MainForm(initialFile));
        }
    }
}
