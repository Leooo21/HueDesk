using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

Ole32.CoInitializeEx(IntPtr.Zero, Ole32.COINIT_APARTMENTTHREADED);

try
{
    var argsList = args.ToList();
    var command = argsList.FirstOrDefault()?.ToLowerInvariant() ?? "sort";

    string backupFile = "desktop-icon-layout.json";
    bool dryRun = false;

    for (var i = 0; i < argsList.Count; i++)
    {
        if (argsList[i].Equals("--backup-file", StringComparison.OrdinalIgnoreCase) && i + 1 < argsList.Count)
        {
            backupFile = argsList[i + 1];
            i++;
        }
        else if (argsList[i].Equals("--dry-run", StringComparison.OrdinalIgnoreCase))
        {
            dryRun = true;
        }
    }

    var desktop = DesktopFolderView.Open();

    switch (command)
    {
        case "backup":
            BackupLayout(desktop, backupFile);
            Console.WriteLine($"Backup saved: {Path.GetFullPath(backupFile)}");
            break;

        case "restore":
            RestoreLayout(desktop, backupFile, dryRun);
            break;

        case "sort":
        default:
            BackupLayout(desktop, backupFile);
            Console.WriteLine($"Backup saved: {Path.GetFullPath(backupFile)}");
            SortByHue(desktop, dryRun);
            break;
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex);
    Environment.ExitCode = 1;
}
finally
{
    Ole32.CoUninitialize();
}

static void SortByHue(DesktopFolderView desktop, bool dryRun)
{
    var items = desktop.GetItems();
    var enriched = new List<DesktopItemColor>();

    foreach (var item in items)
    {
        using var icon = IconExtractor.GetSmallIcon(item.FileSystemPath, item.IsFolder);
        var profile = ColorAnalyzer.AnalyzeIconColor(icon);

        var lowSaturationBucket = (profile.ChromaticRatio < 0.08 || profile.S < 0.18) ? 1 : 0;
        enriched.Add(new DesktopItemColor(item, profile.H, profile.S, profile.V, lowSaturationBucket, profile.ChromaticRatio, profile.DominantColor));
    }

    var vivid = enriched.Where(i => i.LowSaturationBucket == 0).ToList();
    var neutral = enriched.Where(i => i.LowSaturationBucket != 0)
        .OrderBy(i => i.S)
        .ThenBy(i => i.V)
        .ThenBy(i => i.Item.Name, StringComparer.OrdinalIgnoreCase)
        .ToList();

    var sorted = BuildCircularHueOrder(vivid)
        .Concat(neutral)
        .ToList();

    Console.WriteLine("Preview order:");
    for (var i = 0; i < sorted.Count; i++)
    {
        var it = sorted[i];
        Console.WriteLine($"{i + 1,3}. {it.Item.Name}  H:{it.H,6:F1} S:{it.S,5:F2} V:{it.V,5:F2} C:{it.ChromaticRatio,5:F2}");
    }

    if (dryRun)
    {
        Console.WriteLine("Dry run mode, no icon positions changed.");
        return;
    }

    var grid = desktop.GetGrid();
    var points = BuildGridPositions(sorted.Count, grid, items);

    desktop.Reposition(sorted.Select(s => s.Item).ToList(), points);
    Console.WriteLine("Desktop icons repositioned by color spectrum.");
}

static List<DesktopItemColor> BuildCircularHueOrder(List<DesktopItemColor> vividItems)
{
    var ordered = vividItems
        .OrderBy(i => i.H)
        .ThenByDescending(i => i.S)
        .ThenByDescending(i => i.V)
        .ToList();

    if (ordered.Count <= 2)
    {
        return ordered;
    }

    int splitIndex = 0;
    double maxGap = double.MinValue;

    for (var i = 0; i < ordered.Count; i++)
    {
        var currentHue = ordered[i].H;
        var nextHue = (i == ordered.Count - 1) ? ordered[0].H + 360.0 : ordered[i + 1].H;
        var gap = nextHue - currentHue;

        if (gap > maxGap)
        {
            maxGap = gap;
            splitIndex = (i + 1) % ordered.Count;
        }
    }

    if (splitIndex == 0)
    {
        return ordered;
    }

    return ordered
        .Skip(splitIndex)
        .Concat(ordered.Take(splitIndex))
        .ToList();
}

