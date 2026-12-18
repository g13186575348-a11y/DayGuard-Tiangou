using System;
using System.Diagnostics;
using System.IO;

// DayGuardWatch: windowless replacement for ChaiGuardWatch.ps1.
// The old per-minute scheduled task launched powershell.exe -WindowStyle Hidden,
// but with Windows Terminal as the default console host a terminal window still
// flashed on screen every minute and stole keyboard focus. This exe is built
// with /target:winexe (GUI subsystem), so it never allocates a console window.
//
// Logic is identical to the old script:
//   if DayGuard is not running, start the ChaiGuard scheduled task.
// Usage: DayGuardWatch.exe [--json]
//   --json writes {"dayguard_running":bool,"started_task":bool} to
//   DayGuardWatch-status.json next to the exe (no console to print to).
class DayGuardWatch
{
    static int Main(string[] args)
    {
        bool json = false;
        foreach (string a in args)
        {
            if (a == "--json") json = true;
            if (a == "--help")
            {
                WriteStatus("{\"usage\":\"DayGuardWatch.exe [--json]\",\"does\":\"starts ChaiGuard task if DayGuard process is absent; never opens a window\"}");
                return 0;
            }
        }

        bool running = Process.GetProcessesByName("DayGuard").Length > 0;
        bool started = false;
        if (!running)
        {
            var psi = new ProcessStartInfo("schtasks.exe", "/run /tn ChaiGuard");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            using (Process p = Process.Start(psi))
            {
                p.WaitForExit(15000);
                started = p.ExitCode == 0;
            }
        }
        if (json)
        {
            WriteStatus("{\"dayguard_running\":" + (running ? "true" : "false") +
                        ",\"started_task\":" + (started ? "true" : "false") +
                        ",\"time\":\"" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\"}");
        }
        return 0;
    }

    static void WriteStatus(string text)
    {
        try
        {
            string dir = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
            File.WriteAllText(Path.Combine(dir, "DayGuardWatch-status.json"), text);
        }
        catch { }
    }
}
