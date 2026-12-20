using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO.Compression;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SwiftCoreStudio.Models;
using SwiftCoreStudio.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace SwiftCoreStudio;

public sealed partial class MainWindow : Window
{
    private const long MaxZipArchiveBytes = 750L * 1024 * 1024;
    private const long MaxZipExpandedBytes = 1_500L * 1024 * 1024;
    private const long MaxZipEntryBytes = 250L * 1024 * 1024;
    private const int MaxZipEntries = 30_000;

    private readonly ToolchainService _toolchain = new();
    private readonly AnalysisService _analysis = new();
    private readonly ReportService _reports = new();
    private readonly ObservableCollection<AnalysisFinding> _findings = [];
    private string? _projectPath;
    private ScanSummary? _lastSummary;
    private CancellationTokenSource? _activeOperation;

    public MainWindow()
    {
        InitializeComponent();
        MigrateLegacyDataDirectory();
        Title = "t'Custos";
        FindingsList.ItemsSource = _findings;
        ToolsList.ItemsSource = Array.Empty<ToolStatus>();
        TrySetWindowSize(1440, 900);
        NavigateTo("Dashboard");
        DispatcherQueue.TryEnqueue(async () => await InspectToolsAsync());
    }

    private static void MigrateLegacyDataDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var legacyRoot = Path.Combine(localAppData, "SwiftCoreStudio");
        var brandedRoot = Path.Combine(localAppData, "t'Custos");

        if (!Directory.Exists(legacyRoot)) return;

        try
        {
            // Move legacy user data without overwriting files already created by t'Custos.
            Directory.CreateDirectory(brandedRoot);
            foreach (var directory in Directory.EnumerateDirectories(legacyRoot, "*", SearchOption.AllDirectories)
                         .OrderBy(path => path.Length))
            {
                var relative = Path.GetRelativePath(legacyRoot, directory);
                Directory.CreateDirectory(Path.Combine(brandedRoot, relative));
            }

            foreach (var sourceFile in Directory.EnumerateFiles(legacyRoot, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(legacyRoot, sourceFile);
                var destinationFile = Path.Combine(brandedRoot, relative);
                if (File.Exists(destinationFile)) continue;

                var destinationDirectory = Path.GetDirectoryName(destinationFile);
                if (!string.IsNullOrEmpty(destinationDirectory))
                    Directory.CreateDirectory(destinationDirectory);
                File.Move(sourceFile, destinationFile);
            }

            foreach (var directory in Directory.EnumerateDirectories(legacyRoot, "*", SearchOption.AllDirectories)
                         .OrderByDescending(path => path.Length))
            {
                if (!Directory.EnumerateFileSystemEntries(directory).Any())
                    Directory.Delete(directory);
            }

            if (!Directory.EnumerateFileSystemEntries(legacyRoot).Any())
                Directory.Delete(legacyRoot);
        }
        catch
        {
            // A migration issue must not prevent startup. Remaining files stay in the legacy folder.
        }
    }

