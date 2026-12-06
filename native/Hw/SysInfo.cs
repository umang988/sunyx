namespace LegionHub.Hw;

// Hardware and Windows details for the System info page (and the model name in the sidebar).
sealed class SysInfo
{
    public sealed record Ram(long Size, int? Speed, string Maker, string Part, string Slot);
    public sealed record GpuInfo(string Name, string Driver, long? W, long? H, long? Hz);
    // Id: the disk number Windows gives it (Disk 0 holds Windows); Letters: the drive letters of its partitions.
    public sealed record Disk(string Name, string Type, string Bus, long? Size, string Health, int? Id, List<string> Letters);

    public string Maker, Model, Family, Name, User, Os, Build, Arch, Installed, Boot, Bios, BiosDate, Serial, Cpu;
    public int? Cores, Threads, MaxMhz;
    public List<Ram> Rams = new();
    public List<GpuInfo> Gpus = new();
    public List<Disk> Disks = new();

    static Task<SysInfo> cached;
    // Read once per run, for things that do not change (the sidebar's model name).
    public static Task<SysInfo> Cached() => cached ??= Read();

    public static Task<SysInfo> Read() => Task.Run(() =>
    {
        var d = new SysInfo { User = Environment.UserName };
        var cs = Wmi.First("SELECT Manufacturer, Model, SystemFamily, Name FROM Win32_ComputerSystem");
        d.Maker = Wmi.S(cs, "Manufacturer"); d.Model = Wmi.S(cs, "Model"); d.Family = Wmi.S(cs, "SystemFamily"); d.Name = Wmi.S(cs, "Name");
        var os = Wmi.First("SELECT Caption, BuildNumber, OSArchitecture, InstallDate, LastBootUpTime FROM Win32_OperatingSystem");
        d.Os = Wmi.S(os, "Caption"); d.Build = Wmi.S(os, "BuildNumber"); d.Arch = Wmi.S(os, "OSArchitecture");
        d.Installed = Wmi.Date(os, "InstallDate", "yyyy-MM-dd"); d.Boot = Wmi.Date(os, "LastBootUpTime", "yyyy-MM-dd HH:mm");
        var bios = Wmi.First("SELECT SMBIOSBIOSVersion, ReleaseDate, SerialNumber FROM Win32_BIOS");
        d.Bios = Wmi.S(bios, "SMBIOSBIOSVersion"); d.BiosDate = Wmi.Date(bios, "ReleaseDate", "yyyy-MM-dd"); d.Serial = Wmi.S(bios, "SerialNumber");
        var cpu = Wmi.First("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor");
        d.Cpu = Wmi.S(cpu, "Name"); d.Cores = Wmi.I(cpu, "NumberOfCores"); d.Threads = Wmi.I(cpu, "NumberOfLogicalProcessors"); d.MaxMhz = Wmi.I(cpu, "MaxClockSpeed");

        foreach (var m in Wmi.All("SELECT Capacity, ConfiguredClockSpeed, Manufacturer, PartNumber, DeviceLocator FROM Win32_PhysicalMemory"))
            d.Rams.Add(new Ram(Wmi.L(m, "Capacity") ?? 0, Wmi.I(m, "ConfiguredClockSpeed"), Wmi.S(m, "Manufacturer"), Wmi.S(m, "PartNumber"), Wmi.S(m, "DeviceLocator")));
        foreach (var g in Wmi.All("SELECT Name, DriverVersion, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController"))
            d.Gpus.Add(new GpuInfo(Wmi.S(g, "Name"), Wmi.S(g, "DriverVersion"), Wmi.L(g, "CurrentHorizontalResolution"), Wmi.L(g, "CurrentVerticalResolution"), Wmi.L(g, "CurrentRefreshRate")));
        try
        {
            const string ns = @"root\Microsoft\Windows\Storage";
            var letters = new Dictionary<int, List<string>>();
            try
            {
                foreach (var p in Wmi.All("SELECT DiskNumber, DriveLetter FROM MSFT_Partition", ns))
                {
                    var n = Wmi.I(p, "DiskNumber"); var l = Wmi.I(p, "DriveLetter") is int c && char.IsLetter((char)c) ? ((char)c).ToString() : null;   // a char16, 0 when none
                    if (n is int dn && l != null) (letters.TryGetValue(dn, out var ls) ? ls : letters[dn] = new()).Add(l);
                }
            }
            catch { /* no partition list: the page falls back to matching sizes */ }
            foreach (var k in Wmi.All("SELECT DeviceId, FriendlyName, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk", ns))
            {
                int? id = int.TryParse(Wmi.S(k, "DeviceId"), out var v) ? v : null;
                d.Disks.Add(new Disk(Wmi.S(k, "FriendlyName"), Media(Wmi.I(k, "MediaType")), Bus(Wmi.I(k, "BusType")), Wmi.L(k, "Size"), Health(Wmi.I(k, "HealthStatus")),
                    id, id is int i && letters.TryGetValue(i, out var ls) ? ls : null));
            }
            d.Disks.Sort((a, b) => (a.Id ?? int.MaxValue).CompareTo(b.Id ?? int.MaxValue));   // Windows lists them in no set order
        }
        catch { /* storage namespace unavailable */ }
        return d;
    });

    static string Media(int? v) => v switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => "Unspecified" };
    static string Health(int? v) => v switch { 0 => "Healthy", 1 => "Warning", 2 => "Unhealthy", _ => "Unknown" };
    static string Bus(int? v) => v switch
    {
        1 => "SCSI", 2 => "ATAPI", 3 => "ATA", 4 => "1394", 5 => "SSA", 6 => "Fibre Channel", 7 => "USB", 8 => "RAID", 9 => "iSCSI",
        10 => "SAS", 11 => "SATA", 12 => "SD", 13 => "MMC", 14 => "Virtual", 15 => "File Backed Virtual", 16 => "Storage Spaces",
        17 => "NVMe", 18 => "SCM", 19 => "UFS", _ => "Unknown",
    };
}