static void BackupLayout(DesktopFolderView desktop, string backupFile)
{
    var items = desktop.GetItems();
    var payload = new LayoutBackup(
        DateTimeOffset.Now,
        items.Select(i => new LayoutItem(i.Name, i.FileSystemPath, i.Position.X, i.Position.Y)).ToList());

    var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    File.WriteAllText(backupFile, json, Encoding.UTF8);
}

static void RestoreLayout(DesktopFolderView desktop, string backupFile, bool dryRun)
{
    if (!File.Exists(backupFile))
    {
        throw new FileNotFoundException($"Backup file not found: {Path.GetFullPath(backupFile)}");
    }

    var json = File.ReadAllText(backupFile, Encoding.UTF8);
    var payload = JsonSerializer.Deserialize<LayoutBackup>(json)
                  ?? throw new InvalidOperationException("Invalid backup json");

    var current = desktop.GetItems();
    var mapByPath = current.ToDictionary(i => i.FileSystemPath, StringComparer.OrdinalIgnoreCase);

    var toRestore = new List<DesktopItem>();
    var points = new List<POINT>();

    foreach (var item in payload.Items)
    {
        if (mapByPath.TryGetValue(item.Path, out var match))
        {
            toRestore.Add(match);
            points.Add(new POINT(item.X, item.Y));
        }
    }

    Console.WriteLine($"Restore candidates: {toRestore.Count}");
    if (dryRun)
    {
        Console.WriteLine("Dry run mode, no icon positions changed.");
        return;
    }

    desktop.Reposition(toRestore, points);
    Console.WriteLine("Desktop icon layout restored.");
}

static List<POINT> BuildGridPositions(int count, GridInfo grid, IReadOnlyList<DesktopItem> currentItems)
{
    var points = new List<POINT>(count);

    if (count <= 0)
    {
        return points;
    }

    grid = CalibrateGrid(grid, currentItems);

    int stepX = Math.Max(1, grid.StepX);
    int stepY = Math.Max(1, grid.StepY);

    int startX = grid.StartX;
    int startY = grid.StartY;

    int workWidth = Math.Max(stepX, grid.MaxX - startX);
    int workHeight = Math.Max(stepY, grid.MaxY - startY);

    int availableRows = Math.Max(1, (workHeight / stepY) + 1);
    int availableCols = Math.Max(1, (workWidth / stepX) + 1);

    var (rows, cols) = ChooseGridDimensions(count, availableRows, availableCols);

    for (var i = 0; i < count; i++)
    {
        int col = i / rows;
        int row = i % rows;

        int x = startX + (col * stepX);
        int y = startY + (row * stepY);

        points.Add(new POINT(x, y));
    }

    return points;
}

static GridInfo CalibrateGrid(GridInfo grid, IReadOnlyList<DesktopItem> currentItems)
{
    var xPositions = currentItems.Select(i => i.Position.X).ToList();
    var yPositions = currentItems.Select(i => i.Position.Y).ToList();

    var (startX, stepX, maxX) = CalibrateAxis(grid.StartX, grid.StepX, grid.MaxX, xPositions);
    var (startY, stepY, maxY) = CalibrateAxis(grid.StartY, grid.StepY, grid.MaxY, yPositions);

    return new GridInfo(startX, startY, stepX, stepY, maxX, maxY);
}

static (int Rows, int Cols) ChooseGridDimensions(int count, int availableRows, int availableCols)
{
    int rows = Math.Min(Math.Max(1, availableRows), count);
    int cols = Math.Max(1, (int)Math.Ceiling(count / (double)rows));

    if (cols > availableCols)
    {
        cols = Math.Max(1, availableCols);
        rows = Math.Max(1, (int)Math.Ceiling(count / (double)cols));
    }

    return (rows, cols);
}

