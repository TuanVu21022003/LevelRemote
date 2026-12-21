# Level Remote Contract

Cổng nối giữa code game và module tải level từ server (`com.abi.levelcdn`).

Package này luôn nằm trong game. Code game gọi `LevelRemote.Current`; khi không có module nào đăng ký, mọi lời gọi
trả về ngay và không làm gì, nên game chơi level bake như bình thường.

- `ILevelRemote`: những gì game gọi sang module.
- `ILevelHost`: những gì module hỏi lại game. Game đăng ký bằng `LevelRemote.SetHost(...)`.
- `LevelRemote`: điểm truy cập chung.

Hướng dẫn gắn vào game nằm trong README của `com.abi.levelcdn`.
