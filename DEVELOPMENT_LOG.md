# PixelDock — Nhật ký phát triển

Ứng dụng Windows (WPF, .NET 8) để import ảnh từ thư mục/thẻ nhớ vào thư viện ảnh có tổ chức theo máy ảnh/ngày, kèm công cụ duyệt, xóa, xoay ảnh. Tài liệu này ghi lại toàn bộ quá trình xây dựng qua phiên làm việc với Claude, để người tiếp theo (kể cả chính bạn dùng VS Code) nắm được bối cảnh mà không cần đọc lại lịch sử chat.

## 1. Yêu cầu ban đầu

> Tạo phần mềm Windows giúp import ảnh từ 1 folder chỉ định hoặc từ thẻ nhớ vào vị trí cố định trên ổ đĩa, phân loại theo máy ảnh (Nikon D810, Canon 6D).

Từ đó phát triển dần thành một ứng dụng quản lý thư viện ảnh đầy đủ qua nhiều vòng yêu cầu.

## 2. Kiến trúc hiện tại

- **Nền tảng**: C# / WPF, `.NET 8` (`net8.0-windows`), có bật `UseWindowsForms` (dùng `FolderBrowserDialog` và `Microsoft.VisualBasic.FileIO` để xóa vào Thùng rác).
- **Thư viện ngoài**: `MetadataExtractor` (đọc EXIF, kể cả RAW). Không dùng NuGet nào khác.
- **Cấu hình người dùng**: lưu tại `%AppData%\PixelDock\settings.json` (một file JSON duy nhất, ghi đè toàn bộ mỗi lần `Save()`).

### Cửa sổ và màn hình (thiết kế lại 12/2026, "Phương án chốt")

Giao diện theo bản thiết kế trên Design canvas: khung "Trạm nạp" (thanh điều hướng trái 248px) + thư viện dạng lưới + nền xám. Token màu/chữ/icon nằm trong `App.xaml`.

| File | Vai trò |
|---|---|
| `MainWindow.xaml(.cs)` | **Khung (shell)**: thanh trái gồm Nạp ảnh (badge thẻ mới, % đang import, Ctrl+I), Thư viện (cây thư viện nhóm theo máy ảnh, mới import ở trên), Chờ xóa (số ảnh), thư mục lưu + dung lượng trống, Cài đặt. Vùng phải chứa 4 màn (UserControl trong `Views/`). Các màn **luôn sống** (chỉ ẩn/hiện) → import vẫn chạy khi chuyển sang xem thư viện. Đóng app khi đang import → hỏi xác nhận, dừng rồi mới thoát. |
| `Views/IngestView` | **Nạp ảnh**: thẻ nguồn (tự nhận thẻ mới cắm, poll 2s, badge "Vừa cắm"), chọn thư mục; "Sắp xếp theo" (4 kiểu dựng sẵn + Tự tạo… với khối kéo-thả); cây **"Ảnh sẽ nằm ở đây"** xem trước thật (số file mới/đã có/đổi tên mỗi thư mục, dung lượng cần so với ổ trống); nút Import N tệp. Khi chạy: số đã xử lý, byte, thời gian còn lại, file đang chép, 5 chỉ số, log. |
| `Views/LibraryView` | **Thư viện**: tên (nhấp đúp để đổi), lọc Tất cả/Thích/Sẽ xóa/Video, cỡ ô (ô tự giãn lấp đầy hàng), lưới ảnh, panel thông tin 300px (xem trước, Thích/Sẽ xóa, xoay, EXIF). |
| `Views/ReviewView` | **Chờ xóa**: gom ảnh đã đánh dấu theo thư mục, bỏ tick để giữ lại, xác nhận ngay trên trang (không dialog) → chuyển vào Thùng rác (kèm bản `Nén`). |
| `Views/SettingsView` | **Cài đặt**: thư mục lưu, mặc định khi import (cấu trúc, nén JPG 85/75/60), phím tắt (bấm ô rồi nhấn phím mới). |
| `PhotoPreviewWindow.xaml(.cs)` | Xem ảnh lớn: thanh trên (về Thư viện, tên, vị trí), Thích/Sẽ xóa/xoay/Thông số (I), nút trước/sau, zoom cuộn chuột, filmstrip. |

Đã xóa: `ImportWindow`, `ConfigWindow`, `DeleteReviewWindow` (thay bằng các màn trong `Views/`).
### Models (`Models/`)