static (int Origin, int Step, int Max) CalibrateAxis(int fallbackOrigin, int fallbackStep, int fallbackMax, IReadOnlyList<int> positions)
{
    int step = ResolveAxisStep(positions, fallbackStep);
    int origin = ResolveAxisOrigin(positions, step, fallbackOrigin);
    int originDelta = origin - fallbackOrigin;
    int max = fallbackMax + originDelta;

    if (max <= origin)
    {
        max = origin + (step * 8);
    }

    return (origin, step, max);
}

static int ResolveAxisStep(IReadOnlyList<int> positions, int fallbackStep)
{
    var ordered = positions
        .Distinct()
        .OrderBy(value => value)
        .ToList();

    if (ordered.Count < 2)
    {
        return Math.Max(1, fallbackStep);
    }

    var deltas = new List<int>(ordered.Count - 1);
    for (int i = 1; i < ordered.Count; i++)
    {
        int delta = ordered[i] - ordered[i - 1];
        if (delta > 0)
        {
            deltas.Add(delta);
        }
    }

    if (deltas.Count == 0)
    {
        return Math.Max(1, fallbackStep);
    }

    int gcd = deltas.Aggregate(GreatestCommonDivisor);
    int minReasonableStep = Math.Max(24, fallbackStep / 3);
    if (gcd >= minReasonableStep)
    {
        return gcd;
    }

    int mostCommonDelta = deltas
        .GroupBy(delta => delta)
        .OrderByDescending(group => group.Count())
        .ThenBy(group => Math.Abs(group.Key - fallbackStep))
        .Select(group => group.Key)
        .First();

    return Math.Max(1, mostCommonDelta);
}

static int ResolveAxisOrigin(IReadOnlyList<int> positions, int step, int fallbackOrigin)
{
    if (positions.Count == 0 || step <= 0)
    {
        return fallbackOrigin;
    }

    int fallbackPhase = Mod(fallbackOrigin, step);
    int phase = positions
        .Select(position => Mod(position, step))
        .GroupBy(value => value)
        .OrderByDescending(group => group.Count())
        .ThenBy(group => CircularDistance(group.Key, fallbackPhase, step))
        .Select(group => group.Key)
        .First();

    int delta = phase - fallbackPhase;
    if (delta > step / 2)
    {
        delta -= step;
    }
    else if (delta < -(step / 2))
    {
        delta += step;
    }

    return fallbackOrigin + delta;
}

static int CircularDistance(int value, int target, int modulus)
{
    int delta = Math.Abs(value - target);
    return Math.Min(delta, modulus - delta);
}

static int Mod(int value, int modulus)
{
    int result = value % modulus;
    return result < 0 ? result + modulus : result;
}

static int GreatestCommonDivisor(int left, int right)
{
    left = Math.Abs(left);
    right = Math.Abs(right);

    while (right != 0)
    {
        (left, right) = (right, left % right);
    }

    return Math.Max(1, left);
}

record LayoutBackup(DateTimeOffset SavedAt, List<LayoutItem> Items);
record LayoutItem(string Name, string Path, int X, int Y);
record DesktopItemColor(DesktopItem Item, double H, double S, double V, int LowSaturationBucket, double ChromaticRatio, Color DominantColor);

readonly record struct GridInfo(int StartX, int StartY, int StepX, int StepY, int MaxX, int MaxY);
readonly record struct DesktopItem(int Index, string Name, string FileSystemPath, POINT Position, bool IsFolder);

