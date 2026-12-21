# LevelRemote

Hai package Unity để game tải level từ server mà không cần ra bản app mới.

| Package | Vai trò |
|---|---|
| `com.abi.levelremote.contract` | Cổng nối, luôn nằm trong game |
| `com.abi.levelcdn` | Module tải level và tool build / upload, tuỳ chọn |

Thêm vào `Packages/manifest.json` của game:

```json
"com.abi.levelremote.contract": "https://github.com/TuanVu21022003/LevelRemote.git?path=com.abi.levelremote.contract#v1.4.0",
"com.abi.levelcdn": "https://github.com/TuanVu21022003/LevelRemote.git?path=com.abi.levelcdn#v1.4.0"
```

Hướng dẫn gắn vào code game và cấu hình: [com.abi.levelcdn/README.md](com.abi.levelcdn/README.md).