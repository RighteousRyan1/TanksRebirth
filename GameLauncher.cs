using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using TanksRebirth.Internals.Common;

namespace TanksRebirth;

// GENERAL PROBLEMS:
// Something appears to be seriously eating at the game's performance. spikes happen but i'm not sure if it's just steam or what?
// Could be expensive calculations with AI Controlled tanks in the menu
public static partial class GameLauncher {
    public static bool AutoLaunch = true;
    public static bool IsRunning { get; private set; }
    public static bool IsConsoleAllocated { get; private set; }

    public static string[] Args { get; private set; } = [];
    public static void LaunchGame() {
        IsRunning = true;
        using var game = new TankGame();
        game.Run();
    }

    [LibraryImport("Kernel32.dll", EntryPoint = "AllocConsole", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllocConsole();

    [Conditional("DEBUG")]
    public static void DebugCheck() {
        /*
         *  Boot up console for debugging purposes and other goods.
         *  ...Only if a debugger is attached.
         */
        // if (!Debugger.IsAttached) return;
        AllocConsole();
        Thread.Sleep(1000);
        Console.OpenStandardOutput();
        Console.OpenStandardError();
        IsConsoleAllocated = true;
    }
    
    //[STAThread]
    static void Main(string[] args) {
        Args = args;
        DebugCheck();
        Console.WriteLine("args: " + string.Join(", ", args));

        // i think a launch arg is good enough here...
        // weirdly enough doesn't work. oh no.... anyway
        if (!IsConsoleAllocated && args.Contains("--console")) {
            AllocConsole();
            IsConsoleAllocated = true;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "crash.txt"), e.ExceptionObject.ToString());

        Console.WriteLine("args: " + string.Join(", ", args));

        GamepadSimulator.ParseArguments(args);

        if (AutoLaunch)
            LaunchGame();
    }

    public static void CloseGame() => TankGame.Instance.Exit();
}