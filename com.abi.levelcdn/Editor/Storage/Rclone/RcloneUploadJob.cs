using System;
using System.Collections.Generic;
using System.Diagnostics;
using Debug = UnityEngine.Debug;

namespace Abi.LevelCdn.Editor
{
    /// <summary>Chạy nối tiếp các lệnh rclone; lệnh trước lỗi thì các lệnh sau không chạy.</summary>
    public sealed class RcloneUploadJob : ILevelUploadJob
    {
        private readonly Queue<string> steps;
        private Process process;

        public bool IsDone { get; private set; }

        public bool Succeeded { get; private set; }

        public string Message { get; private set; } = "";

        public RcloneUploadJob(IEnumerable<string> steps)
        {
            this.steps = new Queue<string>(steps);
            StartNext();
        }

        public void Tick()
        {
            if (IsDone || process == null || !process.HasExited) return;
            int exitCode = process.ExitCode;
            process.Dispose();
            process = null;
            if (exitCode != 0) Finish(false, $"Upload THẤT BẠI (rclone exit {exitCode}). Xem log [LevelCdnUpload] phía trên.");
            else StartNext();
        }

        private void StartNext()
        {
            if (steps.Count == 0)
            {
                Finish(true, "Upload thành công.");
                return;
            }

            ProcessStartInfo info = new ProcessStartInfo
            {
                FileName = RcloneRunner.RclonePath,
                Arguments = steps.Dequeue(),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };

            try
            {
                process = Process.Start(info);
            }
            catch (Exception e)
            {
                Finish(false, $"Không chạy được rclone: {e.Message}");
                return;
            }

            // rclone -v ghi stats / log qua stderr, không phải lỗi thật; lỗi thật quyết định bằng exit code.
            process.OutputDataReceived += LogLine;
            process.ErrorDataReceived += LogLine;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        private void Finish(bool ok, string message)
        {
            steps.Clear();
            Succeeded = ok;
            Message = message;
            IsDone = true;
        }

        private static void LogLine(object sender, DataReceivedEventArgs e)
        {
            if (!string.IsNullOrEmpty(e.Data)) Debug.Log($"[LevelCdnUpload] {e.Data}");
        }
    }
}
