using Newtonsoft.Json;
using System.Diagnostics;
using System.Net;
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
    static string persistentPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChanSanDinh");  //Path.Combine(FileSystem.AppDataDirectory, "ChanSanDinh");
    string localManifestPath = Path.Combine(persistentPath, manifestFilename);
    List<string> failedDownloads = new();

    public MainPage()
    {
        InitializeComponent();
        Shell.SetNavBarIsVisible(this, false);
        gameExePath = Path.Combine(persistentPath, "chansd", "chansd.exe");
        gameAppPath = Path.Combine(persistentPath, "chansd.app");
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

        filesToDownload = build.standaloneInfo.Where(f => f.IsNeedDownload(persistentPath)).ToList();

        if (filesToDownload.Count > 0)
        {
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

    void AddListenerClickPlayGame()
    {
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
            File.WriteAllText(localManifestPath, JsonConvert.SerializeObject(build, Newtonsoft.Json.Formatting.Indented));
            AddListenerClickPlayGame();
        }
        else
        {
            bool retry = await DisplayAlert("Tải lỗi", "Một số file tải lỗi. Bạn có muốn thử lại?", "Có", "Không");
            if (retry) StartUpdate();
        }
    }

    void StartGame()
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
    if (Directory.Exists(gameAppPath)) // vì .app là thư mục
    {
        var psi = new ProcessStartInfo
        {
            FileName = "open",
            Arguments = $"\"{gameAppPath}\"",
            RedirectStandardOutput = false,
            UseShellExecute = true,
            CreateNoWindow = true
        };
        Process.Start(psi);
    }
    else
    {
        DisplayAlert("Lỗi", "Không tìm thấy file game (.app).", "OK");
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
            string fullPath = Path.Combine(persistentPath, file.savePath);
            string url = baseUrl + Path.GetFileName(file.savePath);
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
                failedDownloads.Add(file.savePath);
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

    public bool IsNeedDownload(string rootPath)
    {
        string path = Path.Combine(rootPath, savePath);
        if (!File.Exists(path)) return true;

        using var fs = File.OpenRead(path);
        return fs.Length != len || GetCRC32Hash(fs) != hash;
    }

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