- `PhotoItem` — 1 ảnh trong lưới/preview: đường dẫn, thumbnail, `IsLiked`, `IsMarkedForDelete` (đều `INotifyPropertyChanged`).
- `PhotoLibrary` — 1 thư viện trong sidebar: đường dẫn tương đối, tên tự sinh, tên hiển thị (sửa được), `MediaCount`, `GroupName`/`ShortName` (nhãn cây: nhóm theo máy ảnh, dòng con "dd/MM/yyyy · loại").
- `TemplateSegment` — 1 khối (token) hoặc đoạn chữ tự do trong path template kéo-thả.
- `LogEntry` — 1 dòng log import (Copied/Renamed/Skipped/Error).
- `PhotoState` — trạng thái Liked/MarkedForDelete lưu vĩnh viễn (key = đường dẫn tương đối so với thư mục gốc).
- `ExifField` — 1 dòng label/value hiển thị trong bảng EXIF.

### Services (`Services/`)

- `AppSettings` — toàn bộ cấu hình (đường dẫn nguồn/đích, path template, tên thư viện tùy chỉnh, phím tắt, `PhotoStates`). `Load()`/`Save()` đọc/ghi JSON.
- `PathTemplateResolver` — resolve template string (`{camera}\{năm}-{tháng}-{ngày}`...) thành đường dẫn thật, dùng `TemplateContext` (camera, ngày, loại RAW/JPG).
- `TemplateBuilderService` — chuyển đổi giữa chuỗi template và danh sách `TemplateSegment` (cho UI kéo-thả), validate ký tự.
- `LibraryNamingService` — đối chiếu path template hiện tại với cấu trúc thư mục thật để sinh câu mô tả tự nhiên ("Ảnh JPG chụp bằng D810 ngày..."), fallback về đường dẫn thô nếu không khớp.
- `LibraryDiscoveryService` — quét toàn bộ `DestinationRoot` tìm các thư mục lá chứa ảnh = danh sách thư viện.
- `PhotoImportService` — luồng import 3 bước: `ReadSourceAsync` (đọc máy ảnh/ngày của từng file **một lần**), `BuildPlan` (chạy thử: mỗi thư mục đích có bao nhiêu file mới/đã có/đổi tên — dùng cho cây xem trước), `RunAsync` (dùng lại dữ liệu đã đọc, không đọc EXIF thẻ lần 2; chống trùng, copy, nén, ghi log).
- `ImportLogWriter` — ghi log import ra `<đích>\_ImportLogs\import_yyyyMMdd_HHmmss.log`.
- `PhotoViewerService` — quét ảnh trong 1 thư mục + decode thumbnail (đọc qua `MemoryStream`, xem mục Sự cố #2 bên dưới).
- `PhotoStateService` — đọc/ghi trạng thái Liked/MarkedForDelete vĩnh viễn, dọn entry của ảnh đã xóa.
- `ImageRotationService` — xoay pixel thật JPG/PNG/TIFF và ghi đè file gốc an toàn (file tạm tên GUID + `File.Replace`, tự thử lại khi bị khóa tạm thời, chặn xoay chồng lên nhau). **Không hỗ trợ RAW** (NEF/CR2/CR3/DNG) để tránh mất dữ liệu gốc.
- `ExifInfoService` — đọc EXIF (máy ảnh, ngày chụp, tốc độ màn trập, khẩu độ, ISO, tiêu cự) cho bảng thông tin.
- `JpgCompressionService` — xuất thêm bản JPG nén vào thư mục con `Nén` cạnh ảnh gốc (nén từ bản đã copy về ổ đích, không đọc lại thẻ). Thư mục `Nén` bị ẩn khỏi danh sách thư viện và lưới ảnh.
- `ShellThumbnailService` — lấy thumbnail từ cache thumbnail của Windows (`IShellItemImageFactory`), dùng cho **video** và **RAW** ở kích thước nhỏ. Lần đầu tốn ngang giải mã RAW, các lần sau chỉ ~25ms thay vì ~1.2s/ảnh.
- `MediaExtensions` — danh sách định dạng: `Images`, `RawImages`, `Videos` (`.mov .mp4 .m4v .avi .mts .m2ts`). **Ảnh và video tách riêng**: video được import/hiện trong lưới/xóa, nhưng không xoay, không mở trong màn xem ảnh lớn (click → mở bằng trình phát mặc định của Windows).
- `CameraNameResolver`, `RemovableDriveService` — tiện ích nhỏ (nhận diện tên máy ảnh từ EXIF, liệt kê ổ đĩa rời).
- `FileCopyService` — copy qua Win32 `CopyFileEx` có tiến trình theo byte và dừng giữa file.
- `Format` — định dạng số/dung lượng/thời lượng kiểu Việt Nam (`79,2 GB`), dòng "thư mục · X GB trống".
- `ImageOrientation` — đọc thẻ EXIF Orientation (274). Thumbnail/ảnh lớn xoay theo thẻ này; `ImageRotationService` cộng góc của thẻ vào khi xoay (file ghi ra không còn thẻ).

### Controls

- `Controls/TemplateSegmentTemplateSelector.cs` — chọn DataTemplate (khối màu vs ô nhập chữ) cho trình kéo-thả path template.
- `Controls/Icon.cs` — vẽ icon nét (bộ Lucide 24×24, geometry trong `App.xaml` với key `Icon.*`); màu mặc định theo `Foreground` kế thừa.
- `Controls/Converters.cs` — `GroupMediaCountConverter` (tổng số file của một nhóm máy ảnh trong cây thư viện).

## 3. Các tính năng chính đã làm, theo thứ tự yêu cầu

1. Import ảnh từ thư mục/thẻ nhớ vào thư mục cố định, phân loại theo máy ảnh.
2. Tùy biến cấu trúc thư mục lưu bằng path template dạng text (`{camera}`, `{năm}`...).
3. Nâng cấp path template thành giao diện **kéo-thả khối** + gõ chữ tự do, có validate và xem trước.
4. Thêm khối **Loại ảnh (RAW/JPG)** để tách/gộp RAW và JPG tùy ý.
5. **Check trùng khi import**: bỏ qua nếu cùng tên+dung lượng, đổi tên nếu trùng tên khác nội dung. **Ghi log đầy đủ** ra file + trong app.
6. Giao diện **xem ảnh dạng lưới**, chọn giữ/xóa, xóa qua Thùng rác Windows.
7. Xem ảnh cỡ lớn kèm **filmstrip** cuộn ngang, highlight ảnh đang xem.
8. Xác nhận **Raw Image Extension** của Windows đã cài sẵn (không cần cài thêm) để xem thumbnail RAW.
9. **Tái cấu trúc lớn**: màn hình chính trở thành trình duyệt thư viện (sidebar + grid + nút Import nhỏ ở đáy), tên thư viện tự sinh từ path template, sửa và lưu vĩnh viễn được.
10. Thu nhỏ nút Import, đặt gọn dưới sidebar trái.
11. **Lưu vĩnh viễn** trạng thái Thích/Đánh dấu xóa và tên thư viện tùy chỉnh (qua `AppSettings`).
12. Vùng click chuyển ảnh to hơn (30% mỗi bên, cao 100%), nút đóng dạng icon, zoom bằng cuộn chuột.
13. Phím tắt **D** (Thích) / **F** (Đánh dấu xóa) cấu hình được qua màn hình Config, hint phím tắt hiển thị, review + xác nhận 2 lần trước khi xóa thật.
14. Click 1 lần để mở ảnh (bỏ double-click); điều hướng bàn phím trong lưới (mũi tên/Space/Enter).
15. Checkbox xóa ẩn/hiện thông minh (chỉ hiện khi hover hoặc đã tick), nút Xóa gọn ở góc dưới-phải.
16. **Xoay ảnh** (ghi đè file gốc) + **xem EXIF** dạng overlay mờ, cả ở lưới ảnh lẫn màn xem lớn; phím tắt Ctrl+,/Ctrl+.
17. **Xuất thêm bản JPG nén** khi import (85/75/60%), lưu ở thư mục con `Nén`.
18. **Import video** (trước đây bị lọc bỏ âm thầm vì chỉ có danh sách đuôi ảnh). Video không có EXIF máy ảnh → lấy tên máy từ **ảnh cùng thư mục nguồn trên thẻ** (ảnh được xử lý trước video), ngày lấy theo ngày sửa file (máy quay ghi khi lưu video). Không có ảnh cùng thư mục → `Unknown Camera` + ghi chú trong log. Khối `{loai}` trả `Video` cho file video.
19. **Hiệu năng import**: quét nguồn chạy ở luồng nền (trước chạy trên UI thread → cửa sổ đơ ngay khi bấm Bắt đầu), bỏ qua thư mục không truy cập được (`System Volume Information`), hiển thị file đang xử lý + dung lượng. Màn chính quét thư viện ở luồng nền, dừng tải thumbnail của thư viện cũ khi chuyển thư viện.
20. **Thứ tự thư viện**: mới import nằm trên cùng. Thời điểm import được ghi vào `AppSettings.LibraryImportedAt` (key = đường dẫn tương đối, chỉ ghi cho thư viện có file mới copy/đổi tên); thư viện cũ chưa có bản ghi dùng ngày tạo thư mục. Sau khi import xong có file mới, màn chính tự chọn thư viện trên cùng.

21. **Nút Dừng import + tiến trình từng file**: copy qua `FileCopyService` (Win32 `CopyFileEx` — chính là API mà `File.Copy` dùng, giữ nguyên tốc độ/ngày giờ file) để có tiến trình theo byte và dừng được **giữa chừng 1 file**; file copy dở bị xóa (không để lại file thiếu, vì lần import sau sẽ coi là "trùng tên khác dung lượng" và tạo `_1`). Khi dừng, `RunAsync` trả kết quả `Cancelled = true` (không throw), các thư viện đã nhận file vẫn được đưa lên đầu, log ghi dòng "Đã dừng". File ≥ 32 MB hiện thanh tiến trình phụ (đã copy / tổng, tốc độ, thời gian còn lại). Đóng cửa sổ Import khi đang chạy → hỏi xác nhận, dừng rồi mới đóng (trước đây import vẫn chạy ngầm sau khi đóng cửa sổ).
22. **Thiết kế lại toàn bộ giao diện** theo "Phương án chốt" trên Design canvas (xem mục Cửa sổ và màn hình). Import trở thành một màn trong app (không còn dialog), có cây xem trước nơi ảnh sẽ nằm trước khi bấm Import. Một bản `AppSettings` duy nhất được chia sẻ cho mọi màn.
23. **Ảnh dọc hiện đúng chiều**: thumbnail và ảnh lớn đọc thẻ EXIF Orientation (trước đây ảnh dọc chụp từ máy hiện nằm ngang).

## 4. Sự cố đã gặp và cách xử lý (quan trọng nếu tiếp tục sửa code)

1. **`CS0104` ambiguous reference** (nhiều lần): do project bật cả `UseWPF` và `UseWindowsForms`, khiến `System.Windows`, `System.Windows.Forms`, và `System.Drawing` đều được **implicit using toàn project**. Hệ quả: `Application`, `MessageBox`, `Size`, `Brushes`, `Point`, `KeyEventArgs`... đều bị trùng tên giữa WPF và WinForms/GDI+.
   → **Quy tắc đã áp dụng xuyên suốt code**: luôn viết đầy đủ namespace cho các type dễ đụng độ, ví dụ `System.Windows.MessageBox`, `System.Windows.Media.Brushes`, `System.Windows.Input.KeyEventArgs`, `System.Windows.Point/Size`. Nếu thêm code mới có dùng các type này, **nhớ fully-qualify** để tránh lỗi build.
2. **Thiếu `using System.IO;`**: SDK WPF không tự thêm `System.IO` vào implicit usings (khác với SDK console/thường), dù `System.Linq` thì có. Nếu thêm file mới dùng `Path`/`File`/`Directory`, phải khai báo `using System.IO;` (cẩn thận đặt tên biến/using tránh đụng `MetadataExtractor.Directory` ở các file có `using MetadataExtractor;`).
3. **`BitmapImage.UriSource` giữ khóa file**: gây lỗi *"process cannot access the file"* khi xoay ảnh ghi đè. → Đã sửa: mọi nơi decode ảnh (`PhotoViewerService.TryLoadThumbnail`) đều đọc file vào `MemoryStream` rồi decode qua `StreamSource`, không bao giờ giữ handle vào file gốc.
4. **`StackOverflowException` (không handler nào bắt được)**: xảy ra khi thêm `DataTrigger` binding `RelativeSource AncestorType=ListBoxItem` (để hiện nút xoay khi ảnh "đang được chọn bằng bàn phím") trong `PhotoItemTemplate` của lưới ảnh. → Đã bỏ trigger này, chỉ giữ lại điều kiện hiện khi **hover chuột** (ổn định). Nếu muốn thêm lại hành vi "hiện khi chọn", cần thử cách khác (ví dụ code-behind thay vì RelativeSource binding) và test kỹ.
5. **Đua tranh file tạm khi xoay 2 lần liên tiếp**: `ImageRotationService` dùng tên file tạm cố định (`<file>.rotate.tmp`), nếu bấm xoay 2 lần nhanh sẽ đụng nhau. → Đã sửa: tên file tạm có GUID ngẫu nhiên, chặn xoay chồng lên nhau trên cùng 1 ảnh (`InProgressPaths`), và tự thử lại tối đa 5 lần (cách 200ms) khi gặp `IOException` — phòng trường hợp Windows Search Indexer/antivirus/OneDrive khóa file tạm thời.
6. **Bug thứ tự trong `App.xaml.cs`**: handler bắt lỗi toàn cục (`DispatcherUnhandledException`, `AppDomain.UnhandledException`) từng được gắn **sau** `base.OnStartup(e)` — mà chính lệnh đó mới tạo và mở `MainWindow`, nên lỗi trong constructor MainWindow không được bắt kịp. → Đã sửa: gắn handler **trước** khi gọi `base.OnStartup(e)`.
7. **`WrapPanel` trong `ListBox` không xuống dòng**: do `ListBox` mặc định `ScrollViewer.CanContentScroll="True"` → panel bên trong nhận chiều rộng "vô hạn" nên không wrap. → Phải đặt `ScrollViewer.CanContentScroll="False"` trên `ListBox` khi dùng `WrapPanel` làm `ItemsPanel`.
8. **Phím tắt Ctrl+,/Ctrl+. không phản hồi**: nghi do phần tử con "nuốt" sự kiện trước khi bubble lên. → Đổi từ `KeyDown` (bubble) sang `PreviewKeyDown` (tunnel) ở `PhotoPreviewWindow` (cấp Window) và ở lưới ảnh MainWindow (cấp `ListBox`, không đưa lên cấp Window để tránh xung đột phím Space/Enter với ô nhập tên thư viện hoặc nút khác).
9. **Đổi tên PhotoImporter → PixelDock**: đổi namespace C#, tên project/solution (`PixelDock.csproj`/`.sln`), thư mục project, `AssemblyName`, tiêu đề cửa sổ, icon, và repo GitHub. `AppSettings` cũ lưu tại `%AppData%\PhotoImporter\settings.json` — để không mất dữ liệu (thư viện đã đặt tên, ảnh đã Thích/đánh dấu xóa), `AppSettings.Load()` **fallback đọc file cũ** nếu chưa có file tại đường dẫn mới (`%AppData%\PixelDock\settings.json`); lần `Save()` đầu tiên sẽ ghi sang đường dẫn mới (không tự xóa file cũ).

10. **`MainWindow` ghi đè cài đặt do dialog lưu**: mỗi cửa sổ tự `AppSettings.Load()` một bản riêng, nên bản cũ có thể ghi đè bản mới. → Từ bản thiết kế lại: MainWindow load **một** `AppSettings` và truyền cho mọi màn qua `Initialize(settings)`; không màn nào tự `Load()` nữa.
11. **Style `TextBlock` toàn app ghi đè màu chữ trong nút**: style ngầm định cho `TextBlock` ở `App.xaml` áp cả vào `TextBlock` sinh ra bên trong template của Button → chữ nút Primary bị sai màu. → Đã bỏ style đó; `Foreground`/`FontFamily` đặt ở cấp Window/UserControl (style ngầm định cho `Window` không áp vào lớp con như `MainWindow`, nên mỗi cửa sổ tự đặt).
12. **Cây thư viện chọn mục nhưng lưới trống**: `CollectionViewSource` tự chọn mục đầu khi đổi nguồn nên `SelectionChanged` không bắn. → `IsSynchronizedWithCurrentItem="False"` và gọi `LibraryPage.ShowLibrary(...)` trực tiếp sau khi đặt lựa chọn.
13. **Trùng tên method với `x:Name`** (`CS0102`): method `ToggleLike` trùng phần tử `ToggleLike` trong XAML → đổi method thành `FlipLike`/`FlipExif`.

## 5. Hạn chế đã biết

- Xoay ảnh **chỉ áp dụng cho JPG/PNG/TIFF**; RAW (NEF/CR2/CR3/DNG) không xoay trực tiếp được (tránh hỏng file gốc) — bấm sẽ hiện thông báo.
- Thumbnail RAW phụ thuộc "Raw Image Extension" của Windows (đã xác nhận có sẵn trên máy hiện tại).
- Bảng EXIF dùng nền bán trong suốt (translucent), **không phải hiệu ứng Gaussian blur thật** — làm blur-behind thật trong WPF khá phức tạp/rủi ro nên đã chọn cách đơn giản hơn.
- Trạng thái Thích/Đánh dấu xóa lưu theo đường dẫn tương đối so với thư mục gốc; nếu đổi cấu trúc thư mục sau này (đổi path template), các entry cũ có thể không khớp lại được.
- Chưa hỗ trợ zoom kèm kéo (pan) trong màn xem ảnh lớn — chỉ zoom quanh tâm.
- Bấm Dừng khi đang **nén JPG** sẽ đợi nén xong ảnh hiện tại (1 ảnh, vài trăm ms) rồi mới dừng; chỉ bước copy là dừng được ngay giữa file.
- `AppSettings.Save()` ghi đè toàn bộ file mỗi lần gọi (an toàn vì chỉ có một bản dùng chung).
- Font thiết kế (Be Vietnam Pro, JetBrains Mono) **chưa nhúng vào app**: máy không cài sẽ dùng Segoe UI Variable / Cascadia Mono thay thế.
- Thẻ Orientation dạng lật gương (2/4/5/7) chỉ được xoay, không lật — máy ảnh thực tế không ghi các giá trị này.

## 6. Build & chạy

```bash
dotnet clean
dotnet build PixelDock.sln
```

Sau đó chạy bằng Visual Studio (F5, mở đúng `PixelDock.sln`) hoặc `dotnet run --project PixelDock`.

### Đóng gói bản chạy độc lập (portable exe)

`publish.ps1` (ở gốc repo) tạo bản self-contained, single-file cho win-x64 tại `.\publish\PixelDock.exe` — chạy được trên máy khác **không cần cài .NET runtime**. Chạy lại script này sau mỗi lần sửa code muốn phát hành.

### Đóng gói bộ cài Setup.exe (Inno Setup)

`build-installer.ps1` chạy `publish.ps1` rồi biên dịch `installer.iss` bằng Inno Setup (`ISCC.exe`) ra `.\installer-output\PixelDock-Setup-<version>.exe` — bộ cài đầy đủ có shortcut Start Menu/Desktop và trình gỡ cài đặt (Uninstall) trong Windows.

- Cần cài Inno Setup một lần: `winget install --id JRSoftware.InnoSetup -e`.
- Đổi version app: sửa `MyAppVersion` ở đầu `installer.iss`.
- **Lưu ý Smart App Control / SmartScreen**: `Setup.exe` xuất ra **chưa ký số** (không có code-signing certificate), nên Windows có thể cảnh báo "Windows protected your PC" (SmartScreen) hoặc bị Smart App Control chặn chạy trên máy có bật tính năng này. Đây là hành vi bình thường với app tự build không ký số, không phải lỗi — người dùng chọn "More info" → "Run anyway" để tiếp tục, hoặc tắt Smart App Control nếu máy đó có bật (Windows Security → App & browser control).

**Lưu ý khi gặp lỗi lạ / crash không rõ nguyên nhân**: luôn thử `dotnet clean` + xóa `bin/`, `obj/` trước khi kết luận là bug code — nhiều lần "lỗi" trong phiên này thực chất là do build cache cũ.

## 7. Gợi ý việc tiếp theo (nếu cần)

- Thêm pan (kéo) khi zoom ảnh lớn.
- Cân nhắc chuyển `AppSettings.PhotoStates` sang lưu theo từng thư viện thay vì 1 dictionary chung, nếu số lượng ảnh lớn dần theo thời gian.
- Nhúng font Be Vietnam Pro / JetBrains Mono vào app (Resource) để giống thiết kế trên mọi máy.
- Cân nhắc dùng blur thật (backdrop blur) cho bảng EXIF nếu muốn đúng hiệu ứng kính mờ.
