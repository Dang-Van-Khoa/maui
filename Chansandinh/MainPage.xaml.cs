using Newtonsoft.Json;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace Chansandinh;

//dotnet publish -f net8.0-windows10.0.19041.0 -c Release -r win-x64 --self-contained true `
// -p:PublishSingleFile=true `
// -p:IncludeAllContentForSelfExtract=true `
// -p:AssemblyName=ChanSanDinh `
// -p:AssemblyTitle="ChanSanDinh" `
// -p:Product="ChanSanDinh" `
// -p:Description="Game Chắn Sân Đình" `
// -p:Company="OHZE"

public partial class MainPage : ContentPage
{
    string gameExePath;
    string gameAppPath;
    List<StandAloneInfo> filesToDownload = new();
    string baseUrl = "";
    BuildStandalone build = new();
    BuildStandalone oldManifest = new();
    string configUrl = "https://avt.chansdonline.com/chanunity/standalone/config/MacosConfigData.json";
    static string manifestFilename = "manifest.json";
    static string persistentPath = Path.Combine(FileSystem.AppDataDirectory, "ChanSanDinh"); //Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChanSanDinh");  //Path.Combine(FileSystem.AppDataDirectory, "ChanSanDinh");
    string localManifestPath = Path.Combine(persistentPath, manifestFilename);
    List<string> failedDownloads = new();

    public MainPage()
    {
        InitializeComponent();
        Shell.SetNavBarIsVisible(this, false);
        gameExePath = Path.Combine(persistentPath, "chansd", "chansd.exe");
        gameAppPath = Path.Combine(persistentPath, "chansd", "chansd.app");
        CheckVersion();
    }

    private async void CheckVersion()
    {
        SetBtnPlayState("Đang kiểm\ntra bản cập nhật...", "btn_loading.png", false);

        var config = await Updater.RetryDownload<StandaloneConfig>(configUrl);
        if (config == null || config.url.Count == 0)
        {
            await DisplayAlert("Lỗi", "Không thể tải config.", "OK");
            SetBtnPlayState("Lỗi cập nhật", "btn_loading.png", true);
            return;
        }

        var rnd = new Random();
        string selectedUrl = config.url[rnd.Next(config.url.Count)];
        baseUrl = $"{selectedUrl}/{config.version}/";
        string manifestUrl = baseUrl + manifestFilename;

        build = await Updater.RetryDownload<BuildStandalone>(manifestUrl);
        if (build == null || build.standaloneInfo.Count == 0)
        {
            await DisplayAlert("Lỗi", "Không thể tải manifest.", "OK");
            SetBtnPlayState("Lỗi manifest", "btn_loading.png", true);
            return;
        }

        if (File.Exists(localManifestPath))
        {
            oldManifest = JsonConvert.DeserializeObject<BuildStandalone>(File.ReadAllText(localManifestPath));
        }

        //filesToDownload = build.standaloneInfo.Where(f => f.IsNeedDownload(persistentPath)).ToList();
        var list = new List<StandAloneInfo>();
        foreach (var f in build.standaloneInfo)
        {
            var oldFile = oldManifest.standaloneInfo.Find(s => s.savePath == f.savePath);
            if (f.IsNeedDownload(oldFile?.len ?? 0, oldFile?.hash ?? "", persistentPath))
                list.Add(f);
        }
        filesToDownload = list;

        if (filesToDownload.Count > 0)
        {
            DeleteAllFilesInPersistentPath();
            SetBtnPlayState("", "btn_Update.png", true);
            btnPlayChan.GestureRecognizers.Clear();
            var tap = new TapGestureRecognizer();
            tap.Tapped += OnBtnPlayChanTapped;
            btnPlayChan.GestureRecognizers.Add(tap);
        }
        else
        {
            AddListenerClickPlayGame();
        }
    }
    private void DeleteAllFilesInPersistentPath()
    {
        if (!Directory.Exists(persistentPath))
        {
            return; // Thư mục không tồn tại
        }

        try
        {
            var files = Directory.GetFiles(persistentPath);
            foreach (var file in files)
            {
                File.Delete(file);
            }
            foreach (var dir in Directory.GetDirectories(persistentPath))
            {
                Directory.Delete(dir, true); // true để xóa đệ quy
            }
        }
        catch (Exception ex)
        {
            // Xử lý lỗi nếu cần
            DisplayAlert("Lỗi", $"Lỗi khi xóa file: {ex.Message}", "OK");
        }
    }
    void AddListenerClickPlayGame()
    {
        RemoveQuarantineFlag(gameAppPath);
        SetBtnPlayState("", "btn_Play.png", true);
        btnPlayChan.GestureRecognizers.Clear();
        var tap = new TapGestureRecognizer();
        tap.Tapped += (s, e) => StartGame();
        btnPlayChan.GestureRecognizers.Add(tap);
    }

