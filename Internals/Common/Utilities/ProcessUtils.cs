using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TanksRebirth.Internals.Common.Utilities;
public static class ProcessUtils {
    public static void PathOpenQuick(string path) {
        Process.Start(new ProcessStartInfo(path) {
            UseShellExecute = true
        });
    }
    public static void PathOpenQuick(string path, string workingDir) {
        Process.Start(new ProcessStartInfo(path) {
            UseShellExecute = true,
            WorkingDirectory = workingDir,
        });
    }
}
