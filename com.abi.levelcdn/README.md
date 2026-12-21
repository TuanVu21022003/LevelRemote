# Level CDN

Module cho game Unity tải level từ server (Cloudflare R2 hoặc kho S3 tương thích) mà không cần ra bản app mới.
Gồm phần chạy trong game (tải, cache, chọn nguồn level) và tool trong Editor (build, upload, dọn kho).

Module là tuỳ chọn. Game chỉ nói chuyện với nó qua package `com.abi.levelremote.contract`; gỡ module ra thì game
vẫn biên dịch và chơi level bake như cũ.

## Cách hoạt động

- Mỗi level vẫn có bản bake trong app. Server giữ một bản sao của toàn bộ level, đóng gói 100 level một gói.
- Lúc mở app, module nạp danh mục level trên server rồi tải ở nền các gói mới hoặc đã đổi.
- Khi vào một level, thứ tự chọn nguồn là:
  1. Các level đầu (mặc định level 1 và 2): luôn dùng bản bake.
  2. Bộ level test đang bật, nếu đã tải sẵn.
  3. Bản trên server, nếu đã tải sẵn.
  4. Bản bake.
  5. Bản trên server chưa tải: chỉ khi level không có bản bake, và phải tải xong mới vào được.
- Bản tải về mà game không đọc được thì bị bỏ, game dùng bản bake.

## Yêu cầu

- Unity 6, Addressables 2.2.2 trở lên.
- UniTask cài dạng package (có assembly `UniTask` và `UniTask.Addressables`).
- File level là file text, tên đúng dạng `Level_{số}` (ví dụ `Level_12.json`), nằm thẳng trong một thư mục.
- Build profile có scripting define `CHEAT_ONLY` hoặc `RELEASE_ONLY`. Tool dùng define này để tách bản Cheat và
  Release trên server.
