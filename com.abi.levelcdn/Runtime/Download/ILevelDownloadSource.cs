namespace Abi.LevelCdn
{
    /// <summary>
    /// Nơi game TẢI level về. Việc duy nhất của nó là biến một thư mục trên kho thành URL; tải, cache và chọn bản là việc
    /// của Addressables và <see cref="LevelCdnProvider"/>. Thêm nơi tải mới = viết một class rồi gọi
    /// <see cref="LevelDownloadSources.Register"/>, không phải sửa code có sẵn.
    /// </summary>
    public interface ILevelDownloadSource
    {
        /// <summary>Id lưu trong LevelCdnSettings. Đã phát hành thì không được đổi.</summary>
        string Id { get; }

        string DisplayName { get; }

        /// <summary>Đủ thông tin công khai để ghép URL chưa.</summary>
        bool IsConfigured(LevelCdnSettings settings);

        /// <summary>
        /// URL của thư mục <paramref name="folder"/> (dạng "MyGame/Release/Android", hoặc "[BuildTarget]" ở cuối khi Addressables
        /// build). Nơi gọi nối thêm "/{tên file}" vào cuối, nên kết quả không được kết thúc bằng "/".
        /// </summary>
        string BuildFolderUrl(LevelCdnSettings settings, string folder);
    }
}