    void SetBtnPlayState(string text, string imageSource, bool enableTap)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            imgPlayChan.Source = imageSource;

            // Nếu btnPlayChan là Image, không có thuộc tính IsEnabled, nên set ở container cha (BtnPlayGrid)
            btnPlayChan.IsEnabled = enableTap;

            // Cập nhật Label nằm trong BtnPlayGrid (giả sử là con thứ 2)
            if (btnPlayChan.Children.OfType<Label>().FirstOrDefault() is Label label)
            {
                label.Text = text;
            }
        });
    }

    private void OnBtnPlayChanTapped(object sender, EventArgs e)
    {
        if (filesToDownload != null && filesToDownload.Count > 0)
        {
            StartUpdate();
        }
        else
        {
            StartGame();
        }
    }
    private async void StartUpdate()
    {
        long totalBytes = filesToDownload.Sum(f => f.len);
        double totalMB = totalBytes / (1024.0 * 1024.0);
        SetBtnPlayState($"Đang tải...\n0 MB / {totalMB:F1} MB", "btn_loading.png", true);
        var result = await Updater.StartUpdate(filesToDownload, baseUrl, persistentPath, btnPlayChan, totalMB);
        if (result.success)
        {
            SetBtnPlayState($"Đang cài đặt\nbản vá...", "btn_loading.png", true);
            File.WriteAllText(localManifestPath, JsonConvert.SerializeObject(build, Newtonsoft.Json.Formatting.Indented));
            ExtractZip(Path.Combine(persistentPath, "chansd", "chansd.zip"), AddListenerClickPlayGame);
        }
        else
        {
            bool retry = await DisplayAlert("Tải lỗi", "Một số file tải lỗi. Bạn có muốn thử lại?", "Có", "Không");
            if (retry) StartUpdate();
        }
    }

    void ExtractZip(string pathZip, Action playNow)
    {
        if (!File.Exists(pathZip))
        {
            DisplayAlert("Lỗi", "File zip không tồn tại: " + pathZip, "OK");
            return;
        }

        string pathExtractTo = Path.GetDirectoryName(pathZip);
        // Tạo thư mục đích nếu chưa có
        if (!Directory.Exists(pathExtractTo))
            Directory.CreateDirectory(pathExtractTo);

        using (ZipArchive archive = ZipFile.OpenRead(pathZip))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string fullPath = Path.Combine(pathExtractTo, entry.FullName);

                // Nếu là thư mục, tạo nó
                if (string.IsNullOrEmpty(entry.Name))
                {
                    Directory.CreateDirectory(fullPath);
                    continue;
                }

                // Đảm bảo thư mục chứa file tồn tại
                string directory = Path.GetDirectoryName(fullPath);
                if (!Directory.Exists(directory))
                    Directory.CreateDirectory(directory);

                // Ghi đè file nếu đã tồn tại
                entry.ExtractToFile(fullPath, overwrite: true);
            }
        }

        playNow?.Invoke();
        //DisplayAlert("Lỗi", "Giải nén hoàn tất.", "OK");
    }
    async void StartGame()
    {
#if WINDOWS
        if (File.Exists(gameExePath))
        {
            var exeName = Path.GetFileNameWithoutExtension(gameExePath);
            if (Process.GetProcessesByName(exeName).Length > 0)
            {
                DisplayAlert("Thông báo", "Game đang chạy.", "OK");
                return;
            }
            Process.Start(new ProcessStartInfo(gameExePath) { UseShellExecute = true });
        }
        else
        {
            DisplayAlert("Lỗi", "Không tìm thấy file game.", "OK");
        }
#elif MACCATALYST || MACOS
        if (!Directory.Exists(gameAppPath))
        {
            DisplayAlert("Lỗi", "Không tìm thấy file game (.app).", "OK");
            return;
        }
        RemoveQuarantineFlag(gameAppPath);
        try
        {
            bool stillHas = MacInterop.HasQuarantine(gameAppPath, out string err);
            if (stillHas)
            {
                DisplayAlert("Lỗi", "⚠️ Vẫn còn quarantine sau khi gỡ. Vui lòng dán lệnh sau vào Terminal:\n\n" +
                                    $"xattr -r -d com.apple.quarantine \"{gameAppPath}\"",
                                                           "OK");
                return;
            }

            // 3. Mở game
            try
            {
                MacInterop.OpenApp(gameAppPath);
            }
            catch (Exception ex)
            {
                DisplayAlert("Lỗi", $"Không thể mở game:\n{ex.Message}", "OK");
            }
        }
        catch (Exception ex)
        {
            DisplayAlert("Lỗi không xác định", ex.Message, "OK");
        }
#endif
    }

    void RemoveQuarantineFlag(string appPath)
    {
#if MACCATALYST || MACOS
        // 1. Kiểm tra cờ quarantine
        bool hasQuarantine = true;
        string errorMsg;

        try
        {
            hasQuarantine = MacInterop.HasQuarantine(gameAppPath, out errorMsg);
        }
        catch (Exception ex)
        {
            DisplayAlert("Lỗi", $"❌ Lỗi bất ngờ khi kiểm tra quarantine:\n{ex.Message}", "OK");
            return;
        }
            
        if (!string.IsNullOrEmpty(errorMsg))
        {
            DisplayAlert("Lỗi", errorMsg, "OK");
            return;
        }

        // 2. Gỡ cờ nếu có
        if (hasQuarantine)
        {
            string removeError = null;
            try
            {
                removeError = MacInterop.RemoveQuarantine(gameAppPath);
            }
            catch (Exception ex)
            {
                DisplayAlert("Lỗi", $"Không thể gỡ cờ quarantine:\n{ex.Message}", "OK");
                return;
            }

            if (!string.IsNullOrEmpty(removeError))
            {
                DisplayAlert("Lỗi", removeError, "OK");
                return;
            }
        }
#endif
    }
}

    public static class Updater
{
    public static async Task<T> RetryDownload<T>(string url, int maxRetries = 3)
    {
        using var httpClient = new HttpClient();

        for (int i = 0; i < maxRetries; i++)
        {
            try
            {
                var response = await httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode(); // Ném lỗi nếu không thành công (4xx, 5xx)

                string json = await response.Content.ReadAsStringAsync();
                return JsonConvert.DeserializeObject<T>(json);
            }
            catch
            {
                await Task.Delay(1000); // Đợi 1 giây trước khi thử lại
            }
        }

        return default;
    }