static class ColorAnalyzer
{
    public static IconColorProfile AnalyzeIconColor(Bitmap bitmap)
    {
        const int hueBinCount = 36;
        var hueWeights = new double[hueBinCount];
        var hueR = new double[hueBinCount];
        var hueG = new double[hueBinCount];
        var hueB = new double[hueBinCount];

        double vividWeight = 0;
        double neutralWeight = 0;

        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var p = bitmap.GetPixel(x, y);
                if (p.A < 24)
                {
                    continue;
                }

                var hsv = ToHsv(p);
                bool nearWhite = hsv.V > 0.96 && hsv.S < 0.08;
                bool nearBlack = hsv.V < 0.06;
                if (nearWhite || nearBlack)
                {
                    continue;
                }

                if (hsv.S >= 0.20 && hsv.V >= 0.18)
                {
                    int bin = (int)Math.Floor(hsv.H / 10.0) % hueBinCount;
                    double weight = (0.25 + hsv.S * 0.75) * (0.35 + hsv.V * 0.65);

                    hueWeights[bin] += weight;
                    hueR[bin] += p.R * weight;
                    hueG[bin] += p.G * weight;
                    hueB[bin] += p.B * weight;
                    vividWeight += weight;
                }
                else
                {
                    neutralWeight += 1;
                }
            }
        }

        var fallback = GetDominantColorFallback(bitmap);
        double chromaticRatio = vividWeight / (vividWeight + neutralWeight + 1e-6);

        int bestBin = 0;
        double bestWeight = hueWeights[0];
        for (int i = 1; i < hueBinCount; i++)
        {
            if (hueWeights[i] > bestWeight)
            {
                bestWeight = hueWeights[i];
                bestBin = i;
            }
        }

        if (bestWeight <= 0.0001)
        {
            var fallbackHsv = ToHsv(fallback);
            return new IconColorProfile(fallback, fallbackHsv.H, fallbackHsv.S, fallbackHsv.V, chromaticRatio);
        }

        int rr = (int)Math.Round(hueR[bestBin] / bestWeight);
        int gg = (int)Math.Round(hueG[bestBin] / bestWeight);
        int bb = (int)Math.Round(hueB[bestBin] / bestWeight);
        var dominant = Color.FromArgb(ClampByte(rr), ClampByte(gg), ClampByte(bb));
        var dominantHsv = ToHsv(dominant);

        return new IconColorProfile(dominant, dominantHsv.H, dominantHsv.S, dominantHsv.V, chromaticRatio);
    }

    private static Color GetDominantColorFallback(Bitmap bitmap)
    {
        var buckets = new Dictionary<int, int>();

        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var p = bitmap.GetPixel(x, y);
                if (p.A < 20)
                {
                    continue;
                }

                if (p.R > 245 && p.G > 245 && p.B > 245)
                {
                    continue;
                }

                int key = ((p.R >> 4) << 8) | ((p.G >> 4) << 4) | (p.B >> 4);
                buckets.TryGetValue(key, out var current);
                buckets[key] = current + 1;
            }
        }

        if (buckets.Count == 0)
        {
            return Color.Gray;
        }

        var best = buckets.OrderByDescending(kv => kv.Value).First().Key;
        int r = ((best >> 8) & 0xF) << 4;
        int g = ((best >> 4) & 0xF) << 4;
        int b = (best & 0xF) << 4;

        return Color.FromArgb(r, g, b);
    }

    private static int ClampByte(int value) => Math.Max(0, Math.Min(255, value));

    public static (double H, double S, double V) ToHsv(Color color)
    {
        var r = color.R / 255.0;
        var g = color.G / 255.0;
        var b = color.B / 255.0;

        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        double h;
        if (delta == 0)
        {
            h = 0;
        }
        else if (Math.Abs(max - r) < 0.00001)
        {
            h = 60 * (((g - b) / delta) % 6);
        }
        else if (Math.Abs(max - g) < 0.00001)
        {
            h = 60 * (((b - r) / delta) + 2);
        }
        else
        {
            h = 60 * (((r - g) / delta) + 4);
        }

        if (h < 0)
        {
            h += 360;
        }

        var s = max == 0 ? 0 : delta / max;
        var v = max;

        return (h, s, v);
    }
}

readonly record struct IconColorProfile(Color DominantColor, double H, double S, double V, double ChromaticRatio);

