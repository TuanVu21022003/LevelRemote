using System;
using System.Threading.Tasks;

namespace Abi.LevelCdn.Editor
{
    /// <summary>Chạy lệnh async của kho từ code đồng bộ của Editor.</summary>
    public static class StorageTasks
    {
        /// <summary>
        /// Tạo client, chạy, rồi dọn client. Chạy hẳn trên thread pool, để luồng chính của Editor đợi được mà không tự khoá mình.
        /// </summary>
        public static Task<T> Run<TClient, T>(Func<TClient> createClient, Func<TClient, Task<T>> action)
        {
            return Task.Run(async () =>
            {
                TClient client = createClient();
                try
                {
                    return await action(client).ConfigureAwait(false);
                }
                finally
                {
                    (client as IDisposable)?.Dispose();
                }
            });
        }

        public static bool TryWait<T>(Task<T> task, out T result, out string error)
        {
            try
            {
                result = task.GetAwaiter().GetResult();
                error = null;
                return true;
            }
            catch (Exception e)
            {
                result = default;
                error = e.Message;
                return false;
            }
        }
    }

    /// <summary>Lượt upload chạy bằng Task. Kết quả của task là thông điệp thành công.</summary>
    public sealed class TaskUploadJob : ILevelUploadJob
    {
        private readonly Task<string> task;
        private readonly string failurePrefix;

        public TaskUploadJob(Task<string> task, string failurePrefix)
        {
            this.task = task;
            this.failurePrefix = failurePrefix;
        }

        public bool IsDone => task.IsCompleted;

        public bool Succeeded => task.Status == TaskStatus.RanToCompletion;

        public string Message => !IsDone ? "" : Succeeded ? task.Result
            : $"{failurePrefix}: {task.Exception?.GetBaseException().Message ?? "đã huỷ"}";

        public void Tick()
        {
        }
    }
}
