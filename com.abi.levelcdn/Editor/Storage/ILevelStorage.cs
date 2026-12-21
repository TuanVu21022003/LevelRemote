using System.Collections.Generic;

namespace Abi.LevelCdn.Editor
{
    /// <summary>Thư mục trên kho mà một thao tác nhắm tới: một variant và một platform của game.</summary>
    public readonly struct LevelStorageTarget
    {
        public readonly LevelCdnSettings Settings;
        public readonly string Variant;
        public readonly string Platform;

        public LevelStorageTarget(LevelCdnSettings settings, string variant, string platform)
        {
            Settings = settings;
            Variant = variant;
            Platform = platform;
        }

        /// <summary>{prefix}/{variant}/{platform}, giống hệt phía runtime.</summary>
        public string Folder => LevelCdn.BuildFolder(Settings, Variant, Platform);
    }

    /// <summary>Một lượt upload đang chạy nền. LevelCdnSetup gọi <see cref="Tick"/> mỗi nhịp Editor cho tới khi IsDone.</summary>
    public interface ILevelUploadJob
    {
        bool IsDone { get; }

        bool Succeeded { get; }

        string Message { get; }

        void Tick();
    }

    /// <summary>Đưa file level lên kho.</summary>
    public interface ILevelUploader
    {
        /// <summary>
        /// Bắt đầu upload file trong <paramref name="sourceDir"/> khớp <paramref name="scope"/>. Thứ tự BẮT BUỘC: bundle, rồi
        /// catalog .bin, rồi catalog .hash, để người chơi không bao giờ thấy catalog trỏ tới bundle chưa có.
        /// </summary>
        ILevelUploadJob StartUpload(LevelStorageTarget target, string sourceDir, LevelUploadScope scope);
    }

    /// <summary>Xem và dọn file đang có trên kho.</summary>
    public interface ILevelStorageBrowser
    {
        /// <summary>File nằm thẳng trong thư mục đích. Thư mục chưa có gì thì trả true kèm danh sách rỗng.
        /// withMd5 = true: Hashes phải có MD5, hoặc SHA-256 khi kho không có MD5.</summary>
        bool TryListFiles(LevelStorageTarget target, bool withMd5, out List<RemoteFileInfo> files, out string error);

        /// <summary>Đọc một file như người chơi đang thấy. maxBytes = 0 là đọc hết.</summary>
        bool TryReadText(LevelStorageTarget target, string fileName, int maxBytes, out string text, out string error);

        /// <summary>Xoá đúng các file này. Nơi gọi đã xác nhận và kiểm tra lại.</summary>
        bool DeleteFiles(LevelStorageTarget target, IReadOnlyList<RemoteFileInfo> files, out string output);
    }

    /// <summary>
    /// Một kho nhận level. Thêm kho mới = viết một class có constructor public không tham số; <see cref="LevelStorages"/>
    /// tự tìm thấy và cửa sổ Level CDN tự liệt kê. Muốn có form nhập thì thêm một <see cref="ILevelStorageGui"/> cùng Id.
    /// </summary>
    public interface ILevelStorage : ILevelUploader, ILevelStorageBrowser
    {
        /// <summary>Id lưu trong LevelCdnSettings. Đã phát hành thì không được đổi.</summary>
        string Id { get; }

        string DisplayName { get; }

        /// <summary>Id của ILevelDownloadSource đọc được từ kho này, để cảnh báo khi game tải về từ chỗ khác.</summary>
        string DownloadSourceId { get; }

        /// <summary>
        /// Kho nằm sau CDN cache theo tên file: ghi đè một bundle cùng tên thì phải purge cache. false khi mỗi lần upload là một
        /// phiên bản riêng (CCD).
        /// </summary>
        bool NeedsPurgeAfterOverwrite { get; }

        /// <summary>Đủ cấu hình công khai (nằm trong LevelCdnSettings) chưa.</summary>
        bool CheckConfig(LevelCdnSettings settings, out string error);

        /// <summary>Máy này đã đủ công cụ và khoá chưa. Được gọi mỗi lần vẽ cửa sổ nên phải nhanh (có cache).</summary>
        bool CheckMachine(LevelCdnSettings settings, out string error);

        /// <summary>Đích upload dạng người đọc được, dùng trong hộp thoại và log.</summary>
        string Describe(LevelStorageTarget target);
    }
}