    public static async Task<(bool success, List<string> failed)> StartUpdate(
        List<StandAloneInfo> filesToDownload,
        string baseUrl,
        string persistentPath,
        Grid btnGrid, double totalMB)
    {
        List<string> failedDownloads = new();
        long downloaded = 0;

        foreach (var file in filesToDownload)
        {
            string fileName = file.savePath.Replace("\\", "/");
            string fullPath = Path.Combine(persistentPath, fileName);
            string url = baseUrl + Path.GetFileName(fileName);
            string dir = Path.GetDirectoryName(fullPath);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            bool success = await DownloadFileWithProgress(url, fullPath, file.len, (downloadedFile) =>
            {
                long currentTotal = downloaded + downloadedFile;
                double currentMB = currentTotal / (1024.0 * 1024.0);

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (btnGrid.Children[1] is Label label)
                        label.Text = $"Đang tải...\n{currentMB:F1} MB / {totalMB:F1} MB";
                });
            });

            if (!success)
            {
                failedDownloads.Add(fileName);
            }
            else
            {
                downloaded += file.len;
            }
        }

        return (failedDownloads.Count == 0, failedDownloads);
    }

    private static async Task<bool> DownloadFileWithProgress(string url, string fullPath, long expectedLength, Action<long> onProgress)
    {
        try
        {
            using var httpClient = new HttpClient();
            using var response = await httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);

            if (!response.IsSuccessStatusCode)
                return false;

            using var stream = await response.Content.ReadAsStreamAsync();
            using var fs = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None);

            long downloaded = 0;
            byte[] buffer = new byte[8192];
            int bytesRead;
            while ((bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                await fs.WriteAsync(buffer, 0, bytesRead);
                downloaded += bytesRead;
                onProgress?.Invoke(downloaded);
            }

            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error: {ex.Message}");
            return false;
        }
    }

}