    private void TrySetWindowSize(int width, int height)
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = AppWindow.GetFromWindowId(windowId);
            appWindow?.Resize(new Windows.Graphics.SizeInt32(width, height));
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "tcustos.ico");
            if (File.Exists(iconPath))
                appWindow?.SetIcon(iconPath);
        }
        catch
        {
            // Keep the platform default size if window sizing is unavailable.
        }
    }

    private void Navigate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string page) return;
        NavigateTo(page);
    }

    private void NavigateTo(string page)
    {
        DashboardPage.Visibility = page == "Dashboard" ? Visibility.Visible : Visibility.Collapsed;
        AnalysisPage.Visibility = page == "Analysis" ? Visibility.Visible : Visibility.Collapsed;
        TestLabPage.Visibility = page == "TestLab" ? Visibility.Visible : Visibility.Collapsed;
        ReportsPage.Visibility = page == "Reports" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = page == "Settings" ? Visibility.Visible : Visibility.Collapsed;

        var navItems = new (Button Button, string Page)[]
        {
            (NavDashboard, "Dashboard"),
            (NavAnalysis, "Analysis"),
            (NavTestLab, "TestLab"),
            (NavReports, "Reports"),
            (NavSettings, "Settings")
        };

        foreach (var (button, targetPage) in navItems)
        {
            var selected = page == targetPage;
            button.Background = new SolidColorBrush(ColorHelper.FromArgb(255,
                selected ? (byte)37 : (byte)16,
                selected ? (byte)51 : (byte)24,
                selected ? (byte)75 : (byte)39));
            button.Foreground = new SolidColorBrush(ColorHelper.FromArgb(255,
                selected ? (byte)255 : (byte)178,
                selected ? (byte)255 : (byte)190,
                selected ? (byte)255 : (byte)208));
        }

        (PageTitle.Text, PageEyebrow.Text, ProjectSubtitle.Text) = page switch
        {
            "Dashboard" => ("Genel bakış", "PROJE ALANI", _projectPath is null
                ? "Swift projenizi ekleyin; analiz ve test işlemlerine kolayca başlayın."
                : $"Açık proje: {Path.GetFileName(Path.TrimEndingDirectorySeparator(_projectPath))}"),
            "Analysis" => ("Kod analizi", "KOD KALİTESİ", "Kod tarama bulgularını, önerileri ve derleme sonuçlarını inceleyin."),
            "TestLab" => ("Testler", "TEST MERKEZİ", "Swift Package testlerini çalıştırın ve gerçek komut çıktısını görüntüleyin."),
            "Reports" => ("Raporlar", "DIŞA AKTARIM", "Analiz sonuçlarınızı HTML veya JSON dosyası olarak kaydedin."),
            "Settings" => ("Geliştirme ortamı", "ARAÇLAR VE AYARLAR", "Swift, SwiftLint ve Git kurulum durumunu kontrol edin."),
            _ => ("Genel bakış", "PROJE ALANI", "Swift projenizi ekleyerek başlayın.")
        };
    }

    private async void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FolderPicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary
            };
            picker.FileTypeFilter.Add("*");
            InitializePicker(picker);
            var folder = await picker.PickSingleFolderAsync();
            if (folder is null) return;
            SetProject(folder.Path);
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Klasör açılamadı", ex.Message);
        }
    }

    private async void ImportZip_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary
            };
            picker.FileTypeFilter.Add(".zip");
            InitializePicker(picker);
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;
            await ImportZipAsync(file.Path, file.Name);
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("ZIP içe aktarılamadı", ex.Message);
        }
    }

    private async void ImportSwiftFiles_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary
            };
            picker.FileTypeFilter.Add(".swift");
            InitializePicker(picker);
            var files = await picker.PickMultipleFilesAsync();
            if (files.Count == 0) return;
            await ImportSwiftFilesAsync(files.Select(file => file.Path).ToArray());
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Swift dosyaları eklenemedi", ex.Message);
        }
    }

    private void InitializePicker(object picker)
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        InitializeWithWindow.Initialize(picker, hwnd);
    }

    private void ProjectDrop_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Projeyi t'Custos'a ekle";
            e.DragUIOverride.IsCaptionVisible = true;
        }
        else
        {
            e.AcceptedOperation = DataPackageOperation.None;
        }
    }

    private async void ProjectDrop_Drop(object sender, DragEventArgs e)
    {
        try
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            var items = await e.DataView.GetStorageItemsAsync();
            await ImportStorageItemsAsync(items);
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Dosya aktarımı başarısız", ex.Message);
        }
    }

    private async Task ImportStorageItemsAsync(IReadOnlyList<IStorageItem> items)
    {
        if (items.Count == 0) return;

        if (items.Count == 1 && items[0] is StorageFolder folder)
        {
            SetProject(folder.Path);
            return;
        }

        if (items.Count == 1 && items[0] is StorageFile singleFile)
        {
            if (string.Equals(Path.GetExtension(singleFile.Name), ".zip", StringComparison.OrdinalIgnoreCase))
            {
                await ImportZipAsync(singleFile.Path, singleFile.Name);
                return;
            }
        }

        if (items.All(item => item is StorageFile file &&
                string.Equals(Path.GetExtension(file.Name), ".swift", StringComparison.OrdinalIgnoreCase)))
        {
            await ImportSwiftFilesAsync(items.Cast<StorageFile>().Select(file => file.Path).ToArray());
            return;
        }

        await ShowMessageAsync(
            "Dosya türü desteklenmiyor",
            "Bir proje klasörünü, ZIP arşivini veya bir ya da daha fazla .swift dosyasını ekleyebilirsiniz.");
    }

    private async Task ImportZipAsync(string zipPath, string displayName)
    {
        var archiveInfo = new FileInfo(zipPath);
        if (!archiveInfo.Exists)
            throw new FileNotFoundException("ZIP dosyası bulunamadı.", zipPath);
        if (archiveInfo.Length > MaxZipArchiveBytes)
            throw new InvalidDataException("ZIP dosyası çok büyük. En fazla 750 MB boyutunda arşiv aktarabilirsiniz.");

        var destination = CreateImportDirectory(Path.GetFileNameWithoutExtension(displayName));
        try
        {
            StatusBarText.Text = "ZIP arşivi güvenli şekilde açılıyor…";
            await Task.Run(() => ExtractZipSafely(zipPath, destination));

            var topDirectories = Directory.GetDirectories(destination);
            var topFiles = Directory.GetFiles(destination);
            var projectRoot = topDirectories.Length == 1 && topFiles.Length == 0
                ? topDirectories[0]
                : destination;

            SetProject(projectRoot);
            StatusBarText.Text = "ZIP arşivi içe aktarıldı · Dosyalar bu cihazda tutuluyor";
        }
        catch
        {
            try { if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true); }
            catch { /* Keep the original extraction exception. */ }
            throw;
        }
    }

    private static void ExtractZipSafely(string zipPath, string destination)
    {
        Directory.CreateDirectory(destination);
        var root = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zipPath);
        if (archive.Entries.Count > MaxZipEntries)
            throw new InvalidDataException($"ZIP arşivinde çok fazla öğe var. Sınır: {MaxZipEntries:N0}.");

        long expandedBytes = 0;
        foreach (var entry in archive.Entries)
        {
            var entryName = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(entryName)) continue;

            var targetPath = Path.GetFullPath(Path.Combine(destination, entryName));
            if (!targetPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("ZIP arşivinin içinde hedef klasörün dışına çıkan güvensiz bir yol bulundu.");

            // ZIP files can encode Unix symbolic links in the upper attribute bits.
            var unixFileType = (entry.ExternalAttributes >> 16) & 0xF000;
            if (unixFileType == 0xA000)
                throw new InvalidDataException("Güvenlik nedeniyle sembolik bağlantı içeren ZIP arşivleri içe aktarılamaz.");

            var isDirectory = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
            if (isDirectory)
            {
                Directory.CreateDirectory(targetPath);
                continue;
            }

            if (entry.Length > MaxZipEntryBytes)
                throw new InvalidDataException($"Arşivde izin verilen boyutu aşan bir dosya var: {entry.Name}");

            expandedBytes = checked(expandedBytes + entry.Length);
            if (expandedBytes > MaxZipExpandedBytes)
                throw new InvalidDataException("ZIP arşivinin açılmış toplam boyutu 1,5 GB sınırını aşıyor.");

            var parent = Path.GetDirectoryName(targetPath);
            if (string.IsNullOrEmpty(parent))
                throw new InvalidDataException("ZIP arşivinde geçersiz bir dosya yolu bulundu.");
            Directory.CreateDirectory(parent);

            using var input = entry.Open();
            using var output = new FileStream(targetPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            input.CopyTo(output);
        }
    }

    private async Task ImportSwiftFilesAsync(IReadOnlyList<string> filePaths)
    {
        var validFiles = filePaths
            .Where(path => string.Equals(Path.GetExtension(path), ".swift", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (validFiles.Count == 0)
        {
            await ShowMessageAsync("Swift dosyası bulunamadı", "Yalnızca .swift uzantılı kaynak dosyaları ekleyebilirsiniz.");
            return;
        }

        var destination = CreateImportDirectory("Swift-Dosyalari");
        Directory.CreateDirectory(destination);
        var copied = 0;
        var skipped = new List<string>();

        foreach (var source in validFiles)
        {
            var info = new FileInfo(source);
            if (!info.Exists) continue;
            if (info.Length > 5 * 1024 * 1024)
            {
                skipped.Add(Path.GetFileName(source));
                continue;
            }

            var targetName = GetUniqueFileName(destination, Path.GetFileName(source));
            File.Copy(source, Path.Combine(destination, targetName), overwrite: false);
            copied++;
        }

        if (copied == 0)
        {
            Directory.Delete(destination, recursive: true);
            await ShowMessageAsync("Dosyalar eklenemedi", "5 MB sınırını aşmayan bir Swift kaynak dosyası seçin.");
            return;
        }

        SetProject(destination);
        StatusBarText.Text = $"{copied} Swift dosyası eklendi · Yerel proje hazır";
        if (skipped.Count > 0)
        {
            await ShowMessageAsync(
                "Bazı dosyalar aktarılmadı",
                $"{copied} dosya eklendi. {skipped.Count} dosya 5 MB sınırını aştığı için atlandı: {string.Join(", ", skipped.Take(5))}");
        }
    }

    private static string GetUniqueFileName(string directory, string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        var candidate = fileName;
        var index = 2;
        while (File.Exists(Path.Combine(directory, candidate)))
        {
            candidate = $"{name} ({index}){extension}";
            index++;
        }
        return candidate;
    }

    private static string CreateImportDirectory(string projectName)
    {
        var safeName = string.Concat(projectName.Select(ch =>
            Path.GetInvalidFileNameChars().Contains(ch) ? '-' : ch)).Trim();
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "Swift-Projesi";
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "t'Custos", "ImportedProjects");
        Directory.CreateDirectory(root);
        return Path.Combine(root, $"{safeName}-{DateTime.Now:yyyyMMdd-HHmmss-fff}");
    }

    private void SetProject(string path)
    {
        if (!Directory.Exists(path))
            throw new DirectoryNotFoundException("Seçilen proje klasörü bulunamadı.");

        _projectPath = Path.GetFullPath(path);
        _lastSummary = null;
        _findings.Clear();

        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(_projectPath));
        if (string.IsNullOrWhiteSpace(name)) name = _projectPath;

        ProjectNameText.Text = name;
        ProjectPathText.Text = _projectPath;
        ProjectSubtitle.Text = $"Açık proje: {name}";
        AnalysisProjectText.Text = name;
        AnalyzeButton.IsEnabled = true;
        MetricFiles.Text = "—";
        MetricFindings.Text = "—";
        MetricScore.Text = "—";
        MetricLastScan.Text = "—";
        FindingCountText.Text = "0 bulgu";
        CriticalCountText.Text = "Kritik 0";
        HighCountText.Text = "Yüksek 0";
        MediumCountText.Text = "Orta 0";
        ActivityText.Text = $"Açık proje: {name}\nAnaliz başlatmaya hazır.";
        ReportStatusText.Text = "Henüz rapor oluşturulmadı. Önce proje analizi yapın.";
        StatusBarText.Text = "Proje eklendi · Analize hazır";
    }

    private async void RunAnalysis_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_projectPath) || !Directory.Exists(_projectPath))
        {
            await ShowMessageAsync("Proje seçilmedi", "Önce bir proje klasörü açın, ZIP arşivi içe aktarın veya Swift dosyaları ekleyin.");
            return;
        }

        if (File.Exists(Path.Combine(_projectPath, "Package.swift")) &&
            !await ConfirmPackageExecutionAsync("Derleme sırasında Swift Package manifestleri ve eklentileri kod çalıştırabilir. Yalnızca güvendiğiniz projelerde devam edin."))
            return;

        NavigateTo("Analysis");
        AnalyzeButton.IsEnabled = false;
        AnalysisProgress.IsActive = true;
        StatusBarText.Text = "Kod analizi çalışıyor · Yerel işlem";
        _activeOperation?.Dispose();
        _activeOperation = new CancellationTokenSource();

        try
        {
            var summary = await _analysis.AnalyzeAsync(
                _projectPath,
                message => DispatcherQueue.TryEnqueue(() => StatusBarText.Text = message),
                _activeOperation.Token);
            _lastSummary = summary;
            _findings.Clear();
            foreach (var finding in summary.Findings.OrderByDescending(f => SeverityOrder(f.Severity)))
                _findings.Add(finding);
            UpdateSummary(summary);

            var buildStatus = summary.BuildExecuted
                ? (summary.BuildExitCode == 0 ? "derleme başarılı" : "derleme kontrol edilmeli")
                : "derleme atlandı";
            ActivityText.Text = $"{summary.ProjectName}\n{summary.SwiftFiles} Swift dosyası · {summary.Findings.Count} bulgu · {buildStatus}";
            StatusBarText.Text = $"Analiz tamamlandı · {summary.Findings.Count} bulgu · Kalite göstergesi {summary.HeuristicIndex}/100";
            ReportStatusText.Text = "Son analiz hazır. HTML veya JSON raporu oluşturabilirsiniz.";
        }
        catch (OperationCanceledException)
        {
            StatusBarText.Text = "Analiz iptal edildi";
        }
        catch (Exception ex)
        {
            StatusBarText.Text = "Analiz tamamlanamadı";
            await ShowMessageAsync("Analiz hatası", ex.Message);
        }
        finally
        {
            AnalysisProgress.IsActive = false;
            AnalyzeButton.IsEnabled = _projectPath is not null;
            _activeOperation?.Dispose();
            _activeOperation = null;
        }
    }

    private async Task<bool> ConfirmPackageExecutionAsync(string explanation)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Swift Package komutları çalıştırılsın mı?",
            Content = explanation + "\n\nDevam ederseniz swift build veya swift test komutu yerel bilgisayarınızda çalıştırılabilir.",
            PrimaryButtonText = "Güveniyorum, devam et",
            CloseButtonText = "Şimdilik vazgeç",
            DefaultButton = ContentDialogButton.Close
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private void UpdateSummary(ScanSummary summary)
    {
        MetricFiles.Text = summary.SwiftFiles.ToString("N0");
        MetricFindings.Text = summary.Findings.Count.ToString("N0");
        MetricScore.Text = summary.HeuristicIndex.ToString();
        MetricLastScan.Text = summary.FinishedAt.ToLocalTime().ToString("HH:mm");
        FindingCountText.Text = $"{summary.Findings.Count} bulgu";
        CriticalCountText.Text = $"Kritik {summary.CriticalCount}";
        HighCountText.Text = $"Yüksek {summary.HighCount}";
        MediumCountText.Text = $"Orta {summary.MediumCount}";
    }

    private async void RunTests_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_projectPath) || !Directory.Exists(_projectPath))
        {
            await ShowMessageAsync("Proje seçilmedi", "Test çalıştırmadan önce bir proje klasörü ekleyin.");
            return;
        }
        if (File.Exists(Path.Combine(_projectPath, "Package.swift")) &&
            !await ConfirmPackageExecutionAsync("Test hedefleri ve eklentileri kod çalıştırabilir. Yalnızca güvendiğiniz projelerde devam edin."))
            return;

        TestProgress.IsActive = true;
        TestStatusText.Text = "Swift testleri çalıştırılıyor…";
        TestOutputText.Text = "Test işlemi başlatılıyor…";
        StatusBarText.Text = "Testler çalışıyor";
        try
        {
            _activeOperation?.Dispose();
            _activeOperation = new CancellationTokenSource();
            var result = await _analysis.RunTestsAsync(_projectPath, _activeOperation.Token);
            var status = result.TimedOut ? "Zaman aşımı" : result.Success ? "Başarılı" : "Başarısız / kullanılamıyor";
            TestStatusText.Text = $"{status} · {result.Duration:mm\\:ss}";
            TestOutputText.Text = string.IsNullOrWhiteSpace(result.CombinedOutput)
                ? (result.Success
                    ? "Test komutu tamamlandı; çıktı üretilmedi."
                    : "Çıktı alınamadı. Swift araç zincirinin kurulu ve projenin Swift Package olduğundan emin olun.")
                : result.CombinedOutput;
            StatusBarText.Text = $"Swift testleri · {status}";
        }
        catch (Exception ex)
        {
            TestStatusText.Text = "Test çalıştırma hatası";
            TestOutputText.Text = ex.ToString();
        }
        finally
        {
            TestProgress.IsActive = false;
            _activeOperation?.Dispose();
            _activeOperation = null;
        }
    }

    private async void InspectTools_Click(object sender, RoutedEventArgs e) => await InspectToolsAsync();

    private async Task InspectToolsAsync()
    {
        StatusBarText.Text = "Geliştirme araçları denetleniyor…";
        try
        {
            var tools = await _toolchain.InspectAsync();
            ToolsList.ItemsSource = tools;
            var swift = tools.FirstOrDefault(t => t.Name == "Swift");
            var lint = tools.FirstOrDefault(t => t.Name == "SwiftLint");
            var git = tools.FirstOrDefault(t => t.Name == "Git");
            SwiftStatusText.Text = swift?.State ?? "Bilinmiyor";
            SwiftStatusText.Foreground = StatusBrush(swift?.Installed == true);
            LintStatusText.Text = lint?.State ?? "Bilinmiyor";
            LintStatusText.Foreground = StatusBrush(lint?.Installed == true);
            GitStatusText.Text = git?.State ?? "Bilinmiyor";
            GitStatusText.Foreground = StatusBrush(git?.Installed == true);
            SetupLogText.Text = $"Son kontrol: {DateTime.Now:HH:mm:ss}. Denetlenen bileşen: {tools.Count}.";
            StatusBarText.Text = "Geliştirme ortamı denetimi tamamlandı";
        }
        catch (Exception ex)
        {
            SetupLogText.Text = ex.Message;
            StatusBarText.Text = "Ortam denetimi başarısız";
        }
    }

    private static SolidColorBrush StatusBrush(bool ready)
        => new(ColorHelper.FromArgb(255, ready ? (byte)83 : (byte)230, ready ? (byte)205 : (byte)174, ready ? (byte)151 : (byte)127));

    private void GoToSettings_Click(object sender, RoutedEventArgs e) => NavigateTo("Settings");
    private void GoToTestLab_Click(object sender, RoutedEventArgs e) => NavigateTo("TestLab");

    private async void InstallSwift_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Swift geliştirme ortamı hazırlansın mı?",
            Content = "Bu işlem Git, Python, Visual Studio C++ derleme bileşenleri, Windows SDK ve Swift araç zincirinin kurulumunu WinGet üzerinden yönetir. Birkaç GB indirme gerekebilir. Windows izin veya Visual Studio kurulum pencereleri açılabilir.",
            PrimaryButtonText = "Kurulumu başlat",
            CloseButtonText = "İptal",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        SetupProgress.IsActive = true;
        StatusBarText.Text = "Swift ortamı hazırlanıyor";
        SetupLogText.Text = "Kurulum başlatılıyor…";
        try
        {
            var success = await _toolchain.InstallSwiftEnvironmentAsync(message =>
                DispatcherQueue.TryEnqueue(() => SetupLogText.Text = message));
            SetupLogText.Text = success
                ? "Kurulum tamamlandı. PATH değişikliklerinin algılanması için uygulamayı kapatıp yeniden açın."
                : SetupLogText.Text + "\nKurulum tamamlanamadı. WinGet ve Visual Studio kurulum durumunu kontrol edin.";
            StatusBarText.Text = success ? "Swift ortamı hazır · Yeniden başlatma önerilir" : "Swift kurulumu tamamlanamadı";
            await InspectToolsAsync();
        }
        catch (Exception ex)
        {
            SetupLogText.Text = ex.Message;
            StatusBarText.Text = "Swift kurulumu başarısız";
        }
        finally
        {
            SetupProgress.IsActive = false;
        }
    }

    private async void ExportHtml_Click(object sender, RoutedEventArgs e)
    {
        if (_lastSummary is null)
        {
            await ShowMessageAsync("Rapor hazır değil", "Önce bir proje analizi çalıştırın.");
            return;
        }
        try
        {
            var path = _reports.ExportHtml(_lastSummary);
            ReportStatusText.Text = $"HTML raporu kaydedildi: {path}";
            StatusBarText.Text = "HTML raporu dışa aktarıldı";
            OpenFile(path);
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Rapor dışa aktarılamadı", ex.Message);
        }
    }

    private async void ExportJson_Click(object sender, RoutedEventArgs e)
    {
        if (_lastSummary is null)
        {
            await ShowMessageAsync("Rapor hazır değil", "Önce bir proje analizi çalıştırın.");
            return;
        }
        try
        {
            var path = _reports.ExportJson(_lastSummary);
            ReportStatusText.Text = $"JSON verisi kaydedildi: {path}";
            StatusBarText.Text = "JSON raporu dışa aktarıldı";
            OpenFile(path);
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Rapor dışa aktarılamadı", ex.Message);
        }
    }

    private void OpenReportsFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = _reports.CreateReportDirectory();
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ReportStatusText.Text = ex.Message;
        }
    }

    private static void OpenFile(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch
        {
            // The report is saved even when the shell cannot open it.
        }
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = title,
            Content = message,
            CloseButtonText = "Tamam",
            DefaultButton = ContentDialogButton.Close
        };
        await dialog.ShowAsync();
    }

    private static int SeverityOrder(string severity) => severity switch
    {
        "Critical" => 5,
        "High" => 4,
        "Medium" => 3,
        "Low" => 2,
        _ => 1
    };
}