static class IconExtractor
{
    public static Bitmap GetSmallIcon(string path, bool isFolder)
    {
        SHFILEINFO shinfo = default;
        uint flags = Shell32.SHGFI_ICON | Shell32.SHGFI_SMALLICON;
        uint attrs = 0;

        if (isFolder)
        {
            flags |= Shell32.SHGFI_USEFILEATTRIBUTES;
            attrs = Shell32.FILE_ATTRIBUTE_DIRECTORY;
        }

        IntPtr result = Shell32.SHGetFileInfo(path, attrs, ref shinfo, (uint)Marshal.SizeOf<SHFILEINFO>(), flags);
        if (result == IntPtr.Zero || shinfo.hIcon == IntPtr.Zero)
        {
            using var fallback = SystemIcons.Application;
            return fallback.ToBitmap();
        }

        try
        {
            using var icon = Icon.FromHandle(shinfo.hIcon);
            return icon.ToBitmap();
        }
        finally
        {
            User32.DestroyIcon(shinfo.hIcon);
        }
    }
}

sealed class DesktopFolderView
{
    private readonly IFolderView _folderView;
    private readonly IShellFolder _shellFolder;

    private DesktopFolderView(IFolderView folderView, IShellFolder shellFolder)
    {
        _folderView = folderView;
        _shellFolder = shellFolder;
    }

    public static DesktopFolderView Open()
    {
        var shellWindowsType = Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"))
                              ?? throw new InvalidOperationException("Cannot load ShellWindows type");

        var shellWindows = (IShellWindows)Activator.CreateInstance(shellWindowsType)!;

        object location = new CSIDLWrapper((int)Shell32.CSIDL_DESKTOP);
        object empty = Type.Missing;
        int hwnd;

        var dispatch = shellWindows.FindWindowSW(ref location, ref empty, (int)Shell32.SWC_DESKTOP, out hwnd, (int)Shell32.SWFO_NEEDDISPATCH)
                       ?? throw new InvalidOperationException("Cannot find desktop window");

        var serviceProvider = (IServiceProvider)dispatch;
        Guid shellBrowserServiceSid = ShellGuids.SID_STopLevelBrowser;
        Guid ishellBrowser = typeof(IShellBrowser).GUID;
        var hr = serviceProvider.QueryService(ref shellBrowserServiceSid, ref ishellBrowser, out var browserObj);
        if (hr < 0 || browserObj is null)
        {
            Marshal.ThrowExceptionForHR(hr);
            throw new InvalidOperationException("Cannot query desktop IShellBrowser service");
        }

        var shellBrowser = (IShellBrowser)browserObj;
        hr = shellBrowser.QueryActiveShellView(out var shellView);
        if (hr < 0 || shellView is null)
        {
            Marshal.ThrowExceptionForHR(hr);
            throw new InvalidOperationException("Cannot get active shell view");
        }

        var folderView2 = shellView as IFolderView
                          ?? throw new InvalidOperationException("Active shell view does not support IFolderView");
        var shellFolderGuid = IID.IShellFolder;
        folderView2.GetFolder(ref shellFolderGuid, out var folderObj);
        var shellFolder = (IShellFolder)folderObj;

        return new DesktopFolderView(folderView2, shellFolder);
    }

    public List<DesktopItem> GetItems()
    {
        _folderView.ItemCount((uint)SVGIO.SVGIO_ALLVIEW, out var count);
        var list = new List<DesktopItem>(count);

        for (var i = 0; i < count; i++)
        {
            _folderView.Item(i, out var pidlRel);
            _folderView.GetItemPosition(pidlRel, out var point);
            var name = GetDisplayName(pidlRel, Shell32.SHGDN_NORMAL);
            var path = GetDisplayName(pidlRel, Shell32.SHGDN_FORPARSING);
            var isFolder = Directory.Exists(path);
            list.Add(new DesktopItem(i, name, path, point, isFolder));
        }

        return list;
    }