// WindowInfo.cs
public class StandAloneInfo
{
    public string savePath { get; set; }
    public long len { get; set; }
    public string hash { get; set; }

    // public bool IsNeedDownload(string rootPath)
    // {
    //     string path = Path.Combine(rootPath, savePath.Replace("\\", "/"));
    //     if (!File.Exists(path)) return true;

    //     using var fs = File.OpenRead(path);
    //     return fs.Length != len || GetCRC32Hash(fs) != hash;
    // }

    private static readonly CRC32 crc32 = new CRC32();
    public static string GetCRC32Hash(Stream input)
    {
        var data = crc32.ComputeHash(input);
        return ToHash(data);
    }

    static string ToHash(byte[] data)
    {
        var sb = new StringBuilder();
        foreach (var t in data)
            sb.Append(t.ToString("x2"));
        return sb.ToString();
    }

    public bool IsNeedDownload(long l, string h, string rootPath)
    {
        string path = Path.Combine(rootPath, savePath.Replace("\\", "/"));
        if (!File.Exists(path)) return true;

        //using var fs = File.OpenRead(path);
        return l != len || h != hash;
    }
}

// BuildWin.cs
public class BuildStandalone
{
    public List<StandAloneInfo> standaloneInfo = new();
}

public class StandaloneConfig
{
    public string version { get; set; }
    public List<string> url { get; set; }
}

// CRC32.cs
public sealed class CRC32 : HashAlgorithm
{
    const UInt32 DefaultPolynomial = 0xedb88320u;
    const UInt32 DefaultSeed = 0xffffffffu;

    static UInt32[] _defaultTable;
    readonly UInt32 _seed;
    readonly UInt32[] _table;
    UInt32 _hash;

    public CRC32() : this(DefaultPolynomial, DefaultSeed) { }

    public CRC32(UInt32 polynomial, UInt32 seed)
    {
        if (!BitConverter.IsLittleEndian)
            throw new PlatformNotSupportedException("Not supported on Big Endian processors");

        _table = InitializeTable(polynomial);
        _seed = _hash = seed;
    }

    public override void Initialize() => _hash = _seed;

    protected override void HashCore(byte[] array, int ibStart, int cbSize)
    {
        _hash = CalculateHash(_table, _hash, array, ibStart, cbSize);
    }

    protected override byte[] HashFinal()
    {
        var hashBuffer = UInt32ToBigEndianBytes(~_hash);
        HashValue = hashBuffer;
        return hashBuffer;
    }

    public override int HashSize => 32;

    static UInt32[] InitializeTable(UInt32 polynomial)
    {
        if (polynomial == DefaultPolynomial && _defaultTable != null)
            return _defaultTable;

        var createTable = new UInt32[256];
        for (var i = 0; i < 256; i++)
        {
            var entry = (UInt32)i;
            for (var j = 0; j < 8; j++)
                entry = (entry & 1) == 1 ? (entry >> 1) ^ polynomial : entry >> 1;
            createTable[i] = entry;
        }

        if (polynomial == DefaultPolynomial)
            _defaultTable = createTable;

        return createTable;
    }

    static UInt32 CalculateHash(UInt32[] table, UInt32 seed, IList<byte> buffer, int start, int size)
    {
        var hash = seed;
        for (var i = start; i < start + size; i++)
            hash = (hash >> 8) ^ table[buffer[i] ^ hash & 0xff];
        return hash;
    }

