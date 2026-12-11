namespace Loupedeck.ClaudeTermDeckPlugin
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Runtime.InteropServices;
    using System.Text;
    using Microsoft.Win32.SafeHandles;

    // Starts programs with macOS posix_spawn. Inside the Logi Plugin Service, .NET's Process.Start costs
    // 30-40 ms per program; posix_spawn costs 2-3 ms. Every key press and refresh runs rex, so this is
    // where the plugin's speed comes from. Returns null if posix_spawn itself is unavailable.
    internal static class Spawn
    {
        private const Int16 POSIX_SPAWN_CLOEXEC_DEFAULT = 0x4000;   // the child gets only fds 0, 1, 2
        private const Int32 F_SETFD = 2, FD_CLOEXEC = 1, O_RDONLY = 0, SIGKILL = 9, EINTR = 4;

        [DllImport("libc", SetLastError = true)]
        private static extern Int32 posix_spawn(out Int32 pid, String path, ref IntPtr fileActions, ref IntPtr attr, IntPtr[] argv, IntPtr[] envp);

        [DllImport("libc")]
        private static extern Int32 posix_spawn_file_actions_init(ref IntPtr fa);

        [DllImport("libc")]
        private static extern Int32 posix_spawn_file_actions_destroy(ref IntPtr fa);

        [DllImport("libc")]
        private static extern Int32 posix_spawn_file_actions_adddup2(ref IntPtr fa, Int32 fd, Int32 newFd);

        [DllImport("libc")]
        private static extern Int32 posix_spawn_file_actions_addopen(ref IntPtr fa, Int32 fd, String path, Int32 flags, Int32 mode);

        [DllImport("libc")]
        private static extern Int32 posix_spawn_file_actions_addchdir_np(ref IntPtr fa, String path);

        [DllImport("libc")]
        private static extern Int32 posix_spawnattr_init(ref IntPtr attr);

        [DllImport("libc")]
        private static extern Int32 posix_spawnattr_setflags(ref IntPtr attr, Int16 flags);

        [DllImport("libc")]
        private static extern Int32 posix_spawnattr_destroy(ref IntPtr attr);

        [DllImport("libc", SetLastError = true)]
        private static extern Int32 pipe(Int32[] fds);

        [DllImport("libc", SetLastError = true)]
        private static extern Int32 fcntl(Int32 fd, Int32 cmd, Int32 arg);

        [DllImport("libc", SetLastError = true)]
        private static extern Int32 close(Int32 fd);

        [DllImport("libc", SetLastError = true)]
        private static extern Int32 waitpid(Int32 pid, out Int32 status, Int32 options);

        [DllImport("libc", SetLastError = true)]
        private static extern Int32 kill(Int32 pid, Int32 sig);

        private static Boolean _broken;

        public static (Int32 Code, String Out, String Err)? Run(String exe, IReadOnlyList<String> args, IDictionary<String, String> env, String cwd, Int32 timeoutMs)
        {
            if (_broken)
            {
                return null;
            }
            var outPipe = new Int32[2];
            var errPipe = new Int32[2];
            var strings = new List<IntPtr>();
            IntPtr Utf8(String s)
            {
                var p = Marshal.StringToCoTaskMemUTF8(s);
                strings.Add(p);
                return p;
            }
            var fa = IntPtr.Zero;
            var attr = IntPtr.Zero;
            Boolean faInit = false, attrInit = false;
            try
            {
                if (pipe(outPipe) != 0 || pipe(errPipe) != 0)
                {
                    return null;
                }
                foreach (var fd in outPipe.Concat(errPipe))
                {
                    fcntl(fd, F_SETFD, FD_CLOEXEC);     // never leak into other programs the service starts
                }
                faInit = posix_spawn_file_actions_init(ref fa) == 0;
                attrInit = posix_spawnattr_init(ref attr) == 0;
                posix_spawn_file_actions_addopen(ref fa, 0, "/dev/null", O_RDONLY, 0);
                posix_spawn_file_actions_adddup2(ref fa, outPipe[1], 1);
                posix_spawn_file_actions_adddup2(ref fa, errPipe[1], 2);
                if (cwd != null)
                {
                    posix_spawn_file_actions_addchdir_np(ref fa, cwd);
                }
                posix_spawnattr_setflags(ref attr, POSIX_SPAWN_CLOEXEC_DEFAULT);

                var argv = new IntPtr[args.Count + 2];
                argv[0] = Utf8(exe);
                for (var i = 0; i < args.Count; i++)
                {
                    argv[i + 1] = Utf8(args[i]);
                }
                var envp = env.Select(kv => Utf8($"{kv.Key}={kv.Value}")).Append(IntPtr.Zero).ToArray();

                var rc = posix_spawn(out var pid, exe, ref fa, ref attr, argv, envp);
                close(outPipe[1]);
                close(errPipe[1]);
                outPipe[1] = errPipe[1] = -1;
                if (rc != 0)
                {
                    return (-1, "", $"cannot start {exe}: error {rc}");
                }

                using var outStream = new FileStream(new SafeFileHandle((IntPtr)outPipe[0], true), FileAccess.Read, 1);
                using var errStream = new FileStream(new SafeFileHandle((IntPtr)errPipe[0], true), FileAccess.Read, 1);
                outPipe[0] = errPipe[0] = -1;

                // Read on this thread (no reader tasks to wait for); a timer kills a hung program, which ends
                // the reads. These programs write little to stderr, so reading it second cannot deadlock.
                var timedOut = false;
                using (new System.Threading.Timer(_ => { timedOut = true; kill(pid, SIGKILL); }, null, timeoutMs, System.Threading.Timeout.Infinite))
                {
                    var stdout = new StreamReader(outStream, Encoding.UTF8).ReadToEnd();
                    var stderr = new StreamReader(errStream, Encoding.UTF8).ReadToEnd();
                    Int32 status;
                    while (waitpid(pid, out status, 0) == -1 && Marshal.GetLastPInvokeError() == EINTR)
                    {
                    }
                    if (timedOut)
                    {
                        return (-1, "", "timed out");
                    }
                    var code = (status & 0x7f) == 0 ? (status >> 8) & 0xff : -1;
                    return (code, stdout, stderr);
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                _broken = true;
                PluginLog.Warning(ex, "posix_spawn unavailable; using Process.Start");
                return null;
            }
            finally
            {
                foreach (var fd in outPipe.Concat(errPipe))
                {
                    if (fd > 0)
                    {
                        close(fd);
                    }
                }
                if (faInit)
                {
                    posix_spawn_file_actions_destroy(ref fa);
                }
                if (attrInit)
                {
                    posix_spawnattr_destroy(ref attr);
                }
                foreach (var p in strings)
                {
                    Marshal.FreeCoTaskMem(p);
                }
            }
        }

        // The service's environment with HOME and PATH set the way the helpers expect.
        public static Dictionary<String, String> Environment(String home, String path)
        {
            var env = new Dictionary<String, String>();
            foreach (DictionaryEntry kv in System.Environment.GetEnvironmentVariables())
            {
                env[(String)kv.Key] = (String)kv.Value;
            }
            env["HOME"] = home;
            env["PATH"] = path;
            return env;
        }
    }
}