    public GridInfo GetGrid()
    {
        var primary = System.Windows.Forms.Screen.PrimaryScreen?.WorkingArea
                      ?? new Rectangle(0, 0, 1920, 1080);
        var virtualScreen = System.Windows.Forms.SystemInformation.VirtualScreen;

        const int marginX = 24;
        const int marginY = 24;

        int startX = (primary.Left - virtualScreen.Left) + marginX;
        int startY = (primary.Top - virtualScreen.Top) + marginY;

        int stepX = 112;
        int stepY = 112;

        if (_folderView.GetSpacing(out var spacing) >= 0)
        {
            stepX = Math.Max(1, spacing.X);
            stepY = Math.Max(1, spacing.Y);
        }
        else if (_folderView.GetDefaultSpacing(out var defaultSpacing) >= 0)
        {
            stepX = Math.Max(1, defaultSpacing.X);
            stepY = Math.Max(1, defaultSpacing.Y);
        }

        int maxX = (primary.Right - virtualScreen.Left) - marginX - stepX;
        int maxY = (primary.Bottom - virtualScreen.Top) - marginY - stepY;
        if (maxX <= startX)
        {
            maxX = startX + (stepX * 8);
        }

        if (maxY <= startY)
        {
            maxY = startY + (stepY * 10);
        }

        return new GridInfo(startX, startY, stepX, stepY, maxX, maxY);
    }

    public void Reposition(IReadOnlyList<DesktopItem> items, IReadOnlyList<POINT> points)
    {
        if (items.Count != points.Count)
        {
            throw new ArgumentException("items and points count mismatch");
        }

        IntPtr[] pidls = new IntPtr[items.Count];
        POINT[] pts = new POINT[items.Count];

        for (var i = 0; i < items.Count; i++)
        {
            _folderView.Item(items[i].Index, out var pidlRel);
            pidls[i] = pidlRel;
            pts[i] = points[i];
        }

        _folderView.SelectAndPositionItems((uint)items.Count, pidls, pts, (uint)SVSIF.SVSI_POSITIONITEM);
    }

    private string GetDisplayName(IntPtr pidlRel, uint flags)
    {
        _shellFolder.GetDisplayNameOf(pidlRel, flags, out var strRet);
        return StrRetToString(ref strRet);
    }

    private static string StrRetToString(ref STRRET strRet)
    {
        return strRet.uType switch
        {
            0 => Marshal.PtrToStringUni(strRet.pOleStr) ?? string.Empty,
            2 => Encoding.Default.GetString(strRet.cStr).TrimEnd('\0'),
            _ => string.Empty
        };
    }
}

static class IID
{
    public static readonly Guid IShellFolder = new("000214E6-0000-0000-C000-000000000046");
}

static class ShellGuids
{
    public static readonly Guid SID_STopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
}

[ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
interface IShellWindows
{
    [PreserveSig] int get_Count(out int count);
    [return: MarshalAs(UnmanagedType.IDispatch)] object Item([In, MarshalAs(UnmanagedType.Struct)] ref object index);
    [return: MarshalAs(UnmanagedType.IUnknown)] object _NewEnum();
    void Register([In, MarshalAs(UnmanagedType.IDispatch)] object pid, int hwnd, int swClass, out int cookie);
    void RegisterPending(int lThreadId, [In, MarshalAs(UnmanagedType.Struct)] ref object pVarLoc, [In, MarshalAs(UnmanagedType.Struct)] ref object pVarLocRoot, int swClass, out int cookie);
    void Revoke(int cookie);
    void OnNavigate(int cookie, [In, MarshalAs(UnmanagedType.Struct)] ref object pVarLoc);
    void OnActivated(int cookie, [In, MarshalAs(UnmanagedType.Struct)] ref object pVarLoc, bool fActive);
    [return: MarshalAs(UnmanagedType.IDispatch)] object FindWindowSW([In, MarshalAs(UnmanagedType.Struct)] ref object pVarLoc, [In, MarshalAs(UnmanagedType.Struct)] ref object pVarLocRoot, int swClass, out int pHWND, int swfwOptions);
    void OnCreated(int cookie, [In, MarshalAs(UnmanagedType.IUnknown)] object punk);
    void ProcessAttachDetach(bool fAttach);
}

[ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IServiceProvider
{
    [PreserveSig]
    int QueryService(ref Guid guidService, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppvObject);
}

[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214E2-0000-0000-C000-000000000046")]
interface IShellBrowser
{
    [PreserveSig] int GetWindow(out IntPtr phwnd);
    [PreserveSig] int ContextSensitiveHelp(bool fEnterMode);
    [PreserveSig] int InsertMenusSB(IntPtr hmenuShared, IntPtr lpMenuWidths);
    [PreserveSig] int SetMenuSB(IntPtr hmenuShared, IntPtr holemenuRes, IntPtr hwndActiveObject);
    [PreserveSig] int RemoveMenusSB(IntPtr hmenuShared);
    [PreserveSig] int SetStatusTextSB([MarshalAs(UnmanagedType.LPWStr)] string pszStatusText);
    [PreserveSig] int EnableModelessSB(bool fEnable);
    [PreserveSig] int TranslateAcceleratorSB(IntPtr pmsg, ushort wID);
    [PreserveSig] int BrowseObject(IntPtr pidl, uint wFlags);
    [PreserveSig] int GetViewStateStream(uint grfMode, out IntPtr ppStrm);
    [PreserveSig] int GetControlWindow(uint id, out IntPtr phwnd);
    [PreserveSig] int SendControlMsg(uint id, uint uMsg, uint wParam, uint lParam, out IntPtr pret);
    [PreserveSig] int QueryActiveShellView(out IShellView ppshv);
    [PreserveSig] int OnViewWindowActive(IShellView pshv);
    [PreserveSig] int SetToolbarItems(IntPtr lpButtons, uint nButtons, uint uFlags);
}

[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214E3-0000-0000-C000-000000000046")]
interface IShellView
{
    [PreserveSig] int GetWindow(out IntPtr phwnd);
    [PreserveSig] int ContextSensitiveHelp(bool fEnterMode);
    [PreserveSig] int TranslateAccelerator(IntPtr pmsg);
    [PreserveSig] int EnableModeless(bool fEnable);
    [PreserveSig] int UIActivate(uint uState);
    [PreserveSig] int Refresh();
    [PreserveSig] int CreateViewWindow(IShellView psvPrevious, IntPtr pfs, IShellBrowser psb, IntPtr prcView, out IntPtr phWnd);
    [PreserveSig] int DestroyViewWindow();
    [PreserveSig] int GetCurrentInfo(IntPtr pfs);
    [PreserveSig] int AddPropertySheetPages(uint dwReserved, IntPtr pfn, IntPtr lparam);
    [PreserveSig] int SaveViewState();
    [PreserveSig] int SelectItem(IntPtr pidlItem, uint uFlags);
    [PreserveSig] int GetItemObject(uint uItem, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
}

[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE")]
interface IFolderView
{
    [PreserveSig] int GetCurrentViewMode(out uint pViewMode);
    [PreserveSig] int SetCurrentViewMode(uint ViewMode);
    [PreserveSig] int GetFolder(ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
    [PreserveSig] int Item(int iItemIndex, out IntPtr ppidl);
    [PreserveSig] int ItemCount(uint uFlags, out int pcItems);
    [PreserveSig] int Items(uint uFlags, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
    [PreserveSig] int GetSelectionMarkedItem(out int piItem);
    [PreserveSig] int GetFocusedItem(out int piItem);
    [PreserveSig] int GetItemPosition(IntPtr pidl, out POINT ppt);
    [PreserveSig] int GetSpacing(out POINT ppt);
    [PreserveSig] int GetDefaultSpacing(out POINT ppt);
    [PreserveSig] int GetAutoArrange();
    [PreserveSig] int SelectItem(int iItem, uint dwFlags);
    [PreserveSig] int SelectAndPositionItems(uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, [MarshalAs(UnmanagedType.LPArray)] POINT[] apt, uint dwFlags);
}

[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214E6-0000-0000-C000-000000000046")]
interface IShellFolder
{
    [PreserveSig] int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName, ref uint pchEaten, out IntPtr ppidl, ref uint pdwAttributes);
    [PreserveSig] int EnumObjects(IntPtr hwnd, int grfFlags, out IntPtr ppenumIDList);
    [PreserveSig] int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
    [PreserveSig] int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
    [PreserveSig] int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
    [PreserveSig] int CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr ppv);
    [PreserveSig] int GetAttributesOf(int cidl, IntPtr apidl, ref uint rgfInOut);
    [PreserveSig] int GetUIObjectOf(IntPtr hwndOwner, int cidl, IntPtr apidl, ref Guid riid, IntPtr rgfReserved, out IntPtr ppv);
    [PreserveSig] int GetDisplayNameOf(IntPtr pidl, uint uFlags, out STRRET pName);
    [PreserveSig] int SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string pszName, uint uFlags, out IntPtr ppidlOut);
}

enum SVGIO : uint
{
    SVGIO_BACKGROUND = 0,
    SVGIO_SELECTION = 0x1,
    SVGIO_ALLVIEW = 0x2,
    SVGIO_CHECKED = 0x3,
    SVGIO_TYPE_MASK = 0xf,
    SVGIO_FLAG_VIEWORDER = 0x80000000
}

[Flags]
enum SVSIF : uint
{
    SVSI_DESELECT = 0x00000000,
    SVSI_SELECT = 0x00000001,
    SVSI_EDIT = 0x00000003,
    SVSI_DESELECTOTHERS = 0x00000004,
    SVSI_ENSUREVISIBLE = 0x00000008,
    SVSI_FOCUSED = 0x00000010,
    SVSI_TRANSLATEPT = 0x00000020,
    SVSI_SELECTIONMARK = 0x00000040,
    SVSI_POSITIONITEM = 0x00000080,
    SVSI_CHECK = 0x00000100,
    SVSI_NOSTATECHANGE = 0x80000000
}

[StructLayout(LayoutKind.Sequential)]
struct POINT
{
    public int X;
    public int Y;

    public POINT(int x, int y)
    {
        X = x;
        Y = y;
    }
}

[StructLayout(LayoutKind.Sequential)]
struct RECT
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

[StructLayout(LayoutKind.Sequential)]
struct STRRET
{
    public uint uType;
    public IntPtr pOleStr;

    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 260)]
    public byte[] cStr;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
struct SHFILEINFO
{
    public IntPtr hIcon;
    public int iIcon;
    public uint dwAttributes;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
    public string szDisplayName;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
    public string szTypeName;
}

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
sealed class CSIDLWrapper
{
    private readonly int _value;

    public CSIDLWrapper(int value)
    {
        _value = value;
    }

    public override string ToString() => _value.ToString();
}

static class Shell32
{
    public const uint SHGFI_ICON = 0x000000100;
    public const uint SHGFI_SMALLICON = 0x000000001;
    public const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    public const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;

    public const int CSIDL_DESKTOP = 0x0000;
    public const int SWC_DESKTOP = 8;
    public const int SWFO_NEEDDISPATCH = 1;

    public const uint SHGDN_NORMAL = 0x0000;
    public const uint SHGDN_FORPARSING = 0x8000;

    [DllImport("shell32.dll", CharSet = CharSet.Auto)]
    public static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);
}

static class User32
{
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string? className, string? windowTitle);

    public static IntPtr GetShellDesktopListView()
    {
        IntPtr progman = FindWindow("Progman", "Program Manager");
        IntPtr desktop = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);

        if (desktop == IntPtr.Zero)
        {
            IntPtr workerW = IntPtr.Zero;
            while (true)
            {
                workerW = FindWindowEx(IntPtr.Zero, workerW, "WorkerW", null);
                if (workerW == IntPtr.Zero)
                {
                    break;
                }

                desktop = FindWindowEx(workerW, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (desktop != IntPtr.Zero)
                {
                    break;
                }
            }
        }

        if (desktop == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        return FindWindowEx(desktop, IntPtr.Zero, "SysListView32", "FolderView");
    }
}

static class Ole32
{
    public const uint COINIT_APARTMENTTHREADED = 0x2;

    [DllImport("ole32.dll")]
    public static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

    [DllImport("ole32.dll")]
    public static extern void CoUninitialize();
}
