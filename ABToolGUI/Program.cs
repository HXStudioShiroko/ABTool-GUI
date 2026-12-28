#nullable enable

using System.Text;

namespace ABToolGui;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(false);
        }
        catch
        {
            // WinExe normally has no console; legacy calls redirect Console.Out to the GUI log.
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }
}
