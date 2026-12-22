# Level CDN

Module cho game Unity tải level từ server (Cloudflare R2, kho S3 tương thích, Unity Cloud Content Delivery, hoặc GitHub Releases) mà không cần ra bản app mới.
Gồm phần chạy trong game (tải, cache, chọn nguồn level) và tool trong Editor (build, upload, dọn kho).

Module là tuỳ chọn. Game chỉ nói chuyện với nó qua package `com.abi.levelremote.contract`; gỡ module ra thì game
vẫn biên dịch và chơi level bake như cũ.

## Cách hoạt động

- Mỗi level vẫn có bản bake trong app. Server giữ một bản sao của toàn bộ level, đóng gói 100 level một gói.
- Lúc mở app, màn loading đợi module tải xong các gói mới hoặc đã đổi, tối đa 5 giây. Quá giờ thì vào game, phần
  còn lại tải tiếp ở nền.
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
- Chỉ khi upload lên R2 / S3: máy build có [rclone](https://rclone.org). Cửa sổ tool có nút cài. CCD và GitHub Releases không cần cài gì thêm.

Game nào lệch khỏi các điều trên (level là prefab, tên file khác dạng) thì phải sửa module, không chỉ sửa phần gắn.

## Cài vào game

Cần cả hai package: `com.abi.levelremote.contract` và `com.abi.levelcdn`.

**Qua git** (nên dùng khi có nhiều game): thêm vào `Packages/manifest.json`

```json
"com.abi.levelremote.contract": "https://github.com/TuanVu21022003/LevelRemote.git?path=com.abi.levelremote.contract#v1.5.0",
"com.abi.levelcdn": "https://github.com/TuanVu21022003/LevelRemote.git?path=com.abi.levelcdn#v1.5.0"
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
| Trong màn loading lúc mở app, dù vào level hay vào Home | `await LevelRemote.Current.WaitReadyForFirstLevelAsync();` |
| Sau khi màn loading đầu xong | `LevelRemote.Current.StartBootSync(currentLevel);` |
| Trước mỗi chỗ vào level (chơi, level kế, chơi lại) | `EnsureReadyAsync`, xem mẫu dưới |
| Chỗ đọc dữ liệu level | `GetLevelText`, xem mẫu dưới |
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
LevelRemoteText remote = LevelRemote.Current.GetLevelText(level, sourceLevel);
LevelData data = remote.HasText ? Decode(remote.Text) : null;
if (data == null) data = LoadBakedLevel(level);

LevelRemote.Current.PrefetchUpcoming(level);
```

`GetLevelText` trả ngay: nó chỉ đọc gói đã tải về máy, không gọi mạng, nên gọi được ở bất kỳ đâu sau màn loading.
Bản cũ `LoadLevelTextAsync` (phải `await`) vẫn dùng được, kết quả như nhau.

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
   | Prefix game | Thư mục riêng của game trên kho. Mỗi game một prefix khác nhau |
   | Level đầu dùng bản bake | Level 1 tới số này luôn dùng bản bake. Mặc định 2 |
   | Nơi tải về | Game lấy level từ đâu lúc chạy: host công khai, Unity CCD, hoặc GitHub Releases |
   | Kho upload | Tool đẩy level lên đâu: Cloudflare R2, S3 tương thích, Unity CCD, hoặc GitHub Releases |
   | Thư mục level | Thư mục chứa các file `Level_{số}` |
   | Thư mục level test | Tuỳ chọn, xem mục Bộ level test |

   Chọn xong thì các ô riêng của nơi tải và của kho đó hiện ra bên dưới; xem hai mục kế tiếp.

3. Mở phần **Khoá truy cập kho**, nhập khoá, lưu, rồi bấm **Test kết nối bucket**.
4. Sau lần upload đầu, bấm **Thử tải về**: tool tải catalog qua đúng URL mà game dùng.

Khoá chỉ được ghi trên máy, không vào project, không vào git, và form tự xoá sau khi lưu.

Khi chưa có asset `LevelCdnSettings`, hoặc chưa điền Prefix và thông tin của nơi tải về, module không đăng ký và
game chơi level bake.

Muốn một bản build không lấy level từ server mà vẫn giữ cấu hình: tick **Tắt tải level từ server** rồi build. Giá trị
nằm trong asset nên đi theo bản build; tool build / upload vẫn dùng được khi ô này đang bật.

### Cloudflare R2 / S3

| Ô | Ý nghĩa |
|---|---|
| Host CDN (phần tải về) | Địa chỉ công khai của kho, ví dụ `https://cdn.example.com` |
| Bucket | Tên bucket |
| rclone remote | Tên cấu hình rclone trên máy, ví dụ `r2levels` |
| S3 endpoint, S3 region | Chỉ khi chọn S3 tương thích |

Khoá gồm Account ID (chỉ R2), Access Key ID, Secret Access Key, ghi vào `rclone.conf`. Mỗi máy build nhập một lần
cho mỗi rclone remote; nhiều game dùng chung bucket và remote thì không phải nhập lại.

### Unity Cloud Content Delivery (CCD)

Trên Unity Dashboard:

1. Bật Cloud Content Delivery, tạo một bucket và để **public**. Bucket private cần token nên game không tải được, và
   tạo xong thì không đổi lại được.
2. Vào Administration > Service accounts, tạo một key và gán hai role: role organization
   **Cloud Content Delivery API Public Editor** (nhóm LiveOps) và role project **Unity Environments Viewer** (nhóm
   Admin).

Trong cửa sổ tool, chọn CCD cho cả **Nơi tải về** và **Kho upload**:

| Ô | Ý nghĩa |
|---|---|
| Project ID | GUID của project. Nút **Lấy từ project** điền sẵn nếu project đã liên kết Unity Services |
| Environment | Tên environment, mặc định `production` |
| Bucket ID | GUID của bucket, không phải tên |
| Badge | Release mà game đọc, mặc định `latest` |

Khoá gồm Key ID và Secret key, ghi ở `%APPDATA%/LevelCdn/ccd_credentials.json` dạng văn bản thường, mỗi Project ID
một khoá. Máy CI có thể dùng biến môi trường `UGS_CLI_SERVICE_KEY_ID` và `UGS_CLI_SERVICE_SECRET_KEY` thay cho file.

Mỗi lần upload đẩy file mới hoặc đã đổi, tạo một release, rồi gắn badge. Upload đứt giữa chừng thì người chơi vẫn
ở release cũ; bấm upload lại là đẩy nốt. Badge có thể mất vài phút mới áp dụng.

- Release chụp cả bucket. Badge `latest` luôn là release mới nhất, nên hai người upload cùng lúc lên một bucket
  thì release của người này có thể chứa file dở dang của người kia. Upload lần lượt.
- Addressables đặt tên cache catalog theo URL đã bỏ phần sau dấu `?`, nên Cheat và Release cùng bucket, cùng badge
  dùng chung một tên cache. Có mạng thì tự sửa; chỉ khi cài đè bản này lên bản kia rồi mở lúc mất mạng mới có thể
  đọc nhầm. Cần tránh hẳn thì dùng bucket hoặc badge riêng.

### GitHub Releases

Miễn phí, không cần thẻ. Hợp với lúc phát triển và game ít người chơi: GitHub không phải CDN cho game và không cam kết
gì cho kiểu dùng này.

1. Tạo một repo **public** chỉ để chứa level, có sẵn ít nhất một file (tick **Add a README file**). Ai cũng tải được
   file trong repo public, nên đừng dùng repo code game.
2. Tạo fine-grained token (Settings > Developer settings > Personal access tokens): chọn **Only select repositories**
   là repo đó, và quyền **Contents: Read and write**. Token hết hạn thì tạo lại rồi nhập lại.
3. Trong cửa sổ tool, chọn GitHub Releases cho cả **Nơi tải về** và **Kho upload**, điền **Repository** dạng
   `chủ/tên-repo` hoặc dán link repo.

Token ghi ở `%APPDATA%/LevelCdn/github_tokens.json` dạng văn bản thường, mỗi repo một token. Máy CI có thể dùng biến môi
trường `LEVELCDN_GITHUB_TOKEN` thay cho file.

- Mỗi bản và nền tảng là một release, tag `{prefix}-{Cheat|Release}-{Android|iOS}`. Đừng sửa tay các release này.
- Prefix game và tên bộ level test chỉ gồm chữ không dấu, số, `_`, `-`.
- GitHub không cho ghi đè, nên khi thay catalog có một khoảnh khắc file không tồn tại. Ai mở app đúng lúc đó chơi bản
  đã cache hoặc bản bake. Upload đứt giữa chừng thì bấm upload lại ngay.
- Mỗi release tối đa 1000 file. Gần đầy thì tool báo và yêu cầu dọn file cũ.
- Không bật **release immutability** cho repo này.

### Đổi kho

- URL tải được ghi cứng vào catalog lúc build. Đổi nơi tải về thì phải **Build Levels** lại; tool chặn upload nếu
  quên.
- App đã phát hành vẫn đọc nơi tải cũ. Còn người chơi bản cũ thì còn phải upload lên kho cũ.
- Cửa sổ cảnh báo khi kho upload và nơi tải về không khớp nhau. Lệch chỉ đúng trong lúc chuyển kho.

## Đẩy level lên server

Chọn build profile Cheat hoặc Release, target Android hoặc iOS, rồi trong cửa sổ tool:

1. **Setup**: đánh dấu mọi file level 1..max. Báo lỗi nếu thiếu file hoặc có file không đọc được.
2. **Build Levels**: đóng gói vào `ServerData/{Android|iOS}/`.
3. **Upload lên kho**.

Nút **Build Levels + Upload** làm bước 2 và 3 liền nhau. Level mới tới tay người chơi ở lần mở app hoặc lần về
Home kế tiếp, trên mọi bản app đang phát hành.

File trên kho nằm ở `{prefix}/{Cheat|Release}/{Android|iOS}/`. Mỗi tổ hợp bản và nền tảng phải build và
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

## Thêm một loại kho

Không phải sửa code có sẵn. Viết trong một asmdef Editor tham chiếu `Abi.LevelCdn` và `Abi.LevelCdn.Editor`:

1. Một class cài `ILevelStorage`, có constructor public không tham số. Cửa sổ tự tìm thấy và liệt kê.
2. Một class cài `ILevelStorageGui` cùng `StorageId`, để vẽ ô cấu hình và form khoá.

Kho đọc được qua một địa chỉ công khai thì trả `DownloadSourceId = HostDownloadSource.SourceId` là đủ. Nếu URL tải
có dạng riêng, viết thêm một `ILevelDownloadSource` ở phía runtime (kèm `ILevelDownloadSourceGui` ở Editor) rồi gọi
`LevelDownloadSources.Register` ở `SubsystemRegistration` cho game và `[InitializeOnLoadMethod]` cho Editor.

`Id` được lưu trong `LevelCdnSettings`, nên đã dùng thì không đổi.

## Nâng từ 1.0

Asset `LevelCdnSettings` cũ dùng tiếp được: tải về từ host, upload lên đúng loại kho đã chọn. Phải bấm
**Build Levels** một lần trước khi upload, vì bản build cũ chưa ghi nơi tải về.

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