- Build target Android hoặc iOS.
- Máy build có [rclone](https://rclone.org). Cửa sổ tool có nút cài.

Game nào lệch khỏi các điều trên (level là prefab, tên file khác dạng) thì phải sửa module, không chỉ sửa phần gắn.

## Cài vào game

Cần cả hai package: `com.abi.levelremote.contract` và `com.abi.levelcdn`.

**Qua git** (nên dùng khi có nhiều game): thêm vào `Packages/manifest.json`

```json
"com.abi.levelremote.contract": "https://github.com/TuanVu21022003/LevelRemote.git?path=com.abi.levelremote.contract#v1.0.0",
"com.abi.levelcdn": "https://github.com/TuanVu21022003/LevelRemote.git?path=com.abi.levelcdn#v1.0.0"
```

**Copy tay**: chép hai thư mục vào `Packages/` của game.

Nếu code game nằm trong asmdef riêng, thêm tham chiếu `Abi.LevelRemote.Contract` vào asmdef đó. Game không được
tham chiếu `Abi.LevelCdn`.

## Gắn vào code game

Có hai việc: viết một file host, và đặt năm lời gọi.

### 1. File host

Module hỏi game bốn câu qua `ILevelHost`. Tạo file dưới đây trong code game và điền các chỗ `TODO`.

```csharp
using System;
using Abi.Levels;
using UnityEngine;

public sealed class LevelRemoteHost : ILevelHost
{
    private static readonly LevelRemoteHost Shared = new LevelRemoteHost();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void RegisterOnBoot() => LevelRemote.SetHost(Shared);

#if UNITY_EDITOR
    // Tool build / upload chạy ngoài Play mode cũng cần hỏi max level và kiểm tra file level.
    [UnityEditor.InitializeOnLoadMethod]
    private static void RegisterInEditor() => LevelRemote.SetHost(Shared);
#endif

    // Người chơi đang ở level mấy. Ngoài Play mode trả 1.
    public int CurrentLevel => Application.isPlaying ? /* TODO */ 1 : 1;

    // Game bake tới level mấy. Tool chỉ upload level 1..giá trị này.
    public int BakedMaxLevel => /* TODO */ 0;

    // Level này có file bake trong app không.
    public bool HasBakedLevel(int sourceLevel) => /* TODO */ true;

    // Nội dung file có giải mã ra một level chơi được không. Không được ném exception.
    public bool IsPlayable(string levelText)
    {
        try
        {
            /* TODO: giải mã rồi kiểm tra tối thiểu, ví dụ có lưới và có ô */
            return !string.IsNullOrWhiteSpace(levelText);
        }
        catch (Exception)
        {
            return false;
        }
    }

    // Game không chọn bộ level test qua Remote Config thì để nguyên hai dòng này.
    public bool IsRemoteConfigLoaded => true;
    public string RemoteTestVersion => "";
}
```

`IsPlayable` là chốt chặn quan trọng nhất: tool dùng nó để chặn build khi có file level hỏng, và game dùng nó để
bỏ bản tải về bị lỗi.

### 2. Năm lời gọi

Mọi lời gọi đi qua `LevelRemote.Current`. Khi không có module, chúng trả về ngay và không làm gì.

| Đặt ở đâu | Gọi gì |
|---|---|
| Ngay trước khi nạp level đầu lúc mở app | `await LevelRemote.Current.WaitReadyForFirstLevelAsync();` |
| Sau khi màn loading đầu xong | `LevelRemote.Current.StartBootSync(currentLevel);` |
| Trước mỗi chỗ vào level (chơi, level kế, chơi lại) | `EnsureReadyAsync`, xem mẫu dưới |
| Chỗ đọc dữ liệu level | `LoadLevelTextAsync`, xem mẫu dưới |
| Khi về Home | `LevelRemote.Current.CheckForUpdate(false);` |

Trước khi vào level:

```csharp
bool ready = await LevelRemote.Current.EnsureReadyAsync(level, sourceLevel, true, null);
if (!ready)
{
    // Báo người chơi kiểm tra mạng. Không vào level, không trừ tim.
    return;
}
```

Chỗ đọc dữ liệu level:

```csharp
LevelRemoteText remote = await LevelRemote.Current.LoadLevelTextAsync(level, sourceLevel);
LevelData data = remote.HasText ? Decode(remote.Text) : null;
if (data == null) data = LoadBakedLevel(level);

LevelRemote.Current.PrefetchUpcoming(level);
```

`sourceLevel` là số của file level thật sự được chơi. Nó chỉ khác `level` khi game cho level cao mượn nội dung
của level cũ; không có cơ chế đó thì truyền hai số giống nhau.

Tham số cuối của `EnsureReadyAsync` nhận một `Action<LevelRemotePhase>` nếu muốn hiện "đang chờ" hoặc "đang tải"
trên UI.

## Cấu hình

Mở `Tools > Level CDN > Open Window`.

1. Bấm **Tạo LevelCdnSettings**. Asset nằm ở `Assets/Resources/LevelCdnSettings.asset` và commit được.
2. Điền phần **Cấu hình kết nối**:

   | Ô | Ý nghĩa |
   |---|---|
   | Host CDN | Địa chỉ công khai của kho, ví dụ `https://cdn.example.com` |
   | Prefix game | Thư mục riêng của game trên kho. Mỗi game một prefix khác nhau |
   | Level đầu chỉ dùng bản bake | Mặc định 2 |
   | Loại kho | Cloudflare R2 hoặc S3 tương thích |
   | Bucket | Tên bucket |
   | rclone remote | Tên cấu hình rclone trên máy, ví dụ `r2levels` |
   | S3 endpoint, S3 region | Chỉ khi chọn S3 tương thích |
   | Thư mục level | Thư mục chứa các file `Level_{số}` |
   | Thư mục level test | Tuỳ chọn, xem mục Bộ level test |

3. Mở phần **Khoá truy cập kho**, nhập Account ID (chỉ R2), Access Key ID, Secret Access Key rồi bấm
   **Lưu khoá vào rclone**. Bấm **Test kết nối bucket** để kiểm tra.

Khoá chỉ được ghi vào `rclone.conf` của máy. Nó không vào project, không vào git, và form tự xoá sau khi lưu.
Mỗi máy build nhập một lần cho mỗi rclone remote. Nhiều game dùng chung Host, Bucket và rclone remote thì không
phải nhập lại khoá.

Khi chưa có asset `LevelCdnSettings`, hoặc chưa điền Host và Prefix, module không đăng ký và game chơi level bake.

## Đẩy level lên server

Chọn build profile Cheat hoặc Release, target Android hoặc iOS, rồi trong cửa sổ tool:

1. **Setup**: đánh dấu mọi file level 1..max. Báo lỗi nếu thiếu file hoặc có file không đọc được.
2. **Build Levels**: đóng gói vào `ServerData/{Android|iOS}/`.
3. **Upload lên kho**.

Nút **Build Levels + Upload** làm bước 2 và 3 liền nhau. Level mới tới tay người chơi ở lần mở app hoặc lần về
Home kế tiếp, trên mọi bản app đang phát hành.

File trên kho nằm ở `{bucket}/{prefix}/{Cheat|Release}/{Android|iOS}/`. Mỗi tổ hợp bản và nền tảng phải build và
upload riêng.

Build Levels đổi tạm cài đặt Addressables của game rồi trả lại. Nếu Unity tắt giữa chừng, cửa sổ báo đỏ kèm nút
**Restore về trạng thái của app**; bấm nó trước khi build app hay commit.

Thêm `/ServerData` vào `.gitignore`.

## Dọn file cũ trên server

Upload chỉ thêm file, không xoá. Mở phần **Dọn file cũ trên CDN**, bấm **Quét file cũ** rồi **Xoá**. Tool chỉ xoá
file không còn dùng và cũ hơn số ngày ân hạn (mặc định 7), và chỉ khi bản build trên máy đúng là bản đang chạy
trên server.

## Bộ level test

Đặt file vào `{Thư mục level test}/{TênBộ}/Level_{số}`. Chúng được build và upload cùng level gốc. Game bật một bộ
bằng cách trả tên bộ ở `ILevelHost.RemoteTestVersion` (thường đọc từ Remote Config), và trả
`IsRemoteConfigLoaded = false` cho tới khi Remote Config nạp xong. Level nào bộ test không có thì dùng level gốc.

## Thử trong Editor

Mặc định Play mode trong Editor chơi level bake, module đứng ngoài. Tick **Editor play mode nạp catalog CDN**
trong cửa sổ tool để thử đúng đường tải từ server.

Test nằm ở Test Runner, EditMode, assembly `Abi.LevelCdn.Tests`.

`Tools > Level CDN > Log Status` in trạng thái hiện tại ra Console.

## Giới hạn

- Số level tối đa do app quyết định (`BakedMaxLevel`). Server không mở thêm được level vượt quá số đó.
- Mọi bản app dùng chung một danh mục level. Đổi định dạng file level theo cách bản app cũ không đọc được sẽ
  khiến bản cũ rơi về level bake.
- Chỉ hỗ trợ Android và iOS.

## Gỡ module

Xoá package `com.abi.levelcdn`. Game vẫn biên dịch và chơi level bake. Trong Addressables còn lại hai group
`Levels_Main`, `Levels_Test` và profile `Levels`; xoá tay nếu không dùng nữa. Giữ package
`com.abi.levelremote.contract` chừng nào code game còn gọi `LevelRemote`.