    static byte[] UInt32ToBigEndianBytes(UInt32 uint32)
    {
        var result = BitConverter.GetBytes(uint32);
        if (BitConverter.IsLittleEndian)
            Array.Reverse(result);
        return result;
    }
}

public static class MacInterop
{
    [DllImport("/usr/lib/libc.dylib", SetLastError = true)]
    static extern long listxattr(string path, byte[] namebuf, ulong size, int options);

    [DllImport("/usr/lib/libc.dylib", SetLastError = true)]
    static extern long getxattr(string path, string name, byte[] value, ulong size, int position, int options);

    [DllImport("/usr/lib/libc.dylib", SetLastError = true)]
    static extern int posix_spawn(ref int pid, string path,
        IntPtr fileActions, IntPtr attrp,
        string[] argv, IntPtr envp);
    [DllImport("/usr/lib/libc.dylib", SetLastError = true)]
    private static extern int waitpid(int pid, out int status, int options);

    public static bool HasQuarantine(string appPath, out string errorMessage)
    {
        errorMessage = null;

        try
        {
            byte[] buffer = new byte[4096];
            long size = listxattr(appPath, buffer, (ulong)buffer.Length, 0);
            if (size <= 0) return false;

            int index = 0;
            while (index < size)
            {
                int len = Array.IndexOf<byte>(buffer, 0, index) - index;
                if (len <= 0) break;

                string attrName = Encoding.UTF8.GetString(buffer, index, len);
                if (attrName == "com.apple.quarantine")
                    return true;

                index += len + 1;
            }

            return false;
        }
        catch (Exception ex)
        {
            errorMessage = $"❌ Lỗi khi kiểm tra quarantine:\n{ex.Message}";
            return false;
        }
    }


    public static string RemoveQuarantine(string appPath)
    {
        try
        {
            int pid = 0;

            // Dùng xattr -r để xóa quarantine đệ quy toàn bộ app
            string script = $"xattr -r -d com.apple.quarantine \"{appPath}\" || true";
            string[] args = new[] { "-c", script, null };

            int result = posix_spawn(ref pid, "/bin/bash", IntPtr.Zero, IntPtr.Zero, args, IntPtr.Zero);
            if (result != 0)
                return $"❌ posix_spawn (bash) thất bại với mã lỗi: {result}";

            int status;
            int wait = waitpid(pid, out status, 0);
            if (wait == -1)
                return $"❌ waitpid thất bại, không đợi được process (pid = {pid})";

            Console.WriteLine($"✅ Gỡ quarantine hoàn tất, pid = {pid}, status = {status}");
            return null;
        }
        catch (Exception ex)
        {
            return $"❌ Exception khi gọi RemoveQuarantine (bash): {ex.Message}";
        }
    }

    public static string RemoveQuarantineViaTerminal(string appPath)
    {
        try
        {
            string appleScript = $"""
        tell application "Terminal"
            activate
            do script "xattr -r -d com.apple.quarantine '{appPath}'"
        end tell
        """;

            string scriptPath = Path.Combine(Path.GetTempPath(), "remove_quarantine.scpt");
            File.WriteAllText(scriptPath, appleScript);

            int pid = 0;
            string[] args = new[] { scriptPath, null };

            int result = posix_spawn(ref pid, "/usr/bin/osascript", IntPtr.Zero, IntPtr.Zero, args, IntPtr.Zero);
            if (result != 0)
                return $"❌ posix_spawn (osascript) thất bại với mã lỗi: {result}";

            int status;
            int wait = waitpid(pid, out status, 0);
            if (wait == -1)
                return $"❌ waitpid thất bại, không đợi được process (pid = {pid})";

            Console.WriteLine($"✅ Đã mở Terminal và chạy lệnh gỡ quarantine (pid = {pid})");
            return null;
        }
        catch (Exception ex)
        {
            return $"❌ Exception khi gọi RemoveQuarantineViaTerminal: {ex.Message}";
        }
    }

    public static void OpenApp(string appPath)
    {
        int pid = 0;
        string[] args = new[] { "open", appPath, null };
        posix_spawn(ref pid, "/usr/bin/open", IntPtr.Zero, IntPtr.Zero, args, IntPtr.Zero);
    }
}