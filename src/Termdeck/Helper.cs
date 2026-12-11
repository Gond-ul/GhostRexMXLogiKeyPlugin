namespace Loupedeck.ClaudeTermDeckPlugin
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Threading.Tasks;

    // Runs ~/.claude/termdeck/termdeck.py, which holds all the session logic (and can be tested on its own).
    internal static class Helper
    {
        public static readonly String Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public static readonly String BaseDir = Path.Combine(Home, ".claude", "termdeck");
        public static readonly String SessionsDir = Path.Combine(BaseDir, "sessions");
        public static readonly String AliveFile = Path.Combine(BaseDir, "plugin.alive");
        private static readonly String Script = Path.Combine(BaseDir, "termdeck.py");
        private const String Python = "/usr/bin/python3";

        public static Boolean IsInstalled => File.Exists(Script);

        private static ProcessStartInfo StartInfo(String[] args, Boolean stdin)
        {
            var psi = new ProcessStartInfo(Python)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = stdin,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Home,
            };
            psi.ArgumentList.Add(Script);
            foreach (var a in args)
            {
                psi.ArgumentList.Add(a);
            }
            psi.Environment["HOME"] = Home;
            psi.Environment["PATH"] = "/usr/bin:/bin:/usr/sbin:/sbin:/opt/homebrew/bin:/usr/local/bin";
            return psi;
        }

        // Runs the helper and waits for it. Returns exit code, stdout and stderr.
        public static (Int32 Code, String Out, String Err) Run(Int32 timeoutMs, params String[] args)
        {
            try
            {
                using var p = Process.Start(StartInfo(args, stdin: false));
                var outTask = p.StandardOutput.ReadToEndAsync();
                var errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(true); } catch { }
                    return (-1, "", "timed out");
                }
                return (p.ExitCode, outTask.Result.Trim(), errTask.Result.Trim());
            }
            catch (Exception ex)
            {
                return (-1, "", ex.Message);
            }
        }

        // Runs an action in the background, logs the outcome, then calls done (e.g. to refresh).
        public static void RunAction(Action done, params String[] args)
        {
            Task.Run(() =>
            {
                var (code, stdout, stderr) = Run(20000, args);
                if (code == 0)
                {
                    PluginLog.Info($"termdeck {String.Join(' ', args)}: ok {stdout}");
                }
                else
                {
                    PluginLog.Warning($"termdeck {String.Join(' ', args)}: {code} {stderr}");
                }
                done?.Invoke();
            });
        }

        // Starts push-to-talk; the helper holds Space until we close its stdin.
        public static Process StartTalk(String sessionId)
        {
            try
            {
                var p = Process.Start(StartInfo(new[] { "talk", sessionId }, stdin: true));
                p.EnableRaisingEvents = true;
                p.Exited += (_, _) =>
                {
                    try
                    {
                        var outp = p.StandardOutput.ReadToEnd().Trim();
                        var err = p.StandardError.ReadToEnd().Trim();
                        if (p.ExitCode == 0)
                        {
                            PluginLog.Info($"termdeck talk {sessionId}: {outp}");
                        }
                        else
                        {
                            PluginLog.Warning($"termdeck talk {sessionId}: {p.ExitCode} {err}");
                        }
                    }
                    catch { }
                };
                return p;
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, "could not start talk");
                return null;
            }
        }

        public static void StopTalk(Process p)
        {
            if (p == null)
            {
                return;
            }
            try
            {
                p.StandardInput.Close();
            }
            catch { }
            Task.Run(() =>
            {
                try
                {
                    if (!p.WaitForExit(6000))
                    {
                        p.Kill(true);
                    }
                }
                catch { }
                finally
                {
                    p.Dispose();
                }
            });
        }

        public static void Heartbeat()
        {
            try
            {
                Directory.CreateDirectory(BaseDir);
                if (!File.Exists(AliveFile))
                {
                    File.WriteAllText(AliveFile, "");
                }
                File.SetLastWriteTimeUtc(AliveFile, DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                PluginLog.Warning(ex, "heartbeat failed");
            }
        }

        // Tells the hook the plugin is gone, so permission prompts stop waiting for the keypad at once.
        public static void Goodbye()
        {
            try
            {
                if (File.Exists(AliveFile))
                {
                    File.SetLastWriteTimeUtc(AliveFile, DateTime.UtcNow.AddHours(-1));
                }
            }
            catch { }
        }
    }
}
