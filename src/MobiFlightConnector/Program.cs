using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MobiFlight.UI;
using System;
using System.Configuration;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MobiFlight
{
    static class Program
    {
        static Mutex mutex = new Mutex(true, "{57699317-1D72-4B54-82BC-CF6B38254550}");
        /// <summary>
        /// Der Haupteinstiegspunkt für die Anwendung.
        /// </summary>
        [STAThread]
        static void Main()
        {
            if (mutex.WaitOne(TimeSpan.Zero, true))
            {
                CheckForCorruptSettings();

                var host = CreateHost();
                var services = host.Services;

                // this is needed for correct conversion
                CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
                CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
                
                Application.EnableVisualStyles();
                Application.SetHighDpiMode(HighDpiMode.SystemAware);
                Application.SetCompatibleTextRenderingDefault(true);
                Application.Run(services.GetRequiredService<MainForm>());
                mutex.ReleaseMutex();

                // Must stay the last statement: nothing after it runs. See EndProcess for the reason.
                EndProcess();
            }
            else
            {
                // send our Win32 message to make the currently running instance
                // jump on top of all the other windows
                NativeMethods.PostMessage(
                    (IntPtr)NativeMethods.HWND_BROADCAST,
                    NativeMethods.WM_SHOWME,
                    IntPtr.Zero,
                    IntPtr.Zero);
            }
        }

        // ISSUE
        // MobiFlight crashed at the very end of every close. The window was gone, but the process stayed for about 10 more
        // seconds while Windows recorded the crash, and the exit code was 0x80131623 (fail-fast). The Windows event log said:
        // "A callback was made on a garbage collected delegate of type 'System.Private.CoreLib!System.EventHandler::Invoke'."
        //
        // FINDINGS
        // - The cause is Microsoft.FlightSimulator.SimConnect.dll (10.0.61637.0, from the FSX era), a mixed native and managed
        //   library written for the old .NET Framework. When it loads, it registers an EventHandler with native code, to be
        //   called when the process exits (RegisterModuleUninitializer).
        // - Nothing on the .NET side keeps that EventHandler alive. The garbage collector removes it, and the call at exit
        //   then makes the runtime end the process with a crash.
        // - A small test program that only loads this library shows the same crash. Without the library it exits cleanly.
        // - Keeping the EventHandler alive is no solution: when no garbage collection ran before the exit, the library's
        //   exit code failed as well, with an SEHException.
        //
        // SOLUTION
        // End the process with TerminateProcess, which does not run the exit code of the loaded libraries. This is safe here
        // because the normal cleanup is complete: MainForm has stopped the config, disconnected the devices and the
        // simulators and saved the settings before Application.Run returns, and the log file is written line by line.
        // Environment.Exit does not help, because it runs the same exit code.
        //
        // Cleanup that must run at exit belongs in MainForm or before this call, not in a ProcessExit handler. This method can
        // be removed once the SimConnect library is replaced by one that supports the current .NET.
        private static void EndProcess()
        {
            try
            {
                // Only returns when it failed. The exit code is 0 unless something set Environment.ExitCode.
                TerminateProcess(GetCurrentProcess(), (uint)Environment.ExitCode);
                Log.Instance.log($"Ending the process directly failed (Windows error {Marshal.GetLastWin32Error()}); exiting normally.", LogSeverity.Warn);
            }
            catch (Exception ex)
            {
                // Not fatal: the process exits the normal way, with the crash described above.
                Log.Instance.log($"Ending the process directly failed ({ex.GetType().Name}: {ex.Message}); exiting normally.", LogSeverity.Error);
            }
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TerminateProcess(IntPtr process, uint exitCode);

        // The .NET Settings system can result in corrupted settings files if the PC crashes while the app is running.
        // Unfortunately this is a not uncommon occurrence when using Microsoft Flight Simulator 2020. It's hard to
        // catch the exception from the underlying settings system so instead the common solution is to test the
        // validity of the settings file before ever referencing it in code and then deleting if the file is
        // corrupted. This causes the settings system to automatically load the defaults in the case of a corrupted
        // file. This solution comes from https://stackoverflow.com/a/18905791.
        // 
        // Returns true if a corrupt config was found.
        private static void CheckForCorruptSettings()
        {
            try
            {
                var config = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal);
            }
            catch (ConfigurationErrorsException ex)
            {
                string filename = string.Empty;
                if (!string.IsNullOrEmpty(ex.Filename))
                {
                    filename = ex.Filename;
                }
                else
                {
                    var innerEx = ex.InnerException as ConfigurationErrorsException;
                    if (innerEx != null && !string.IsNullOrEmpty(innerEx.Filename))
                    {
                        filename = innerEx.Filename;
                    }
                }

                if (!string.IsNullOrEmpty(filename))
                {
                    if (System.IO.File.Exists(filename))
                    {
                        var fileInfo = new System.IO.FileInfo(filename);
                        var watcher
                             = new System.IO.FileSystemWatcher(fileInfo.Directory.FullName, fileInfo.Name);
                        System.IO.File.Delete(filename);
                        if (System.IO.File.Exists(filename))
                        {
                            watcher.WaitForChanged(System.IO.WatcherChangeTypes.Deleted);
                        }
                    }
                }
            }
        }

        private static IHost CreateHost()
        {
            var host = Host.CreateDefaultBuilder()
                .ConfigureServices(services =>
                {
                    services.AddSingleton<MainForm>();
                }).Build();

            return host;
        }
    }
}